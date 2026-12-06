using System;
using System.Threading;

namespace MKFusionAccessibility;

internal static class Hotkeys
{
    private const int HotkeyToggle = 1;
    private const int HotkeyReadNow = 2;
    private const int HotkeyRepeat = 3;

    private const uint VK_F9 = 0x78;
    private const uint VK_F10 = 0x79;
    private const uint VK_F11 = 0x7A;

    private static Thread? _thread;
    private static volatile bool _stop;
    private static Action? _toggle, _readNow, _repeat;

    public static void Start(Action toggle, Action readNow, Action repeat)
    {
        _toggle = toggle;
        _readNow = readNow;
        _repeat = repeat;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Hotkeys" };
        _thread.Start();
    }

    public static void Stop() => _stop = true;

    private static void Loop()
    {
        uint mods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;

        bool ok1 = Native.RegisterHotKey(IntPtr.Zero, HotkeyToggle, mods, VK_F9);
        bool ok2 = Native.RegisterHotKey(IntPtr.Zero, HotkeyReadNow, mods, VK_F10);
        bool ok3 = Native.RegisterHotKey(IntPtr.Zero, HotkeyRepeat, mods, VK_F11);

        if (!ok1 && !ok2 && !ok3)
        {
            Console.Error.WriteLine("[hotkeys] could not register global hotkeys");
            return;
        }

        try
        {
            while (!_stop)
            {
                while (Native.GetMessage(out Native.MSG msg, IntPtr.Zero, 0, 0) > 0)
                {
                    if (msg.message == Native.WM_HOTKEY)
                    {
                        int id = (int)msg.wParam.ToInt64();
                        try
                        {
                            if (id == HotkeyToggle) _toggle?.Invoke();
                            else if (id == HotkeyReadNow) _readNow?.Invoke();
                            else if (id == HotkeyRepeat) _repeat?.Invoke();
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine("[hotkeys] " + ex.Message);
                        }
                    }
                }
            }
        }
        finally
        {
            Native.UnregisterHotKey(IntPtr.Zero, HotkeyToggle);
            Native.UnregisterHotKey(IntPtr.Zero, HotkeyReadNow);
            Native.UnregisterHotKey(IntPtr.Zero, HotkeyRepeat);
        }
    }
}
