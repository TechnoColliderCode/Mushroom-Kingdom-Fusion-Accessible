using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MKFusionAccessibility;

internal sealed class GameWindowFinder
{
    private readonly string _match;
    private IntPtr _last = IntPtr.Zero;

    public GameWindowFinder(string match) => _match = (match ?? string.Empty).Trim();

    public IntPtr Find()
    {
        if (_last != IntPtr.Zero && GameWindow.IsUsable(_last))
            return _last;

        _last = GameWindow.FindByMatch(_match);
        return _last;
    }
}

internal static class GameWindow
{
    public sealed record WindowInfo(IntPtr Hwnd, string Title, uint Pid, string ProcessName);

    public static long ClientArea(IntPtr hwnd)
    {
        if (!Native.GetClientRect(hwnd, out RECT r)) return 0;
        long w = r.Right - r.Left;
        long h = r.Bottom - r.Top;
        return w > 0 && h > 0 ? w * h : 0;
    }

    public static bool IsUsable(IntPtr hwnd) =>
        Native.IsWindow(hwnd) && Native.IsWindowVisible(hwnd) && !Native.IsIconic(hwnd) && ClientArea(hwnd) > 0;

    public static IntPtr FindByMatch(string match)
    {
        var all = Enumerate();
        bool explicitMatch = !string.IsNullOrEmpty(match);

        var byProcess = new List<WindowInfo>();
        var byTitle = new List<WindowInfo>();

        void Classify(string needle)
        {
            if (string.IsNullOrEmpty(needle)) return;
            foreach (var w in all)
            {
                if (Contains(w.ProcessName, needle)) byProcess.Add(w);
                else if (!NonGameProcesses.Contains(w.ProcessName) && Contains(w.Title, needle)) byTitle.Add(w);
            }
        }

        if (explicitMatch)
        {
            Classify(match);
        }
        else
        {
            string[] defaults = { "mkfusion", "mushroom kingdom fusion", "fusion" };
            foreach (var d in defaults) Classify(d);
        }

        // Prefer the game's own process over title-only matches (e.g. a browser tab).
        IntPtr best = PickLargestUsable(byProcess);
        if (best != IntPtr.Zero) return best;

        // Only trust title-only matches when the user gave an explicit --window,
        // so we never accidentally narrate Explorer/Chrome.
        if (explicitMatch)
        {
            best = PickLargestUsable(byTitle);
            if (best != IntPtr.Zero) return best;
        }

        // Fall back to the first visible candidate even if temporarily 0x0.
        foreach (var w in byProcess)
            if (Native.IsWindowVisible(w.Hwnd)) return w.Hwnd;

        return IntPtr.Zero;
    }

    private static readonly HashSet<string> NonGameProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "chrome", "msedge", "firefox", "brave", "opera",
        "notepad", "code", "devenv", "WindowsTerminal", "powershell", "pwsh", "cmd"
    };

    private static IntPtr PickLargestUsable(List<WindowInfo> windows)
    {
        IntPtr best = IntPtr.Zero;
        long bestArea = -1;
        foreach (var w in windows)
        {
            if (!IsUsable(w.Hwnd)) continue;
            long area = ClientArea(w.Hwnd);
            if (area > bestArea) { bestArea = area; best = w.Hwnd; }
        }
        return best;
    }

    private static bool Contains(string haystack, string needle) =>
        haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

    public static List<WindowInfo> Enumerate()
    {
        var result = new List<WindowInfo>();
        Native.EnumWindows((hwnd, _) =>
        {
            if (!Native.IsWindowVisible(hwnd)) return true;
            string title = Native.GetWindowText(hwnd);
            if (string.IsNullOrWhiteSpace(title)) return true;

            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            string pname = string.Empty;
            try { pname = Process.GetProcessById((int)pid).ProcessName; } catch { /* access denied etc. */ }

            result.Add(new WindowInfo(hwnd, title, pid, pname));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public static void PrintAll()
    {
        var list = Enumerate();
        Console.WriteLine($"Found {list.Count} visible window(s) with titles:");
        int i = 0;
        foreach (var w in list)
            Console.WriteLine($"  [{i++,2}] hwnd=0x{w.Hwnd.ToInt64():X}  pid={w.Pid,-6}  proc='{w.ProcessName}'  title='{w.Title}'");
    }
}
