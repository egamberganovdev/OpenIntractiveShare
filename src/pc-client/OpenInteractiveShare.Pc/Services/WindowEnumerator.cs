using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using OpenInteractiveShare.Pc.Localization;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Services;

public enum CaptureSourceKind
{
    Display,
    Window,
    BrowserWindow
}

public sealed record CaptureSourceOption(
    string Id,
    CaptureSourceKind Kind,
    string Title,
    string Subtitle,
    DisplayRect Bounds,
    IntPtr Hwnd,
    bool IsPrimary,
    string ProcessName)
{
    public string PreviewImageUri => Kind switch
    {
        CaptureSourceKind.Display => "pack://application:,,,/Assets/source_full_screen.jpg",
        CaptureSourceKind.BrowserWindow => "pack://application:,,,/Assets/source_browser_tab.jpg",
        _ => "pack://application:,,,/Assets/source_app_window.jpg"
    };

    public string KindBadge => Kind switch
    {
        CaptureSourceKind.Display => Strings.Get("SourceBadgeDisplay"),
        CaptureSourceKind.BrowserWindow => Strings.Get("SourceBadgeBrowser"),
        _ => Strings.Get("SourceBadgeWindow")
    };

    public string ResolutionLabel => $"{Bounds.Width}×{Bounds.Height}";

    public DisplayRect GetLiveBounds()
    {
        if (Hwnd == IntPtr.Zero)
        {
            return Bounds;
        }

        if (WindowEnumerator.TryGetWindowBounds(Hwnd, out DisplayRect rect) && rect.IsValid)
        {
            return rect;
        }

        return Bounds;
    }

    public override string ToString() => Title;
}

public static class WindowEnumerator
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const uint DwmwaExtendedFrameBounds = 9;
    private const uint DwmwaCloaked = 14;

    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome",
        "msedge",
        "firefox",
        "opera",
        "brave",
        "vivaldi",
        "arc",
        "yandex",
        "browser"
    };

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationFrameHost",
        "ShellExperienceHost",
        "SearchHost",
        "StartMenuExperienceHost",
        "TextInputHost",
        "LockApp",
        "SystemSettings"
    };

    public static IReadOnlyList<CaptureSourceOption> GetAllSources()
    {
        var list = new List<CaptureSourceOption>();

        foreach (DisplayInfo display in DisplayEnumerator.GetDisplays())
        {
            list.Add(new CaptureSourceOption(
                Id: $"display:{display.Index}",
                Kind: CaptureSourceKind.Display,
                Title: display.Label,
                Subtitle: Strings.Format("SourceDisplaySubtitle", display.Bounds.Width, display.Bounds.Height),
                Bounds: display.Bounds,
                Hwnd: IntPtr.Zero,
                IsPrimary: display.Primary,
                ProcessName: "Desktop"));
        }

        list.AddRange(GetOpenWindows());
        return list;
    }

    public static IReadOnlyList<CaptureSourceOption> GetOpenWindows()
    {
        var results = new List<CaptureSourceOption>();
        int currentPid = Environment.ProcessId;

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd))
            {
                return true;
            }

            int exStyle = GetWindowLong(hwnd, GwlExStyle);
            if ((exStyle & WsExToolWindow) != 0)
            {
                return true;
            }

            if (IsCloaked(hwnd))
            {
                return true;
            }

            int titleLen = GetWindowTextLength(hwnd);
            if (titleLen <= 0)
            {
                return true;
            }

            var sb = new StringBuilder(titleLen + 1);
            if (GetWindowText(hwnd, sb, sb.Capacity) <= 0)
            {
                return true;
            }

            string title = sb.ToString().Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                return true;
            }

            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == currentPid)
            {
                return true;
            }

            string processName = ResolveProcessName((int)pid);
            if (IgnoredProcesses.Contains(processName))
            {
                return true;
            }

            if (!TryGetWindowBounds(hwnd, out DisplayRect bounds) ||
                !bounds.IsValid ||
                bounds.Width < 160 ||
                bounds.Height < 100)
            {
                return true;
            }

            CaptureSourceKind kind = BrowserProcesses.Contains(processName)
                ? CaptureSourceKind.BrowserWindow
                : CaptureSourceKind.Window;

            results.Add(new CaptureSourceOption(
                Id: $"hwnd:{hwnd.ToInt64()}",
                Kind: kind,
                Title: title,
                Subtitle: Strings.Format("SourceWindowSubtitle", processName, bounds.Width, bounds.Height),
                Bounds: bounds,
                Hwnd: hwnd,
                IsPrimary: false,
                ProcessName: processName));

            return true;
        }, IntPtr.Zero);

        return results;
    }

    public static bool TryGetWindowBounds(IntPtr hwnd, out DisplayRect bounds)
    {
        bounds = new DisplayRect(0, 0, 0, 0);
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
        {
            return false;
        }

        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out RECT dwmRect, Marshal.SizeOf<RECT>()) == 0)
        {
            int w = dwmRect.Right - dwmRect.Left;
            int h = dwmRect.Bottom - dwmRect.Top;
            if (w > 0 && h > 0)
            {
                bounds = new DisplayRect(dwmRect.Left, dwmRect.Top, w, h);
                return true;
            }
        }

        if (GetWindowRect(hwnd, out RECT rect))
        {
            int w = rect.Right - rect.Left;
            int h = rect.Bottom - rect.Top;
            if (w > 0 && h > 0)
            {
                bounds = new DisplayRect(rect.Left, rect.Top, w, h);
                return true;
            }
        }

        return false;
    }

    private static bool IsCloaked(IntPtr hwnd)
    {
        return DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
    }

    private static string ResolveProcessName(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch
        {
            return "Window";
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, uint dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, uint dwAttribute, out RECT pvAttribute, int cbAttribute);
}
