using System;
using System.Drawing;
using System.Threading;

namespace MKFusionAccessibility;

internal static class Program
{
    public static volatile bool SpeakingEnabled = true;
    public static volatile bool ReadNowRequested;
    public static string LastSpokenText = string.Empty;

    private static volatile bool _exit;

    private static int Main(string[] args)
    {
        // Must run before any window/screen query so coordinates are real pixels.
        try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } // PER_MONITOR_AWARE_V2
        catch { /* older Windows: ignore */ }

        Options opts;
        try
        {
            opts = Options.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Argument error: " + ex.Message);
            Options.PrintHelp();
            return 2;
        }

        if (opts.ShowHelp) { Options.PrintHelp(); return 0; }
        if (opts.ListWindows) { GameWindow.PrintAll(); return 0; }

        if (opts.OcrFile != null)
        {
            try
            {
                using var img = new Bitmap(opts.OcrFile);
                var g = new GreyFilter
                {
                    Enabled = opts.SkipGreyed,
                    MinLuminance = opts.GreyLum,
                    MinSaturation = opts.GreySat
                };
                var fileLines = OcrReader.OrderReading(OcrReader.RecognizeLines(img, g));
                Console.WriteLine($"[ocr-file] {opts.OcrFile} ({img.Width}x{img.Height})");
                foreach (var ln in fileLines)
                    Console.WriteLine($"[line] grey={ln.Greyed} lum={ln.Luminance:F0} sat={ln.Saturation:F0} " +
                                      $"box={ln.Bounds.X},{ln.Bounds.Y},{ln.Bounds.Width},{ln.Bounds.Height} \"{ln.Text}\"");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[ocr-file] " + ex.Message);
                return 1;
            }
        }

        Speech.Initialize();
        Console.WriteLine("MKFusion Accessibility - screen reader narrator");
        Console.WriteLine("Speech backend: " + Speech.BackendName);
        Console.WriteLine("Hotkeys: Ctrl+Alt+F9 toggle, Ctrl+Alt+F10 read now, Ctrl+Alt+F11 repeat. Ctrl+C quits.");
        Console.WriteLine();

        if (opts.SelfTest) return OcrReader.SelfTest();

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            _exit = true;
        };

        RunNarrator(opts);

        Hotkeys.Stop();
        Speech.Shutdown();
        return 0;
    }

    private static void RunNarrator(Options opts)
    {
        var finder = new GameWindowFinder(opts.WindowMatch);
        var stabilizer = new TextStabilizer(opts.StableReads);
        IntPtr fixedHwnd = opts.Hwnd != 0 ? new IntPtr(opts.Hwnd) : IntPtr.Zero;
        bool once = opts.Once;
        var grey = new GreyFilter
        {
            Enabled = opts.SkipGreyed,
            MinLuminance = opts.GreyLum,
            MinSaturation = opts.GreySat
        };

        Hotkeys.Start(
            toggle: () =>
            {
                SpeakingEnabled = !SpeakingEnabled;
                Speech.Say(SpeakingEnabled ? "Narration on" : "Narration off");
                Console.WriteLine("[hotkey] narration " + (SpeakingEnabled ? "on" : "off"));
            },
            readNow: () => ReadNowRequested = true,
            repeat: () =>
            {
                if (LastSpokenText.Length > 0) Speech.Say(LastSpokenText);
            });

        bool warnedNotFound = false;
        IntPtr currentTarget = IntPtr.Zero;
        string lastCaptureMethod = "";

        while (!_exit)
        {
            IntPtr hwnd = fixedHwnd != IntPtr.Zero ? fixedHwnd : finder.Find();

            if (hwnd == IntPtr.Zero)
            {
                if (!warnedNotFound)
                {
                    Console.WriteLine("[wait] game window not found. Use --list-windows to find it, or --window <text>.");
                    warnedNotFound = true;
                }
                if (once) break;
                Thread.Sleep(opts.IntervalMs);
                continue;
            }
            warnedNotFound = false;

            if (hwnd != currentTarget)
            {
                currentTarget = hwnd;
                if (opts.Verbose || once)
                {
                    Native.GetClientRect(hwnd, out RECT rr);
                    Console.WriteLine($"[target] '{Native.GetWindowText(hwnd)}' hwnd=0x{hwnd.ToInt64():X} {rr.Right - rr.Left}x{rr.Bottom - rr.Top}");
                }
            }

            using Bitmap? bmp = ScreenCapture.CaptureClient(hwnd);
            if (bmp == null)
            {
                if (opts.Verbose) Console.WriteLine("[wait] capture failed");
                if (once) break;
                Thread.Sleep(opts.IntervalMs);
                continue;
            }

            if (opts.Verbose && ScreenCapture.LastMethod != lastCaptureMethod)
            {
                lastCaptureMethod = ScreenCapture.LastMethod;
                Console.WriteLine("[capture] " + lastCaptureMethod);
            }

            if (opts.SaveShot != null)
            {
                try
                {
                    bmp.Save(opts.SaveShot, System.Drawing.Imaging.ImageFormat.Png);
                    Console.WriteLine("[shot] saved " + opts.SaveShot + " (" + bmp.Width + "x" + bmp.Height + ")");
                }
                catch (Exception ex) { Console.Error.WriteLine("[shot] " + ex.Message); }
                opts.SaveShot = null;
            }

            Bitmap ocrSource = bmp;
            Bitmap? cropped = null;
            if (opts.Region is Rectangle region)
            {
                cropped = ScreenCapture.Crop(bmp, region);
                ocrSource = cropped;
            }

            List<OcrLineResult> lines;
            try
            {
                lines = OcrReader.RecognizeLines(ocrSource, grey);
            }
            catch (Exception ex)
            {
                cropped?.Dispose();
                if (opts.Verbose) Console.WriteLine("[ocr error] " + ex.Message);
                if (once) break;
                Thread.Sleep(opts.IntervalMs);
                continue;
            }
            cropped?.Dispose();

            var kept = new List<OcrLineResult>();
            foreach (var ln in lines)
            {
                if (opts.Verbose)
                    Console.WriteLine($"[line] grey={ln.Greyed} lum={ln.Luminance:F0} sat={ln.Saturation:F0} \"{ln.Text}\"");
                if (!ln.Greyed && ln.Text.Length > 0) kept.Add(ln);
            }

            kept = OcrReader.OrderReading(kept);
            string norm = TextStabilizer.Normalize(string.Join("\n", kept.ConvertAll(l => l.Text)));
            if (opts.Verbose || once) Console.WriteLine("[ocr] " + norm);

            if (once)
            {
                if (norm.Length > 0) { LastSpokenText = norm; Speech.Say(norm); }
                break;
            }

            if (ReadNowRequested)
            {
                ReadNowRequested = false;
                if (norm.Length > 0)
                {
                    LastSpokenText = norm;
                    Speech.Say(norm);
                    Console.WriteLine("[read now] " + norm);
                }
            }
            else if (SpeakingEnabled && stabilizer.Feed(norm))
            {
                LastSpokenText = norm;
                Speech.Say(norm);
                Console.WriteLine("[speak] " + norm);
            }

            Thread.Sleep(opts.IntervalMs);
        }
    }
}
