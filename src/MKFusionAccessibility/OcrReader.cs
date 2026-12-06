using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace MKFusionAccessibility;

internal sealed class GreyFilter
{
    public bool Enabled = true;

    /// <summary>Text dimmer than this (0-255) and grey is treated as disabled/greyed-out.</summary>
    public double MinLuminance = 168;

    /// <summary>Text with saturation below this (0-100) is treated as "grey" rather than colored.</summary>
    public double MinSaturation = 42;
}

internal sealed class OcrLineResult
{
    public string Text = string.Empty;
    public Rectangle Bounds;
    public double Luminance = -1;
    public double Saturation = -1;
    public bool Greyed;
}

internal static class OcrReader
{
    private static OcrEngine? _engine;
    private static readonly object _lock = new();

    private static OcrEngine Engine
    {
        get
        {
            lock (_lock)
            {
                if (_engine != null) return _engine;

                foreach (var tag in new[] { "en-US", "en-GB", "en" })
                {
                    try
                    {
                        var lang = new Language(tag);
                        if (OcrEngine.IsLanguageSupported(lang))
                        {
                            var e = OcrEngine.TryCreateFromLanguage(lang);
                            if (e != null) { _engine = e; return e; }
                        }
                    }
                    catch { /* try next */ }
                }

                var up = OcrEngine.TryCreateFromUserProfileLanguages();
                if (up != null) { _engine = up; return up; }

                throw new InvalidOperationException(
                    "No Windows OCR language is available. Install an OCR language pack via " +
                    "Settings > Time & Language > Language & region.");
            }
        }
    }

    /// <summary>OCR every line, optionally classifying greyed-out (disabled) text.</summary>
    public static List<OcrLineResult> RecognizeLines(Bitmap bmp, GreyFilter? grey)
    {
        using var sb = ToSoftwareBitmap(bmp);
        var result = Await(Engine.RecognizeAsync(sb));

        var lines = new List<OcrLineResult>();
        foreach (var line in result.Lines)
        {
            var info = new OcrLineResult { Text = line.Text };

            // OcrLine has no bounding box; union the word boxes instead.
            Rectangle rect = Rectangle.Empty;
            foreach (var word in line.Words)
            {
                var wr = word.BoundingRect;
                var wr2 = new Rectangle(
                    (int)Math.Round(wr.X), (int)Math.Round(wr.Y),
                    Math.Max(1, (int)Math.Round(wr.Width)), Math.Max(1, (int)Math.Round(wr.Height)));
                rect = rect.IsEmpty ? wr2 : Rectangle.Union(rect, wr2);
            }
            info.Bounds = rect;

            if (grey != null && grey.Enabled && !rect.IsEmpty)
            {
                var (lum, sat) = AnalyzeColors(bmp, rect);
                info.Luminance = lum;
                info.Saturation = sat;

                if (lum >= 0)
                {
                    // Dim + neutral == disabled/greyed-out. Bright white and colored text stay active.
                    bool dimNeutral = sat < grey.MinSaturation && lum < grey.MinLuminance && lum > 55;
                    info.Greyed = dimNeutral;
                }
            }

            lines.Add(info);
        }
        return lines;
    }

