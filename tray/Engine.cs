using System.ComponentModel;
using System.Text.Json;

namespace DoujinTray;

enum Status { Watching, Processing, Paused, Error }

/// <summary>フォルダの監視、順番待ち、取得、改名。処理は1つのループで1件ずつ行う</summary>
sealed class Engine
{
    const int MaxAttempts = 3;
    const int MaxConsecutiveErrors = 5;
    static readonly TimeSpan RetryInterval = TimeSpan.FromHours(6);
    static readonly TimeSpan FullscreenPoll = TimeSpan.FromSeconds(5);

    sealed class Item(string id)
    {
        public string Id => id;
        public string? NewName;     // 取得済みで、改名だけ残っている場合
        public DateTime NotBefore;
        public int Waits;
    }

    readonly string root, statePath, historyPath;
    readonly Settings settings;
    readonly Log log;
    readonly State state;
    readonly FullscreenDetector fullscreen = new();
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim wake = new(0);

    // ここから下は gate で守る (画面と監視のスレッドからも触るため)
    readonly Lock gate = new();
    readonly List<Item> pending = [];
    bool paused, scanRequested = true, retryAll, watcherBroken;
    int unseenFailures;
    string? problem;            // フォルダがない、通信できないなど、作品と関係のない問題
    DateTime holdUntil;

    FileSystemWatcher? watcher;
    int troubleCount;

    /// <summary>処理側のスレッドから呼ばれる</summary>
    public event Action<Status, string>? StatusChanged;

    public Engine(string root, Settings settings, Log log, int tryCount)
    {
        this.root = root;
        this.settings = settings;
        this.log = log;
        statePath = Path.Combine(root, "data", "state.json");
        historyPath = Path.Combine(root, "data", "rename-history.tsv");

        if (File.Exists(statePath))
        {
            state = JsonSerializer.Deserialize<State>(File.ReadAllText(statePath), Json.Options) ?? new();
        }
        else
        {
            state = new();
            foreach (var id in ListIds()) state.Existing.Add(id);
            log.Write($"初回起動: すでにある {state.Existing.Count} 件は処理対象にしません");
        }
        if (settings.IncludeExisting) state.Existing.Clear();
        ReleaseExisting(tryCount);
        SaveState();
    }

    /// <summary>もとからあったファイルを、DLsiteとFANZAから交互に選んで対象に加える</summary>
    void ReleaseExisting(int count)
    {
        var chosen = state.Existing.GroupBy(id => id[0]).SelectMany(g => g.Select((id, i) => (id, i)))
            .OrderBy(x => x.i).Take(count).Select(x => x.id).ToList();
        state.Existing.ExceptWith(chosen);
        if (chosen.Count > 0) log.Write($"もとからあったファイルのうち {chosen.Count} 件を処理します: {string.Join(" ", chosen)}");
    }

