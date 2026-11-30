using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace LatigoCursor.Cursors;

/// <summary>
/// Generates high-contrast 48x48 32-bit BGRA Windows .cur files for the whip pointer (idle + crack frames)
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
    /// frame 0 = idle coiled whip; frame 1 = whip mid-snap with bright spark; frame 2 = follow-through with fading spark.
    /// </summary>
    private static Bitmap RenderWhipBitmap(int frame)
    {
        var bmp = new Bitmap(CursorSize, CursorSize, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        // Define whip lash path from handle (bottom-right) to tip (top-left hotspot 4,4)
        PointF[] lashPoints = frame switch
        {
            1 => new[]
            {
                new PointF(34, 34),
                new PointF(28, 17),
                new PointF(15, 19),
                new PointF(4, 4)
            },
            2 => new[]
            {
                new PointF(35, 35),
                new PointF(19, 31),
                new PointF(18, 12),
                new PointF(4, 4)
            },
            _ => new[]
            {
                new PointF(34, 34),
                new PointF(18, 39),
                new PointF(30, 12),
                new PointF(4, 4)
            }
        };

        // 1. Subtle white outer halo + dark outline so cursor pops on both light and dark themes
        DrawTaperedBezier(g, lashPoints, startWidth: 7.5f, endWidth: 3.4f, Color.FromArgb(180, 255, 255, 255));
        DrawTaperedBezier(g, lashPoints, startWidth: 5.8f, endWidth: 2.3f, Color.FromArgb(255, 32, 18, 10));

        // 2. Braided brown leather body
        DrawTaperedBezier(g, lashPoints, startWidth: 4.0f, endWidth: 1.5f, Color.FromArgb(255, 139, 76, 36));
        DrawTaperedBezier(g, lashPoints, startWidth: 2.1f, endWidth: 0.9f, Color.FromArgb(220, 198, 128, 68));

        // 3. Red cracker tip right at hotspot (4, 4)
        using (var tipOutline = new Pen(Color.FromArgb(255, 45, 10, 10), 3.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        using (var tipPen = new Pen(Color.FromArgb(255, 239, 68, 68), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(tipOutline, lashPoints[3], new PointF(7.5f, 6.2f));
            g.DrawLine(tipPen, lashPoints[3], new PointF(7.5f, 6.2f));
        }

        // 4. Leather-wrapped handle at bottom-right
        var handleStart = new PointF(32.5f, 32.5f);
        var handleEnd = new PointF(43.0f, 43.0f);

        using (var haloPen = new Pen(Color.FromArgb(190, 255, 255, 255), 8.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(haloPen, handleStart, handleEnd);

        using (var darkHandle = new Pen(Color.FromArgb(255, 38, 22, 12), 6.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(darkHandle, handleStart, handleEnd);

        using (var midHandle = new Pen(Color.FromArgb(255, 110, 58, 26), 4.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(midHandle, handleStart, handleEnd);

        // Brass collar & pommel accents
        using (var brassBrush = new SolidBrush(Color.FromArgb(255, 234, 179, 8)))
        {
            g.FillEllipse(brassBrush, 30.8f, 30.8f, 4.2f, 4.2f);
            g.FillEllipse(brassBrush, 40.6f, 40.6f, 4.4f, 4.4f);
        }

        // 5. Crack flash starburst on active frames
        if (frame == 1 || frame == 2)
        {
            float alpha = frame == 1 ? 1.0f : 0.55f;
            float radius = frame == 1 ? 8.5f : 5.5f;
            DrawSpark(g, new PointF(4, 4), radius, alpha);
        }

        return bmp;
    }

    private static void DrawTaperedBezier(Graphics g, PointF[] p, float startWidth, float endWidth, Color color)
    {
        const int segments = 24;
        PointF prev = p[0];
        for (int i = 1; i <= segments; i++)
        {
            float t = (float)i / segments;
            PointF curr = EvalCubicBezier(p[0], p[1], p[2], p[3], t);
            float w = startWidth + (endWidth - startWidth) * t;
            using var pen = new Pen(color, w)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawLine(pen, prev, curr);
            prev = curr;
        }
    }

    private static PointF EvalCubicBezier(PointF p0, PointF p1, PointF p2, PointF p3, float t)
    {
        float u = 1f - t;
        float tt = t * t;
        float uu = u * u;
        float uuu = uu * u;
        float ttt = tt * t;

        float x = uuu * p0.X + 3 * uu * t * p1.X + 3 * u * tt * p2.X + ttt * p3.X;
        float y = uuu * p0.Y + 3 * uu * t * p1.Y + 3 * u * tt * p2.Y + ttt * p3.Y;
        return new PointF(x, y);
    }

    private static void DrawSpark(Graphics g, PointF center, float radius, float alpha)
    {
        int aGold = (int)(245 * alpha);
        int aWhite = (int)(255 * alpha);

        using var goldPen = new Pen(Color.FromArgb(aGold, 250, 204, 21), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4.0;
            float r = (i % 2 == 0) ? radius : radius * 0.6f;
            float x2 = center.X + (float)(Math.Cos(angle) * r);
            float y2 = center.Y + (float)(Math.Sin(angle) * r);
            g.DrawLine(goldPen, center.X, center.Y, x2, y2);
        }

        using var coreBrush = new SolidBrush(Color.FromArgb(aWhite, 255, 255, 255));
        g.FillEllipse(coreBrush, center.X - 2.5f, center.Y - 2.5f, 5f, 5f);
    }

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