    /// <summary>Convenience: all recognized text (used by the self-test).</summary>
    public static string Recognize(Bitmap bmp)
    {
        var lines = RecognizeLines(bmp, null);
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(line.Text);
        }
        return sb.ToString();
    }

    /// <summary>Sort lines into natural reading order: top-to-bottom, then left-to-right.</summary>
    public static List<OcrLineResult> OrderReading(List<OcrLineResult> lines)
    {
        if (lines.Count <= 1) return lines;

        var heights = lines.Where(l => l.Bounds.Height > 0).Select(l => (double)l.Bounds.Height)
                           .OrderBy(h => h).ToList();
        double medH = heights.Count > 0 ? heights[heights.Count / 2] : 20;
        double band = Math.Max(8.0, medH * 0.6);

        return lines
            .Select((l, i) => new
            {
                Line = l,
                Index = i,
                Row = (int)Math.Round((l.Bounds.Y + l.Bounds.Height / 2.0) / band)
            })
            .OrderBy(t => t.Row)
            .ThenBy(t => t.Line.Bounds.X)
            .ThenBy(t => t.Index)
            .Select(t => t.Line)
            .ToList();
    }

    // Estimate the luminance and saturation of the "text" pixels inside a line box.
    private static (double lum, double sat) AnalyzeColors(Bitmap bmp, Rectangle r)
    {
        int x0 = Math.Clamp(r.X, 0, Math.Max(0, bmp.Width - 1));
        int y0 = Math.Clamp(r.Y, 0, Math.Max(0, bmp.Height - 1));
        int x1 = Math.Clamp(r.Right, 1, bmp.Width);
        int y1 = Math.Clamp(r.Bottom, 1, bmp.Height);
        int w = x1 - x0, h = y1 - y0;
        if (w <= 0 || h <= 0) return (-1, -1);

        int stepX = Math.Max(1, w / 40);
        int stepY = Math.Max(1, h / 10);

        var lums = new List<double>();
        var sats = new List<double>();

        for (int y = y0; y < y1; y += stepY)
        {
            for (int x = x0; x < x1; x += stepX)
            {
                var c = bmp.GetPixel(x, y);
                double rr = c.R, gg = c.G, bb = c.B;
                double lum = 0.299 * rr + 0.587 * gg + 0.114 * bb;
                double mx = Math.Max(rr, Math.Max(gg, bb));
                double mn = Math.Min(rr, Math.Min(gg, bb));
                double sat = mx <= 0 ? 0 : (mx - mn) / mx * 100.0;
                lums.Add(lum);
                sats.Add(sat);
            }
        }

        if (lums.Count < 4) return (-1, -1);

        var sorted = new List<double>(lums);
        sorted.Sort();
        double median = sorted[sorted.Count / 2]; // background estimate (dominant color)

        int nB = 0, nD = 0;
        double sumB = 0, sumD = 0;
        var satB = new List<double>();
        var satD = new List<double>();

        for (int i = 0; i < lums.Count; i++)
        {
            double d = lums[i] - median;
            if (d > 18) { nB++; sumB += lums[i]; satB.Add(sats[i]); }
            else if (d < -18) { nD++; sumD += lums[i]; satD.Add(sats[i]); }
        }

        if (nB == 0 && nD == 0) return (median, 0); // flat region, no real text

        // The larger contrast group is assumed to be the glyph strokes.
        if (nB >= nD) return (sumB / nB, satB.Average());
        return (sumD / nD, satD.Average());
    }

    private static SoftwareBitmap ToSoftwareBitmap(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Bmp);
        byte[] bytes = ms.ToArray();

        var ras = new InMemoryRandomAccessStream();
        using (var dw = new DataWriter(ras.GetOutputStreamAt(0)))
        {
            dw.WriteBytes(bytes);
            Await(dw.StoreAsync());
            dw.DetachStream();
        }
        ras.Seek(0);

        var decoder = Await(BitmapDecoder.CreateAsync(ras));
        return Await(decoder.GetSoftwareBitmapAsync());
    }

    // Blocking bridge for WinRT IAsyncOperation without depending on AsTask().
    private static T Await<T>(IAsyncOperation<T> op)
    {
        T result = default!;
        Exception? error = null;
        using var done = new ManualResetEventSlim(false);

        op.Completed = (info, status) =>
        {
            try
            {
                if (status == AsyncStatus.Completed) result = info.GetResults();
                else if (status == AsyncStatus.Error) error = info.ErrorCode;
                else error = new OperationCanceledException();
            }
            catch (Exception ex) { error = ex; }
            finally { done.Set(); }
        };

        done.Wait();
        if (error != null) throw error;
        return result;
    }

    public static int SelfTest()
    {
        int code = 0;

        try
        {
            using var bmp = new Bitmap(760, 240);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using var font = new Font("Arial", 46, FontStyle.Bold, GraphicsUnit.Pixel);
                using var brush = new SolidBrush(Color.Black);
                g.DrawString("HELLO ACCESSIBILITY 123", font, brush, new PointF(20, 40));
                g.DrawString("MKFusion test 42", font, brush, new PointF(20, 130));
            }

            string text = Recognize(bmp);
            Console.WriteLine("[selftest] OCR result:");
            Console.WriteLine(text);

            string compact = text.Replace(" ", string.Empty);
            bool ok = compact.Contains("HELLO", StringComparison.OrdinalIgnoreCase) || text.Contains("123");
            Console.WriteLine(ok ? "[selftest] OCR PASS" : "[selftest] OCR FAILED - expected words not found");
            if (!ok) code = 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[selftest] OCR ERROR: " + ex);
            code = 1;
        }

        // Validate greyed-out detection: white text = active, grey text = disabled.
        try
        {
            using var bmp = new Bitmap(760, 220);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Black);
                using var font = new Font("Arial", 44, FontStyle.Bold, GraphicsUnit.Pixel);
                using var active = new SolidBrush(Color.White);
                using var disabled = new SolidBrush(Color.FromArgb(120, 120, 120));
                g.DrawString("ACTIVE OPTION", font, active, new PointF(20, 30));
                g.DrawString("DISABLED OPTION", font, disabled, new PointF(20, 120));
            }

            var lines = RecognizeLines(bmp, new GreyFilter());
            Console.WriteLine("[selftest] grey detection:");
            foreach (var ln in lines)
                Console.WriteLine($"  grey={ln.Greyed} lum={ln.Luminance:F0} sat={ln.Saturation:F0} \"{ln.Text}\"");

            var bright = lines.Where(l => l.Luminance > 220).ToList();
            var dim = lines.Where(l => l.Luminance > 85 && l.Luminance < 155).ToList();
            bool ok2 = bright.Count > 0 && bright.TrueForAll(l => !l.Greyed)
                       && dim.Count > 0 && dim.TrueForAll(l => l.Greyed);
            Console.WriteLine(ok2 ? "[selftest] GREY PASS" : "[selftest] GREY FAILED - check luminance thresholds");
            if (!ok2) code = 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[selftest] GREY ERROR: " + ex);
            code = 1;
        }

        return code;
    }
}