    public Task Start() => Task.Run(async () =>
    {
        try { await RunAsync(); }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            log.Write($"処理が止まりました: {e}");
            StatusChanged?.Invoke(Status.Error, "処理が止まりました。起動し直してください");
        }
        finally { watcher?.Dispose(); }
    });

    public void Stop() => stop.Cancel();

    public void SetPaused(bool value)
    {
        lock (gate)
        {
            if (paused == value) return;
            paused = value;
            if (!value) scanRequested = true;
        }
        log.Write(value ? "一時停止" : "再開");
        wake.Release();
    }

    /// <summary>全件確認。retryFailedなら、失敗済みの分もやり直す</summary>
    public void RequestScan(bool retryFailed)
    {
        lock (gate)
        {
            scanRequested = true;
            if (retryFailed)
            {
                retryAll = true;
                holdUntil = default;
            }
        }
        wake.Release();
    }

    public void AcknowledgeFailures()
    {
        lock (gate) unseenFailures = 0;
        wake.Release();
    }

    async Task RunAsync()
    {
        var nextScan = DateTime.MinValue;
        while (true)
        {
            bool scan;
            lock (gate)
            {
                scan = !paused && (scanRequested || DateTime.UtcNow >= nextScan);
                if (scan) scanRequested = false;
            }
            if (scan)
            {
                var ok = Scan();
                nextScan = DateTime.UtcNow.AddMinutes(ok ? Math.Max(1, settings.ScanIntervalMinutes) : 1);
            }

            await ProcessPendingAsync();
            var blockedByGame = HasDueItem() && fullscreen.IsBlocking();
            Report(blockedByGame);

            TimeSpan delay;
            lock (gate)
            {
                var next = nextScan;
                foreach (var item in pending)
                {
                    var due = item.NotBefore > holdUntil ? item.NotBefore : holdUntil;
                    if (due < next) next = due;
                }
                delay = paused ? Timeout.InfiniteTimeSpan
                    : blockedByGame ? FullscreenPoll
                    : TimeSpan.FromMilliseconds(Math.Clamp((next - DateTime.UtcNow).TotalMilliseconds, 200, int.MaxValue));
            }
            await wake.WaitAsync(delay, stop.Token);
            while (wake.Wait(0)) { }
        }
    }

    // ---- 見つける ----

    IEnumerable<string> ListIds() =>
        Directory.Exists(settings.WatchDir)
            ? Directory.EnumerateFiles(settings.WatchDir, "*.zip").Select(p => FileNames.IdOf(Path.GetFileName(p))).OfType<string>()
            : [];

    bool Scan()
    {
        List<string> ids;
        try
        {
            EnsureWatcher(); // 監視を始めてから一覧を取るので、間に追加された分も漏れない
            ids = ListIds().ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            watcher?.Dispose();
            watcher = null;
            SetProblem($"フォルダを確認できません: {e.Message}");
            return false;
        }

        int added = 0;
        lock (gate)
        {
            if (problem?.StartsWith("フォルダ") == true) problem = null;
            var present = ids.ToHashSet();
            state.Existing.IntersectWith(present);
            foreach (var id in state.Failures.Keys.Where(id => !present.Contains(id)).ToList()) state.Failures.Remove(id);

            foreach (var id in ids)
            {
                if (state.Existing.Contains(id) || pending.Any(p => p.Id == id)) continue;
                if (!retryAll && state.Failures.TryGetValue(id, out var f) && !(f.RetryAt <= DateTime.UtcNow)) continue;
                pending.Add(new Item(id));
                added++;
            }
            retryAll = false;
            SaveState();
        }
        log.Write($"全件確認: 新しく {added} 件");
        return true;
    }

    void EnsureWatcher()
    {
        if (!Directory.Exists(settings.WatchDir)) throw new DirectoryNotFoundException(settings.WatchDir);
        lock (gate)
        {
            if (watcher is not null && !watcherBroken) return;
            watcherBroken = false;
        }
        watcher?.Dispose();
        var created = new FileSystemWatcher(settings.WatchDir)
        {
            NotifyFilter = NotifyFilters.FileName,
            InternalBufferSize = 64 * 1024,
        };
        created.Created += (_, e) => OnFile(e.Name);
        created.Renamed += (_, e) => OnFile(e.Name); // ブラウザは仮の名前で保存し、最後に改名する
        created.Error += (_, e) =>
        {
            log.Write($"監視をやり直します: {e.GetException().Message}");
            lock (gate) { watcherBroken = true; scanRequested = true; }
            wake.Release();
        };
        created.EnableRaisingEvents = true;
        watcher = created;
    }

    void OnFile(string? name)
    {
        if (FileNames.IdOf(name) is not { } id) return;
        lock (gate)
        {
            // 新しく来たファイルなので、以前の記録は関係ない
            if (state.Existing.Remove(id) | state.Failures.Remove(id)) SaveState();
            if (pending.Any(p => p.Id == id)) return;
            pending.Add(new Item(id));
        }
        log.Write($"追加: {id}.zip");
        wake.Release();
    }

    // ---- 処理する ----

    bool HasDueItem()
    {
        lock (gate) return !paused && NextDue() is not null;
    }

    Item? NextDue()
    {
        var now = DateTime.UtcNow;
        return holdUntil > now ? null : pending.FirstOrDefault(p => p.NotBefore <= now);
    }

    async Task ProcessPendingAsync()
    {
        ScraperProcess? scraper = null;
        var errors = 0;
        try
        {
            for (var fetched = 0; ;)
            {
                stop.Token.ThrowIfCancellationRequested();
                Item? item;
                lock (gate) item = paused ? null : NextDue();
                if (item is null) return;
                if (fullscreen.IsBlocking())
                {
                    if (scraper is not null) log.Write("全画面のアプリを検知したので中断します");
                    return;
                }

                var path = Path.Combine(settings.WatchDir, item.Id + ".zip");
                if (!File.Exists(path)) { Remove(item); continue; }
                if (!IsReady(path)) { Postpone(item); continue; }

                if (item.NewName is null)
                {
                    if (fetched++ > 0)
                    {
                        Report(false, item.Id);
                        await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, settings.DelayBetweenItemsSeconds)), stop.Token);
                        lock (gate) if (paused) return;
                        if (fullscreen.IsBlocking()) continue;
                    }
                    Report(false, item.Id);

                    ScrapeResult result;
                    try
                    {
                        if (scraper is { Alive: false }) { scraper.Dispose(); scraper = null; }
                        scraper ??= new ScraperProcess(root, settings);
                        result = await scraper.FetchAsync(item.Id, stop.Token);
                    }
                    catch (Exception e) when (e is Win32Exception or FileNotFoundException or InvalidOperationException)
                    {
                        result = new(null, "fatal", e.Message);
                    }

                    if (result.Kind is "network" or "fatal")
                    {
                        Hold(result.Error ?? "", TimeSpan.FromMinutes(Math.Min(30, 1 << Math.Min(troubleCount++, 5))));
                        return;
                    }
                    troubleCount = 0;
                    lock (gate) problem = null;

                    if (result.Name is null)
                    {
                        Fail(item, result.Kind ?? "error", result.Error ?? "");
                        // 続けて失敗するなら、作品ではなくサイト側の変更や制限を疑って休む
                        if (result.Kind == "notfound") errors = 0;
                        else if (++errors >= MaxConsecutiveErrors)
                        {
                            Hold($"{errors} 件続けて取得に失敗しました", TimeSpan.FromHours(1));
                            return;
                        }
                        continue;
                    }
                    errors = 0;
                    item.NewName = result.Name;
                }
                Rename(item, path);
            }
        }
        finally
        {
            if (scraper is not null)
            {
                await scraper.CloseAsync(stop.Token);
                scraper.Dispose();
            }
        }
    }

    /// <summary>ダウンロードやコピーが終わり、他で使われていないか</summary>
    static bool IsReady(string path)
    {
        try
        {
            // Firefoxは空のファイルを先に作り、.partに書き込む
            if (File.Exists(path + ".part") || File.Exists(path + ".crdownload")) return false;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return stream.Length > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    void Postpone(Item item)
    {
        lock (gate)
        {
            if (item.Waits++ == 0) log.Write($"使用中なので待ちます: {item.Id}.zip");
            item.NotBefore = DateTime.UtcNow.AddSeconds(Math.Min(60, 2 * item.Waits));
        }
    }

    void Rename(Item item, string path)
    {
        try
        {
            var target = FileNames.BuildPath(settings.WatchDir, item.NewName!);
            // 同じ名前の作品があっても上書きしない
            if (File.Exists(target)) target = FileNames.BuildPath(settings.WatchDir, item.NewName!, $" ({item.Id})");
            File.Move(path, target);
            log.Write($"改名: {item.Id}.zip → {Path.GetFileName(target)}");
            File.AppendAllText(historyPath,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{item.Id}.zip\t{Path.GetFileName(target)}{Environment.NewLine}");
            lock (gate) state.Failures.Remove(item.Id);
            Remove(item);
        }
        catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33) { Postpone(item); } // 他で使用中
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(path)) Fail(item, "error", $"改名できません: {e.Message}");
            else { log.Write($"記録を書けません: {e.Message}"); Remove(item); }
        }
    }

    void Remove(Item item)
    {
        lock (gate) { pending.Remove(item); SaveState(); }
    }

    void Fail(Item item, string kind, string error)
    {
        lock (gate)
        {
            var attempts = state.Failures.TryGetValue(item.Id, out var old) ? old.Attempts + 1 : 1;
            state.Failures[item.Id] = new Failure
            {
                Kind = kind,
                Error = error,
                Attempts = attempts,
                At = DateTime.UtcNow,
                RetryAt = kind == "notfound" || attempts >= MaxAttempts ? null : DateTime.UtcNow + RetryInterval,
            };
            unseenFailures++;
            Remove(item);
        }
        log.Write($"失敗: {item.Id}.zip: {error}");
    }

    void Hold(string reason, TimeSpan time)
    {
        lock (gate) holdUntil = DateTime.UtcNow + time;
        SetProblem($"{reason} ({time.TotalMinutes:0}分後にやり直します)");
    }

    void SetProblem(string message)
    {
        lock (gate)
        {
            if (problem == message) return;
            problem = message;
        }
        log.Write($"エラー: {message}");
    }

    void SaveState()
    {
        try { Json.Save(statePath, state); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Write($"状態を保存できません: {e.Message}"); }
    }

    void Report(bool blockedByGame, string? processing = null)
    {
        Status status;
        string text;
        lock (gate)
        {
            var rest = pending.Count > 0 ? $" (残り {pending.Count} 件)" : "";
            (status, text) =
                processing is not null ? (Status.Processing, $"処理中: {processing}{rest}")
                : paused ? (Status.Paused, $"一時停止中{rest}")
                : blockedByGame ? (Status.Paused, $"全画面のアプリが終わるのを待っています{rest}")
                : problem is not null ? (Status.Error, problem)
                : unseenFailures > 0 ? (Status.Error, $"{unseenFailures} 件失敗しました。ログを開くと消えます")
                : (Status.Watching, $"監視中{rest}");
        }
        StatusChanged?.Invoke(status, text);
    }
}
