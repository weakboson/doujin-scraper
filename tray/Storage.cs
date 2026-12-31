using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DoujinTray;

static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>途中で電源が落ちても壊れないよう、別名で書いてから置き換える</summary>
    public static void Save<T>(string path, T value)
    {
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Options));
        File.Move(path + ".tmp", path, true);
    }
}

sealed class Settings
{
    public string WatchDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "doujin");
    public int ScanIntervalMinutes { get; set; } = 30;
    /// <summary>続けて処理するときの間隔。サイトとPCの負荷を抑える</summary>
    public int DelayBetweenItemsSeconds { get; set; } = 5;
    /// <summary>初回起動時からあったファイルも処理するか</summary>
    public bool IncludeExisting { get; set; }
    /// <summary>空なら自動で探す</summary>
    public string NodePath { get; set; } = "";
    /// <summary>空ならインストール済みのChromeを使う</summary>
    public string ChromePath { get; set; } = "";

    public static Settings Load(string path)
    {
        if (File.Exists(path))
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json.Options) ?? new();
        var settings = new Settings();
        Json.Save(path, settings);
        return settings;
    }
}

sealed class Failure
{
    public string Kind { get; set; } = "";
    public string Error { get; set; } = "";
    public int Attempts { get; set; }
    public DateTime At { get; set; }
    /// <summary>nullなら自動では再試行しない</summary>
    public DateTime? RetryAt { get; set; }
}

sealed class State
{
    /// <summary>初回起動時からあり、処理対象にしていないID</summary>
    public SortedSet<string> Existing { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, Failure> Failures { get; set; } = new(StringComparer.Ordinal);
}

sealed class Log(string path)
{
    const long MaxSize = 1_000_000;
    static readonly UTF8Encoding Utf8Bom = new(true); // メモ帳などで文字化けさせない
    readonly Lock gate = new();
    public string FilePath => path;

    public void Write(string message)
    {
        lock (gate)
        {
            try
            {
                if (new FileInfo(path) is { Exists: true, Length: > MaxSize })
                    File.Move(path, Path.ChangeExtension(path, ".old.log"), true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}", Utf8Bom);
            }
            catch (IOException) { /* ログが書けなくても処理は続ける */ }
            catch (UnauthorizedAccessException) { }
        }
    }
}
