using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace LatigoCursor.Cursors;

/// <summary>
/// Generates high-contrast 48x48 32-bit BGRA Windows .cur files for the whip grip pointer (idle + crack frames)
/// and a matching system tray icon.
/// </summary>
public static class WhipCursorGenerator
{
    public const int CursorSize = 48;
    public const ushort HotspotX = 4;
    public const ushort HotspotY = 4;

    public sealed record WhipCursorAssets(string IdleCursorPath, string Crack1CursorPath, string Crack2CursorPath);

    public static WhipCursorAssets EnsureCursorFiles(string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);

        string idlePath = Path.Combine(outputDirectory, "whip_idle.cur");
        string crack1Path = Path.Combine(outputDirectory, "whip_crack_1.cur");
        string crack2Path = Path.Combine(outputDirectory, "whip_crack_2.cur");

        using (var bmp = RenderWhipBitmap(frame: 0))
            SaveAsCurFile(bmp, idlePath, HotspotX, HotspotY);

        using (var bmp = RenderWhipBitmap(frame: 1))
            SaveAsCurFile(bmp, crack1Path, HotspotX, HotspotY);

        using (var bmp = RenderWhipBitmap(frame: 2))
            SaveAsCurFile(bmp, crack2Path, HotspotX, HotspotY);

        return new WhipCursorAssets(idlePath, crack1Path, crack2Path);
    }

    public static Icon CreateTrayIcon()
    {
        using var bmp = RenderWhipBitmap(frame: 0);
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    /// <summary>
    /// The cursor is the whip's grip: its front end (where the thong attaches) is the hotspot and the thong
    /// itself is simulated on the overlay. frame 0 = at rest; frames 1-2 = wrist snap, grip tilted.
    /// </summary>
    internal static Bitmap RenderWhipBitmap(int frame)
    {
        var bmp = new Bitmap(CursorSize, CursorSize, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        float tilt = frame switch { 1 => -14f, 2 => -6f, _ => 0f };
        g.TranslateTransform(HotspotX, HotspotY);
        g.RotateTransform(tilt);
        g.TranslateTransform(-HotspotX, -HotspotY);

        var collar = new PointF(HotspotX, HotspotY);
        var butt = new PointF(32f, 32f);

        // Halo + dark outline so the grip reads on light and dark backgrounds
        using (var halo = RoundPen(Color.FromArgb(170, 255, 255, 255), 10.4f))
            g.DrawLine(halo, butt, collar);
        using (var dark = RoundPen(Color.FromArgb(255, 26, 14, 6), 8.4f))
            g.DrawLine(dark, butt, collar);
        using (var mid = RoundPen(Color.FromArgb(255, 88, 46, 19), 6.2f))
            g.DrawLine(mid, butt, collar);
        using (var hi = RoundPen(Color.FromArgb(170, 165, 104, 54), 1.4f))
            g.DrawLine(hi, butt.X - 2.6f, butt.Y - 0.8f, collar.X + 1.6f, collar.Y - 0.4f);

        // Braided grip
        using (var grip = RoundPen(Color.FromArgb(150, 28, 14, 5), 0.8f))
        {
            for (float s = 0.18f; s < 0.86f; s += 0.11f)
            {
                float px = butt.X + (collar.X - butt.X) * s, py = butt.Y + (collar.Y - butt.Y) * s;
                g.DrawLine(grip, px - 1.6f, py + 3.0f, px + 3.0f, py - 1.6f);
            }
        }

        // Turk's-head knots at the butt and at the front where the thong attaches
        using (var knot = new SolidBrush(Color.FromArgb(255, 62, 32, 13)))
        using (var knotEdge = new Pen(Color.FromArgb(255, 26, 14, 6), 1f))
        using (var knotHalo = new Pen(Color.FromArgb(170, 255, 255, 255), 1f))
        {
            g.DrawEllipse(knotHalo, butt.X - 5.2f, butt.Y - 5.2f, 10.4f, 10.4f);
            g.FillEllipse(knot, butt.X - 4.4f, butt.Y - 4.4f, 8.8f, 8.8f);
            g.DrawEllipse(knotEdge, butt.X - 4.4f, butt.Y - 4.4f, 8.8f, 8.8f);
            g.FillEllipse(knot, collar.X - 3.2f, collar.Y - 3.2f, 6.4f, 6.4f);
            g.DrawEllipse(knotEdge, collar.X - 3.2f, collar.Y - 3.2f, 6.4f, 6.4f);
        }

        return bmp;
    }

    private static Pen RoundPen(Color color, float width) =>
        new(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };

    /// <summary>
    /// Writes a standard 32-bit BGRA DIB Windows .CUR file (100% compatible with Win32 LoadImage).
    /// </summary>
    private static void SaveAsCurFile(Bitmap bitmap, string filePath, ushort hotspotX, ushort hotspotY)
    {
        int w = bitmap.Width;
        int h = bitmap.Height;

        int xorSize = w * h * 4;
        int andRowBytes = ((w + 31) / 32) * 4;
        int andSize = andRowBytes * h;
        int dibSize = 40 + xorSize + andSize;

        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        // ICONDIR (6 bytes)
        bw.Write((ushort)0); // Reserved
        bw.Write((ushort)2); // Type = 2 (.CUR)
        bw.Write((ushort)1); // Image count = 1

        // ICONDIRENTRY (16 bytes)
        bw.Write((byte)(w >= 256 ? 0 : w));
        bw.Write((byte)(h >= 256 ? 0 : h));
        bw.Write((byte)0);        // ColorCount
        bw.Write((byte)0);        // Reserved
        bw.Write(hotspotX);       // Hotspot X
        bw.Write(hotspotY);       // Hotspot Y
        bw.Write((uint)dibSize);  // BytesInRes
        bw.Write((uint)22);       // ImageOffset (6 + 16)

        // BITMAPINFOHEADER (40 bytes)
        bw.Write((uint)40);        // biSize
        bw.Write(w);               // biWidth
        bw.Write(h * 2);           // biHeight (XOR + AND)
        bw.Write((ushort)1);       // biPlanes
        bw.Write((ushort)32);      // biBitCount
        bw.Write((uint)0);         // biCompression = BI_RGB
        bw.Write((uint)(xorSize + andSize)); // biSizeImage
        bw.Write(0);               // biXPelsPerMeter
        bw.Write(0);               // biYPelsPerMeter
        bw.Write((uint)0);         // biClrUsed
        bw.Write((uint)0);         // biClrImportant

        // XOR mask: bottom-up BGRA pixels
        var rect = new Rectangle(0, 0, w, h);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] row = new byte[w * 4];
            for (int y = h - 1; y >= 0; y--)
            {
                IntPtr rowPtr = IntPtr.Add(data.Scan0, y * data.Stride);
                Marshal.Copy(rowPtr, row, 0, row.Length);
                bw.Write(row);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        // AND mask: bottom-up 1bpp (0 = opaque/use alpha, 1 = transparent)
        byte[] andMask = new byte[andSize];
        bw.Write(andMask);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

