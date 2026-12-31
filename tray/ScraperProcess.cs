using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace DoujinTray;

/// <summary>Kind は worker.ts の notfound / network / error / fatal。成功ならnull</summary>
sealed record ScrapeResult(string? Name, string? Kind = null, string? Error = null);

/// <summary>Node.jsの取得処理(dest/worker.js)。Chromeも含めて低い優先度で動かし、必ず一緒に終わらせる</summary>
sealed class ScraperProcess : IDisposable
{
    static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);
    readonly Process process;
    readonly nint job;
    volatile string lastError = "";

    public bool Alive => !process.HasExited;

    public ScraperProcess(string root, Settings settings)
    {
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo(FindNode(settings.NodePath))
        {
            WorkingDirectory = root,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
        };
        info.ArgumentList.Add(Path.Combine(root, "dest", "worker.js"));
        if (settings.ChromePath != "") info.Environment["CHROME_PATH"] = settings.ChromePath;

        job = CreateLowPriorityJob();
        process = Process.Start(info)!;
        // ChromeはIDを受け取ってから起動するので、必ずジョブの中に入る
        if (!AssignProcessToJobObject(job, process.Handle))
        {
            var error = new Win32Exception();
            process.Kill();
            CloseHandle(job);
            throw error;
        }
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lastError = e.Data; };
        process.BeginErrorReadLine();
    }

    public async Task<ScrapeResult> FetchAsync(string id, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(Timeout);
        try
        {
            await process.StandardInput.WriteLineAsync(id.AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
            var line = await process.StandardOutput.ReadLineAsync(timeout.Token);
            if (line is null) return new(null, "fatal", $"Node.jsの処理が終了しました: {lastError}");
            return JsonSerializer.Deserialize<ScrapeResult>(line, JsonSerializerOptions.Web)!;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            process.Kill(true);
            return new(null, "error", "時間切れです");
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return new(null, "fatal", $"{e.Message} {lastError}");
        }
    }

    /// <summary>標準入力を閉じてChromeを普通に終わらせる。終わらなければDisposeで止まる</summary>
    public async Task CloseAsync(CancellationToken cancel)
    {
        try
        {
            process.StandardInput.Close();
            await process.WaitForExitAsync(cancel).WaitAsync(TimeSpan.FromSeconds(10), cancel);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException) { }
    }

    public void Dispose()
    {
        CloseHandle(job); // 残っているNode.jsとChromeも終わる
        process.Dispose();
    }

    static string FindNode(string configured)
    {
        if (configured != "") return configured;
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs"));
        return dirs.Select(d => Path.Combine(d.Trim('"'), "node.exe")).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("node.exe が見つかりません");
    }

    static nint CreateLowPriorityJob()
    {
        const int PriorityClass = 0x20, KillOnJobClose = 0x2000, BelowNormal = 0x4000, ExtendedLimit = 9;
        var handle = CreateJobObjectW(0, 0);
        var limits = new ExtendedLimits
        {
            Basic = { LimitFlags = PriorityClass | KillOnJobClose, PriorityClass = BelowNormal }
        };
        if (handle == 0 || !SetInformationJobObject(handle, ExtendedLimit, ref limits, Marshal.SizeOf<ExtendedLimits>()))
            throw new Win32Exception();
        return handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public int LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public int ActiveProcessLimit;
        public nuint Affinity;
        public int PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong Io0, Io1, Io2, Io3, Io4, Io5;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern nint CreateJobObjectW(nint attributes, nint name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(nint job, int infoClass, ref ExtendedLimits info, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
}
