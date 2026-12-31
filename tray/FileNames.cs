using System.Text;
using System.Text.RegularExpressions;

namespace DoujinTray;

static partial class FileNames
{
    // Explorerなど、長いパスに対応していないアプリでも開ける長さ
    const int MaxPath = 259;
    const int MaxName = 255;

    [GeneratedRegex(@"\A(RJ[0-9]+|d_[0-9]+)\.zip\z")]
    private static partial Regex TargetPattern();

    public static string? IdOf(string? fileName) =>
        fileName is not null && TargetPattern().Match(fileName) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Windowsで使えない文字を、見た目の近い文字に置き換える (bin/rename_dlfile.rb と同じ対応)</summary>
    public static string Sanitize(string name)
    {
        var result = new StringBuilder(name.Length);
        foreach (var c in name)
            result.Append(c switch
            {
                '/' => '\u2044',
                ':' => '：',
                '?' => '？',
                '*' => '＊',
                '"' => '＂',
                '<' => '＜',
                '>' => '＞',
                '|' => '｜',
                '\\' => '＼',
                _ when char.IsControl(c) => ' ',
                _ => c,
            });
        return result.ToString().Trim();
    }

    public static string BuildPath(string dir, string name, string suffix = "")
    {
        var tail = suffix + ".zip";
        var max = Math.Min(MaxName, MaxPath - dir.Length - 1) - tail.Length;
        var body = Sanitize(name);
        if (body.Length > max)
        {
            if (char.IsHighSurrogate(body[max - 1])) max--;
            body = body[..max].TrimEnd();
        }
        return Path.Combine(dir, body + tail);
    }
}
