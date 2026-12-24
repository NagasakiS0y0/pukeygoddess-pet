using FxePet.Geometry;
using System.Runtime.InteropServices;

namespace FxePet.Native;

public sealed class MonitorInfo
{
    public IntPtr Handle { get; init; }
    public string DeviceName { get; init; } = string.Empty;
    public PixelRect Bounds { get; init; }
    public PixelRect WorkingArea { get; init; }
    public bool IsPrimary { get; init; }
}

public sealed class DesktopWindowScanner
{
    private static readonly HashSet<string> ExcludedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "ForegroundStaging",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
        "DummyDWMListenerWindow",
        "EdgeUiInputTopWndClass",
        "Xaml_WindowedPopupClass",
        "PopupHost",
        "Windows.UI.Core.CoreWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "Shell_InputSwitchTopLevelWindow",
        "LivePreview",
        "CEF-OSC-WIDGET",
        "Shell_LightDismissOverlay",
        "XamlExplorerHostIslandWindow",
        "Windows.UI.Input.InputSite.WindowClass",
        "EdgeUiInputWndClass",
        "NativeHWNDHost",
        "Shell_Dim",
        "SysShadow",
        "tooltips_class32",
        "IME",
        "MSCTFIME UI",
        "#32768"
    };

    private readonly uint _currentPid = (uint)Environment.ProcessId;
    private IntPtr _lastExternalForegroundHwnd = IntPtr.Zero;

    private static MonitorInfo? QueryMonitorInfo(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero) return null;
        var mi = new Win32Api.MONITORINFOEX { cbSize = Marshal.SizeOf<Win32Api.MONITORINFOEX>() };
        if (!Win32Api.GetMonitorInfo(hMonitor, ref mi))
            return null;

        return new MonitorInfo
        {
            Handle = hMonitor,
            DeviceName = mi.szDevice ?? string.Empty,
            Bounds = new PixelRect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom),
            WorkingArea = new PixelRect(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom),
            IsPrimary = (mi.dwFlags & Win32Api.MONITORINFOF_PRIMARY) != 0
        };
    }

    private static MonitorInfo CreateFallbackMonitor() => new()
    {
        Handle = IntPtr.Zero,
        DeviceName = "PRIMARY",
        Bounds = new PixelRect(0, 0, 1920, 1080),
        WorkingArea = new PixelRect(0, 0, 1920, 1040),
        IsPrimary = true
    };

    public MonitorInfo GetMonitorForPoint(int x, int y)
    {
        IntPtr hmon = Win32Api.MonitorFromPoint(new Win32Api.POINT { X = x, Y = y }, Win32Api.MONITOR_DEFAULTTONEAREST);
        return QueryMonitorInfo(hmon) ?? GetPrimaryMonitor();
    }

    public MonitorInfo GetPrimaryMonitor()
    {
        IntPtr hmon = Win32Api.MonitorFromPoint(new Win32Api.POINT { X = 0, Y = 0 }, Win32Api.MONITOR_DEFAULTTOPRIMARY);
        var info = QueryMonitorInfo(hmon);
        if (info != null) return info;

        var all = GetAllMonitors();
        foreach (var m in all)
        {
            if (m.IsPrimary) return m;
        }
        return all.Length > 0 ? all[0] : CreateFallbackMonitor();
    }

    public MonitorInfo[] GetAllMonitors()
    {
        var list = new List<MonitorInfo>(4);
        Win32Api.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref Win32Api.RECT _, IntPtr _) =>
        {
            var info = QueryMonitorInfo(hMon);
            if (info != null) list.Add(info);
            return true;
        }, IntPtr.Zero);

        return list.Count > 0 ? list.ToArray() : new[] { CreateFallbackMonitor() };
    }

    public double GetDpiScaleForMonitor(MonitorInfo monitor)
    {
        if (monitor.Handle != IntPtr.Zero)
            return Win32Api.GetDpiScaleForMonitorHandle(monitor.Handle);
        int cx = monitor.Bounds.Left + monitor.Bounds.Width / 2;
        int cy = monitor.Bounds.Top + monitor.Bounds.Height / 2;
        return Win32Api.GetDpiScaleForPoint(cx, cy);
    }

    public double GetPrimaryDpiScale() => GetDpiScaleForMonitor(GetPrimaryMonitor());

    public List<TrackedWindow> ScanVisibleWindowsOnMonitor(MonitorInfo monitor, bool foregroundOnly = false)
    {
        return ScanVisibleWindowsInAreas(new[] { monitor.WorkingArea }, foregroundOnly);
    }

    public List<TrackedWindow> ScanVisibleWindowsInAreas(IReadOnlyList<PixelRect> workAreas, bool foregroundOnly = false)
    {
        if (workAreas.Count == 0)
            return new List<TrackedWindow>();

        if (foregroundOnly)
        {
            return ScanForegroundWindowInAreas(workAreas);
        }

        var result = new List<TrackedWindow>();
        int zOrder = 0;

        Win32Api.EnumWindows((hWnd, _) =>
        {
            if (ShouldIncludeWindow(hWnd, workAreas, out var rect, out bool isMaximized))
            {
                result.Add(new TrackedWindow(hWnd, rect, isMaximized, zOrder++));
            }
            return true;
        }, IntPtr.Zero);

        return result;
    }

    public bool IsWindowStillOpenAndVisible(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        return Win32Api.IsWindowVisible(hWnd) &&
               !Win32Api.IsIconic(hWnd) &&
               !Win32Api.IsWindowCloaked(hWnd);
    }

    private List<TrackedWindow> ScanForegroundWindowInAreas(IReadOnlyList<PixelRect> workAreas)
    {
        var result = new List<TrackedWindow>(1);
        IntPtr fg = Win32Api.GetForegroundWindow();

        if (fg != IntPtr.Zero)
        {
            Win32Api.GetWindowThreadProcessId(fg, out uint pid);
            if (pid != _currentPid)
            {
                string cls = Win32Api.GetClassNameString(fg);
                if (ExcludedClasses.Contains(cls))
                {
                    _lastExternalForegroundHwnd = IntPtr.Zero;
                }
                else
                {
                    _lastExternalForegroundHwnd = fg;
                }
            }
        }

        if (_lastExternalForegroundHwnd != IntPtr.Zero &&
            ShouldIncludeWindow(_lastExternalForegroundHwnd, workAreas, out var rect, out bool isMaximized))
        {
            result.Add(new TrackedWindow(_lastExternalForegroundHwnd, rect, isMaximized, 0));
        }

        return result;
    }

    private bool ShouldIncludeWindow(IntPtr hWnd, IReadOnlyList<PixelRect> workAreas, out PixelRect rect, out bool isMaximized)
    {
        rect = default;
        isMaximized = false;

        Win32Api.GetWindowThreadProcessId(hWnd, out uint pid);
        if (pid == _currentPid)
            return false;

        if (!Win32Api.IsWindowVisible(hWnd) || Win32Api.IsIconic(hWnd))
            return false;

        if (Win32Api.IsWindowCloaked(hWnd))
            return false;

        long style = Win32Api.GetWindowLongPtr(hWnd, Win32Api.GWL_STYLE).ToInt64();
        if ((style & Win32Api.WS_CHILD) != 0)
            return false;

        long exStyle = Win32Api.GetWindowLongPtr(hWnd, Win32Api.GWL_EXSTYLE).ToInt64();

        // 1. Filter transparent/invisible layered overlays (e.g. click-through or alpha == 0 ghost windows)
        if ((exStyle & Win32Api.WS_EX_LAYERED) != 0)
        {
            if ((exStyle & Win32Api.WS_EX_TRANSPARENT) != 0)
                return false;

            if (Win32Api.GetLayeredWindowAttributes(hWnd, out _, out byte alpha, out uint lwaFlags) &&
                (lwaFlags & Win32Api.LWA_ALPHA) != 0 &&
                alpha <= 10)
            {
                return false;
            }
        }

        bool hasAppWindow = (exStyle & Win32Api.WS_EX_APPWINDOW) != 0;
        if ((exStyle & Win32Api.WS_EX_TOOLWINDOW) != 0 && !hasAppWindow)
            return false;

        int titleLen = Win32Api.GetWindowTextLength(hWnd);
        bool hasCaption = (style & Win32Api.WS_CAPTION) == Win32Api.WS_CAPTION;
        bool hasThickFrame = (style & Win32Api.WS_THICKFRAME) != 0;
        bool isPopup = (style & Win32Api.WS_POPUP) != 0;

        // 2. Filter WS_EX_NOACTIVATE overlays (e.g. NVIDIA GeForce Overlay / Windows Input Experience)
        if ((exStyle & Win32Api.WS_EX_NOACTIVATE) != 0 && (titleLen == 0 || (!hasCaption && !hasThickFrame)))
            return false;

        // 3. Filter frameless untitled WS_POPUP helper/host windows
        if (isPopup && titleLen == 0 && !hasCaption && !hasThickFrame && !hasAppWindow)
            return false;

        // 4. Filter owned auxiliary popups/shadow layers unless they are proper titled framed dialogs or app windows
        IntPtr owner = Win32Api.GetWindow(hWnd, Win32Api.GW_OWNER);
        if (owner != IntPtr.Zero && !hasAppWindow)
        {
            if (titleLen == 0 || (exStyle & Win32Api.WS_EX_LAYERED) != 0 || (!hasCaption && !hasThickFrame))
                return false;
        }

        // 5. Filter untitled frameless DirectComposition host windows
        if ((exStyle & Win32Api.WS_EX_NOREDIRECTIONBITMAP) != 0 && titleLen == 0 && !hasCaption && !hasThickFrame)
            return false;

        // 6. Filter windows clipped to an empty or tiny HRGN
        int rgnType = Win32Api.GetWindowRgnBox(hWnd, out var rgnRect);
        if (rgnType == Win32Api.NULLREGION)
            return false;
        if (rgnType != Win32Api.RGN_ERROR && (rgnRect.Width < 80 || rgnRect.Height < 50))
            return false;

        string cls = Win32Api.GetClassNameString(hWnd);
        if (ExcludedClasses.Contains(cls))
            return false;

        // 7. Filter empty/cloaked UWP ApplicationFrameWindow shells
        if (string.Equals(cls, "ApplicationFrameWindow", StringComparison.OrdinalIgnoreCase))
        {
            IntPtr coreChild = Win32Api.FindWindowEx(hWnd, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
            if (coreChild != IntPtr.Zero)
            {
                if (!Win32Api.IsWindowVisible(coreChild) || Win32Api.IsWindowCloaked(coreChild))
                    return false;
            }
            else if (titleLen == 0)
            {
                return false;
            }
        }

        if (!Win32Api.TryGetWindowBounds(hWnd, out var raw))
            return false;

        rect = new PixelRect(raw.Left, raw.Top, raw.Right, raw.Bottom);
        if (rect.Width < 80 || rect.Height < 50)
            return false;

        bool overlapsAny = false;
        foreach (var wa in workAreas)
        {
            var inter = rect.Intersect(wa);
            if (!inter.IsEmpty && inter.Width >= 30 && inter.Height >= 30)
            {
                overlapsAny = true;
                break;
            }
        }
        if (!overlapsAny)
            return false;

        isMaximized = Win32Api.IsZoomed(hWnd);
        return true;
    }

    /// <summary>
    /// Detects exclusive fullscreen games or borderless fullscreen video playback (e.g. YouTube/Bilibili fullscreen),
    /// while deliberately NOT triggering on ordinary maximized desktop windows.
    /// </summary>
    public bool IsFullscreenAppActiveOnMonitor(MonitorInfo monitor)
    {
        if (Win32Api.SHQueryUserNotificationState(out var state) == 0)
        {
            if (state == Win32Api.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN ||
                state == Win32Api.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
            {
                return true;
            }
        }

        IntPtr fg = Win32Api.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        Win32Api.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == _currentPid) return false;

        string cls = Win32Api.GetClassNameString(fg);
        if (ExcludedClasses.Contains(cls)) return false;

        // Normal maximized windows (VS Code, Explorer, Browser non-F11) should keep pet crawling on screen edges
        if (Win32Api.IsZoomed(fg))
        {
            // Browser F11 / HTML5 video fullscreen sometimes keeps IsZoomed=false or strips WS_CAPTION/WS_THICKFRAME.
            // If it still has WS_THICKFRAME, it's a normal maximized desktop window.
            long style = Win32Api.GetWindowLongPtr(fg, Win32Api.GWL_STYLE).ToInt64();
            if ((style & Win32Api.WS_THICKFRAME) != 0)
                return false;
        }

        if (!Win32Api.TryGetWindowBounds(fg, out var fgRect))
            return false;

        var bounds = monitor.Bounds;
        bool coversFullMonitor =
            fgRect.Left <= bounds.Left + 2 &&
            fgRect.Top <= bounds.Top + 2 &&
            fgRect.Right >= bounds.Right - 2 &&
            fgRect.Bottom >= bounds.Bottom - 2;

        if (!coversFullMonitor) return false;

        // Distinguish auto-hidden taskbar maximized app vs borderless fullscreen video/game:
        // Borderless fullscreen typically has no WS_THICKFRAME or no WS_CAPTION.
        long fgStyle = Win32Api.GetWindowLongPtr(fg, Win32Api.GWL_STYLE).ToInt64();
        bool hasStandardFrame = (fgStyle & Win32Api.WS_CAPTION) == Win32Api.WS_CAPTION &&
                                (fgStyle & Win32Api.WS_THICKFRAME) != 0;
        return !hasStandardFrame;
    }
}
