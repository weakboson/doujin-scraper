using System.Diagnostics;

namespace DoujinTray;

static class Program
{
    /// <summary>引数 --try N: 初回起動時からあったファイルのうちN件を処理対象に加えて起動する</summary>
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, @"Local\DoujinTray", out var first);
        if (!first)
        {
            MessageBox.Show("すでに起動しています。", "DoujinTray");
            return;
        }

        var root = FindRoot();
        if (root is null)
        {
            MessageBox.Show("dest\\worker.js が見つかりません。install.ps1 を実行してください。", "DoujinTray");
            return;
        }

        var tryIndex = Array.IndexOf(args, "--try");
        var tryCount = tryIndex >= 0 && int.TryParse(args.ElementAtOrDefault(tryIndex + 1), out var n) ? n : 0;

        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
        var data = Path.Combine(root, "data");
        Directory.CreateDirectory(data);
        var log = new Log(Path.Combine(data, "app.log"));
        try
        {
            var engine = new Engine(root, Settings.Load(Path.Combine(data, "settings.json")), log, tryCount);
            Application.Run(new TrayContext(engine, log));
        }
        catch (Exception e)
        {
            log.Write($"異常終了: {e}");
            MessageBox.Show(e.Message, "DoujinTray");
        }
    }

    static string? FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "dest", "worker.js"))) return dir.FullName;
        return null;
    }
}
