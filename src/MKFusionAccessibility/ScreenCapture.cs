using System;
using System.Drawing;
using System.Drawing.Imaging;

namespace MKFusionAccessibility;

internal static class ScreenCapture
{
    public static Bitmap? CaptureClient(IntPtr hwnd)
    {
        if (!Native.GetClientRect(hwnd, out RECT cr)) return null;
        int w = cr.Right - cr.Left;
        int h = cr.Bottom - cr.Top;
        if (w <= 0 || h <= 0) return null;

        var pt = new POINT { X = 0, Y = 0 };
        if (Native.ClientToScreen(hwnd, ref pt))
        {
            var shot = CaptureScreenRegion(pt.X, pt.Y, w, h);
            if (shot != null && !IsMostlyBlack(shot)) return shot;
            shot?.Dispose();
        }

        return CapturePrintWindowClient(hwnd, w, h);
    }

    public static Bitmap CaptureScreenRegion(int x, int y, int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(x, y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        return bmp;
    }

    public static Bitmap Crop(Bitmap src, Rectangle region)
    {
        int x = Math.Clamp(region.X, 0, Math.Max(0, src.Width - 1));
        int y = Math.Clamp(region.Y, 0, Math.Max(0, src.Height - 1));
        int w = Math.Min(region.Width, src.Width - x);
        int h = Math.Min(region.Height, src.Height - y);
        if (w <= 0) w = 1;
        if (h <= 0) h = 1;
        return src.Clone(new Rectangle(x, y, w, h), PixelFormat.Format32bppArgb);
    }

    private static Bitmap? CapturePrintWindowClient(IntPtr hwnd, int cw, int ch)
    {
        if (!Native.GetWindowRect(hwnd, out RECT wr)) return null;
        int ww = wr.Right - wr.Left;
        int wh = wr.Bottom - wr.Top;
        if (ww <= 0 || wh <= 0) return null;

        using var full = new Bitmap(ww, wh, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(full))
        {
            IntPtr hdc = g.GetHdc();
            try { Native.PrintWindow(hwnd, hdc, Native.PW_RENDERFULLCONTENT); }
            finally { g.ReleaseHdc(hdc); }
        }

        if (IsMostlyBlack(full)) return null;

        var origin = new POINT { X = 0, Y = 0 };
        Native.ClientToScreen(hwnd, ref origin);
        int offX = Math.Clamp(origin.X - wr.Left, 0, Math.Max(0, ww - 1));
        int offY = Math.Clamp(origin.Y - wr.Top, 0, Math.Max(0, wh - 1));
        cw = Math.Min(cw, ww - offX);
        ch = Math.Min(ch, wh - offY);
        if (cw <= 0 || ch <= 0) return null;

        return full.Clone(new Rectangle(offX, offY, cw, ch), PixelFormat.Format32bppArgb);
    }

    public static bool IsMostlyBlack(Bitmap bmp)
    {
        int stepX = Math.Max(1, bmp.Width / 32);
        int stepY = Math.Max(1, bmp.Height / 32);
        int total = 0, black = 0;

        for (int y = 0; y < bmp.Height; y += stepY)
        {
            for (int x = 0; x < bmp.Width; x += stepX)
            {
                var c = bmp.GetPixel(x, y);
                total++;
                if (c.R < 8 && c.G < 8 && c.B < 8) black++;
            }
        }
        return total > 0 && black >= total * 0.97;
    }
}
