using System.Runtime.InteropServices;

namespace DoujinTray;

/// <summary>全画面のアプリ(ゲーム、枠なし全画面、動画の全画面再生)が手前にあるかを調べる</summary>
sealed class FullscreenDetector
{
    // 全画面が解けた直後(ロード中の切り替えなど)に始めないための余裕
    static readonly TimeSpan Settle = TimeSpan.FromSeconds(15);
    DateTime lastSeen = DateTime.MinValue;

    public bool IsBlocking()
    {
        if (IsFullscreen()) lastSeen = DateTime.UtcNow;
        return DateTime.UtcNow - lastSeen < Settle;
    }

    static bool IsFullscreen()
    {
        const int RunningD3DFullScreen = 3, PresentationMode = 4;
        if (SHQueryUserNotificationState(out var state) == 0 && state is RunningD3DFullScreen or PresentationMode)
            return true;

        // 枠なし全画面のゲームは上の方法では区別できないので、手前のウィンドウの大きさで判断する
        var window = GetForegroundWindow();
        if (window == 0 || window == GetShellWindow() || window == GetDesktopWindow()) return false;

        const int GWL_STYLE = -16, WS_CAPTION = 0x00C00000;
        if ((GetWindowLongW(window, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false; // 普通の最大化

        var name = new char[128];
        var className = new string(name, 0, GetClassNameW(window, name, name.Length));
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow"
            or "XamlExplorerHostIslandWindow" or "ForegroundStaging" or "LockScreenControllerProxyWindow") return false;

        const int MONITOR_DEFAULTTONEAREST = 2;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetWindowRect(window, out var r)
            && GetMonitorInfoW(MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST), ref info)
            && r.Left <= info.Monitor.Left && r.Top <= info.Monitor.Top
            && r.Right >= info.Monitor.Right && r.Bottom >= info.Monitor.Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern nint GetDesktopWindow();
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint window, [Out] char[] name, int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint window, int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
}
