using System;
using System.Drawing;

namespace MKFusionAccessibility;

internal sealed class Options
{
    public bool ShowHelp;
    public bool ListWindows;
    public bool SelfTest;
    public bool Verbose;
    public bool Once;
    public string WindowMatch = "";
    public int IntervalMs = 400;
    public int StableReads = 1;
    public string? SaveShot;
    public string? OcrFile;
    public long Hwnd;
    public Rectangle? Region;
    public bool SkipGreyed = true;
    public double GreyLum = 168;
    public double GreySat = 42;


    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "-h":
                case "--help":
                case "/?":
                    o.ShowHelp = true;
                    break;
                case "--list-windows":
                    o.ListWindows = true;
                    break;
                case "--selftest":
                case "--self-test":
                    o.SelfTest = true;
                    break;
                case "-v":
                case "--verbose":
                    o.Verbose = true;
                    break;
                case "--window":
                case "-w":
                    o.WindowMatch = Next(args, ref i);
                    break;
                case "--interval":
                    o.IntervalMs = ParseInt(Next(args, ref i), o.IntervalMs);
                    break;
                case "--stable":
                    o.StableReads = ParseInt(Next(args, ref i), o.StableReads);
                    break;
                case "--once":
                    o.Once = true;
                    break;
                case "--save-shot":
                    o.SaveShot = Next(args, ref i);
                    break;
                case "--ocr-file":
                    o.OcrFile = Next(args, ref i);
                    break;
                case "--hwnd":
                    o.Hwnd = ParseHwnd(Next(args, ref i));
                    break;
                case "--region":
                    o.Region = ParseRect(Next(args, ref i));
                    break;
                case "--skip-greyed":
                    o.SkipGreyed = true;
                    break;
                case "--no-skip-greyed":
                    o.SkipGreyed = false;
                    break;
                case "--grey-lum":
                    o.GreyLum = ParseDouble(Next(args, ref i), o.GreyLum);
                    break;
                case "--grey-sat":
                    o.GreySat = ParseDouble(Next(args, ref i), o.GreySat);
                    break;
                default:
                    throw new ArgumentException("Unknown option: " + args[i]);
            }
        }

        o.IntervalMs = Math.Clamp(o.IntervalMs, 150, 10000);
        o.StableReads = Math.Clamp(o.StableReads, 1, 10);
        return o;
    }

    private static string Next(string[] args, ref int i)
    {
        if (i + 1 >= args.Length) throw new ArgumentException("Missing value for " + args[i]);
        return args[++i];
    }

    private static int ParseInt(string s, int fallback) => int.TryParse(s, out int v) ? v : fallback;

    private static double ParseDouble(string s, double fallback) =>
        double.TryParse(s, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : fallback;

    private static long ParseHwnd(string s)
    {
        s = s.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
        return long.TryParse(s, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out long v) ? v : 0;
    }

    private static Rectangle? ParseRect(string s)
    {
        var parts = s.Split(new[] { ',', ' ', 'x' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4) throw new ArgumentException("--region needs x,y,width,height");
        return new Rectangle(
            int.Parse(parts[0]), int.Parse(parts[1]),
            int.Parse(parts[2]), int.Parse(parts[3]));
    }

    public static void PrintHelp()
    {
        Console.WriteLine(
@"MKFusion Accessibility - a screen reader narrator for Mushroom Kingdom Fusion

Usage:
  MKFusionAccessibility [options]

Options:
  --window <text>    Match the game window by title/process substring (default: auto-detect the game process)
  --interval <ms>    Capture + OCR interval in milliseconds (default: 400)
  --stable <n>       Reads required before new text is spoken (default: 1)
  --list-windows     List visible windows (helps find the game window)
  --once             Capture + OCR a single time, print it, then exit
  --save-shot <png>  Save the captured game image to a PNG (debugging)
  --ocr-file <png>   OCR an existing image file and print the lines (debugging)
  --hwnd <hex>       Target a specific window handle (from --list-windows)
  --region <x,y,w,h> Only OCR part of the game window (e.g. a HUD or dialog box)
  --no-skip-greyed   Read ALL text, including greyed-out/disabled menu items
  --grey-lum <n>     Luminance under which grey text is treated as disabled (default 168)
  --grey-sat <n>     Saturation under which text is treated as grey (default 42)
  --selftest         Run the OCR engine on a generated test image
  --verbose, -v      Print every OCR read to the console
  -h, --help         Show this help

Global hotkeys:
  Ctrl+Alt+F9        Toggle narration on/off
  Ctrl+Alt+F10       Read the current screen now
  Ctrl+Alt+F11       Repeat the last announcement

Notes:
  * Run the game in WINDOWED mode for reliable capture.
  * Speech uses NVDA when running; otherwise UniversalSpeech (if
    UniversalSpeech.dll sits next to the exe); otherwise Windows SAPI.
  * This tool contains NO game files and does not modify the game.");
    }
}
