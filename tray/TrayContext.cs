using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace DoujinTray;

sealed class TrayContext : ApplicationContext
{
    readonly Engine engine;
    readonly Log log;
    readonly NotifyIcon tray;
    readonly Dictionary<Status, Icon> icons = Enum.GetValues<Status>().ToDictionary(s => s, DrawIcon);
    readonly ToolStripMenuItem status = new("起動中") { Enabled = false };
    readonly ToolStripMenuItem pause, resume;
    readonly Task running;

    public TrayContext(Engine engine, Log log)
    {
        this.engine = engine;
        this.log = log;
        pause = new("一時停止", null, (_, _) => SetPaused(true));
        resume = new("再開", null, (_, _) => SetPaused(false)) { Enabled = false };

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([
            status, new ToolStripSeparator(),
            pause, resume,
            new ToolStripMenuItem("今すぐ全件確認", null, (_, _) => { SetPaused(false); engine.RequestScan(true); }),
            new ToolStripMenuItem("ログを開く", null, (_, _) => OpenLog()), new ToolStripSeparator(),
            new ToolStripMenuItem("終了", null, (_, _) => ExitThread()),
        ]);
        tray = new NotifyIcon { Icon = icons[Status.Watching], Text = "DoujinTray", ContextMenuStrip = menu, Visible = true };

        _ = menu.Handle; // 処理側のスレッドからBeginInvokeできるようにする
        engine.StatusChanged += (s, text) =>
        {
            try { menu.BeginInvoke(() => Show(s, text)); }
            catch (InvalidOperationException) { /* 終了中 */ }
        };
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        log.Write("起動");
        running = engine.Start();
    }

    void SetPaused(bool value)
    {
        engine.SetPaused(value);
        pause.Enabled = !value;
        resume.Enabled = value;
    }

    void Show(Status s, string text)
    {
        tray.Icon = icons[s];
        status.Text = text;
        tray.Text = text.Length > 120 ? text[..120] + "…" : text;
    }

    void OpenLog()
    {
        engine.AcknowledgeFailures();
        try { Process.Start(new ProcessStartInfo(log.FilePath) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { log.Write($"ログを開けません: {e.Message}"); }
    }

    void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) engine.RequestScan(false);
    }

    protected override void ExitThreadCore()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        tray.Visible = false;
        engine.Stop();
        running.Wait(TimeSpan.FromSeconds(5));
        log.Write("終了");
        tray.Dispose();
        base.ExitThreadCore();
    }

    /// <summary>色だけでなく、中の記号でも見分けられるようにする</summary>
    static Icon DrawIcon(Status status)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var back = new SolidBrush(status switch
            {
                Status.Watching => Color.FromArgb(34, 160, 80),
                Status.Processing => Color.FromArgb(30, 120, 230),
                Status.Paused => Color.FromArgb(235, 165, 0),
                _ => Color.FromArgb(215, 45, 45),
            });
            g.FillEllipse(back, 1, 1, 30, 30);
            using var pen = new Pen(Color.White, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            switch (status)
            {
                case Status.Watching: g.DrawLines(pen, [new Point(9, 17), new(14, 22), new(23, 11)]); break;
                case Status.Processing: g.DrawLines(pen, [new Point(16, 8), new(16, 23), new(10, 17), new(16, 23), new(22, 17)]); break;
                case Status.Paused: g.DrawLine(pen, 12, 10, 12, 22); g.DrawLine(pen, 20, 10, 20, 22); break;
                default: g.DrawLine(pen, 16, 8, 16, 17); g.FillEllipse(Brushes.White, 13.5f, 21.5f, 5, 5); break;
            }
        }
        return Icon.FromHandle(bitmap.GetHicon()); // 4つだけなので終了まで持ち続ける
    }
}
