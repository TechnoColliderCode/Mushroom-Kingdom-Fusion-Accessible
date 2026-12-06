using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace MKFusionAccessibility;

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

    public static string Recognize(Bitmap bmp)
    {
        using var sb = ToSoftwareBitmap(bmp);
        var result = Await(Engine.RecognizeAsync(sb));

        var outSb = new StringBuilder();
        foreach (var line in result.Lines)
        {
            if (outSb.Length > 0) outSb.Append('\n');
            outSb.Append(line.Text);
        }
        return outSb.ToString();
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
            Console.WriteLine(ok ? "[selftest] PASS" : "[selftest] FAILED - expected words not found");
            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[selftest] ERROR: " + ex);
            return 1;
        }
    }
}
