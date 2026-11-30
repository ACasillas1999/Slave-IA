using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace LatigoCursor.UI;

public partial class WhipOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly WhipRenderElement _renderer = new();

    public WhipOverlayWindow()
    {
        InitializeComponent();
        RootGrid.Children.Add(_renderer);

        UpdateBoundsToVirtualScreen();
        SourceInitialized += OnSourceInitialized;
    }

    public void UpdateBoundsToVirtualScreen()
    {
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    /// <summary>
    /// Spawns a whip-crack animation at the given physical screen coordinates (pixels).
    /// </summary>
    public void SpawnWhipCrack(int screenPxX, int screenPxY, double dirX, double dirY, bool isFlick)
    {
        Point dipPoint = ScreenPixelsToLocalDip(screenPxX, screenPxY);
        _renderer.AddCrack(dipPoint, dirX, dirY, isFlick);
    }

    private Point ScreenPixelsToLocalDip(int pxX, int pxY)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            var transform = source.CompositionTarget.TransformFromDevice;
            Point screenDip = transform.Transform(new Point(pxX, pxY));
            return new Point(screenDip.X - Left, screenDip.Y - Top);
        }

        return new Point(pxX - Left, pxY - Top);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
}

internal sealed class WhipRenderElement : FrameworkElement
{
    private readonly List<WhipEffect> _effects = new();
    private readonly Random _rng = new();
    private bool _isRenderingHooked;

    public WhipRenderElement()
    {
        IsHitTestVisible = false;
    }

    public void AddCrack(Point tip, double dirX, double dirY, bool isFlick)
    {
        double len = Math.Sqrt(dirX * dirX + dirY * dirY);
        if (len < 0.01)
        {
            dirX = -0.88;
            dirY = -0.47;
        }
        else
        {
            dirX /= len;
            dirY /= len;
        }

        // Flip sign randomly on click so repeated clicks look lively
        double waveSign = _rng.Next(2) == 0 ? 1.0 : -1.0;

        var sparks = new SparkParticle[10];
        for (int i = 0; i < sparks.Length; i++)
        {
            double angle = _rng.NextDouble() * Math.PI * 2.0;
            double speed = (isFlick ? 95.0 : 75.0) + _rng.NextDouble() * 140.0;
            sparks[i] = new SparkParticle(
                Math.Cos(angle) * speed,
                Math.Sin(angle) * speed,
                1.6 + _rng.NextDouble() * 2.2);
        }

        _effects.Add(new WhipEffect
        {
            Tip = tip,
            DirX = dirX,
            DirY = dirY,
            WaveSign = waveSign,
            Length = isFlick ? 175.0 : 135.0,
            StartTicks = Stopwatch.GetTimestamp(),
            DurationSeconds = 0.32,
            Sparks = sparks
        });

        EnsureRenderingHook();
        InvalidateVisual();
    }

    private void EnsureRenderingHook()
    {
        if (!_isRenderingHooked)
        {
            _isRenderingHooked = true;
            CompositionTarget.Rendering += OnCompositionRendering;
        }
    }

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        for (int i = _effects.Count - 1; i >= 0; i--)
        {
            double elapsed = (now - _effects[i].StartTicks) / (double)Stopwatch.Frequency;
            if (elapsed >= _effects[i].DurationSeconds)
            {
                _effects.RemoveAt(i);
            }
        }

        InvalidateVisual();

        if (_effects.Count == 0 && _isRenderingHooked)
        {
            _isRenderingHooked = false;
            CompositionTarget.Rendering -= OnCompositionRendering;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_effects.Count == 0) return;

        long now = Stopwatch.GetTimestamp();
        foreach (var fx in _effects)
        {
            double elapsed = (now - fx.StartTicks) / (double)Stopwatch.Frequency;
            double p = Math.Clamp(elapsed / fx.DurationSeconds, 0.0, 1.0);
            DrawWhipEffect(dc, fx, p);
        }
    }

    private static void DrawWhipEffect(DrawingContext dc, WhipEffect fx, double p)
    {
        // Perpendicular normal to the whip direction
        double perpX = -fx.DirY * fx.WaveSign;
        double perpY = fx.DirX * fx.WaveSign;

        // Handle is behind the tip along -Dir
        Point handle = new(fx.Tip.X - fx.DirX * fx.Length, fx.Tip.Y - fx.DirY * fx.Length);

        // Lash fade out after the crack
        double lashAlpha = p < 0.45 ? 1.0 : Math.Clamp(1.0 - (p - 0.45) / 0.55, 0.0, 1.0);
        if (lashAlpha > 0.02)
        {
            // Motion-blur ghost trails slightly behind in phase
            if (p > 0.05 && p < 0.65)
            {
                DrawLashCurve(dc, handle, fx.Tip, perpX, perpY, Math.Max(0, p - 0.07), lashAlpha * 0.22, thicknessScale: 0.75, isTrail: true);
                DrawLashCurve(dc, handle, fx.Tip, perpX, perpY, Math.Max(0, p - 0.035), lashAlpha * 0.42, thicknessScale: 0.88, isTrail: true);
            }

            // Main braided leather lash
            DrawLashCurve(dc, handle, fx.Tip, perpX, perpY, p, lashAlpha, thicknessScale: 1.0, isTrail: false);
        }

        // Sonic crack starburst + shockwave ring + flying sparks (starts at p = 0.28)
        if (p >= 0.26)
        {
            double cp = Math.Clamp((p - 0.26) / 0.74, 0.0, 1.0);
            double easeOut = 1.0 - Math.Pow(1.0 - cp, 3.0);
            double burstAlpha = Math.Clamp(1.0 - cp, 0.0, 1.0);

            // 1. Expanding shockwave ring
            double ringRadius = 6.0 + easeOut * 38.0;
            byte ringA = (byte)(burstAlpha * 185);
            var ringPen = new Pen(new SolidColorBrush(Color.FromArgb(ringA, 253, 224, 71)), 2.2 * (1.0 - cp * 0.6));
            ringPen.Freeze();
            dc.DrawEllipse(null, ringPen, fx.Tip, ringRadius, ringRadius);

            // 2. Crisp white-gold starburst right at the crack moment
            if (cp < 0.55)
            {
                double starAlpha = 1.0 - (cp / 0.55);
                double rayLen = 10.0 + (1.0 - starAlpha) * 24.0;
                byte goldA = (byte)(starAlpha * 245);
                byte whiteA = (byte)(starAlpha * 255);

                var goldPen = new Pen(new SolidColorBrush(Color.FromArgb(goldA, 250, 204, 21)), 2.4)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round
                };
                goldPen.Freeze();

                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0 + 0.2;
                    double r = (i % 2 == 0) ? rayLen : rayLen * 0.58;
                    var end = new Point(fx.Tip.X + Math.Cos(a) * r, fx.Tip.Y + Math.Sin(a) * r);
                    dc.DrawLine(goldPen, fx.Tip, end);
                }

                var coreBrush = new SolidColorBrush(Color.FromArgb(whiteA, 255, 255, 255));
                coreBrush.Freeze();
                double coreR = 7.0 * starAlpha;
                dc.DrawEllipse(coreBrush, null, fx.Tip, coreR, coreR);
            }

            // 3. Flying spark particles
            double sparkT = cp * 0.24;
            foreach (var sp in fx.Sparks)
            {
                double sx = fx.Tip.X + sp.Vx * sparkT;
                double sy = fx.Tip.Y + sp.Vy * sparkT + 140.0 * sparkT * sparkT;
                byte sa = (byte)(burstAlpha * 240);
                var sparkBrush = new SolidColorBrush(Color.FromArgb(sa, 254, 240, 138));
                sparkBrush.Freeze();
                double r = sp.Radius * (1.0 - cp * 0.5);
                dc.DrawEllipse(sparkBrush, null, new Point(sx, sy), r, r);
            }
        }
    }

    private static void DrawLashCurve(
        DrawingContext dc,
        Point handle,
        Point tip,
        double perpX,
        double perpY,
        double p,
        double alpha,
        double thicknessScale,
        bool isTrail)
    {
        const int steps = 16;
        // Traveling whip wave center moves from 0.1 -> 1.15 as p goes 0 -> 0.45
        double waveCenter = Math.Min(1.25, p * 2.75);
        double crackDamp = p < 0.38 ? 1.0 : Math.Max(0.12, 1.0 - (p - 0.38) * 2.1);

        var pts = new Point[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            double s = (double)i / steps; // 0 = handle, 1 = tip

            // Base interpolation from handle to tip
            double bx = handle.X + (tip.X - handle.X) * s;
            double by = handle.Y + (tip.Y - handle.Y) * s;

            // Traveling Gaussian-windowed sine wave creates the authentic bullwhip loop
            double distFromWave = (s - waveCenter) / 0.24;
            double envelope = Math.Exp(-distFromWave * distFromWave);
            double waveAmp = 42.0 * envelope * crackDamp * Math.Sin(s * Math.PI);
            double SCurve = Math.Sin(s * Math.PI * 2.0 - p * 10.0) * 14.0 * (1.0 - s) * crackDamp;

            // Keep the tip anchored near the crack point once wave reaches it
            double offset = (waveAmp + SCurve) * (1.0 - Math.Pow(s, 6.0));

            pts[i] = new Point(bx + perpX * offset, by + perpY * offset);
        }

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(pts[0], isFilled: false, isClosed: false);
            ctx.PolyLineTo(pts[1..], isStroked: true, isSmoothJoin: true);
        }
        geo.Freeze();

        if (isTrail)
        {
            byte a = (byte)(alpha * 210);
            var trailPen = new Pen(new SolidColorBrush(Color.FromArgb(a, 251, 191, 36)), 3.2 * thicknessScale)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            trailPen.Freeze();
            dc.DrawGeometry(null, trailPen, geo);
            return;
        }

        // Dark outer outline for crisp contrast on any background
        byte aOutline = (byte)(alpha * 235);
        var outlinePen = new Pen(new SolidColorBrush(Color.FromArgb(aOutline, 36, 20, 10)), 6.2 * thicknessScale)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        outlinePen.Freeze();
        dc.DrawGeometry(null, outlinePen, geo);

        // Rich leather body
        byte aBody = (byte)(alpha * 255);
        var bodyPen = new Pen(new SolidColorBrush(Color.FromArgb(aBody, 161, 88, 40)), 3.8 * thicknessScale)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        bodyPen.Freeze();
        dc.DrawGeometry(null, bodyPen, geo);

        // Specular highlight along the leather
        byte aHi = (byte)(alpha * 200);
        var hiPen = new Pen(new SolidColorBrush(Color.FromArgb(aHi, 224, 159, 92)), 1.5 * thicknessScale)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        hiPen.Freeze();
        dc.DrawGeometry(null, hiPen, geo);

        // Red cracker accent at the last segment
        var redPen = new Pen(new SolidColorBrush(Color.FromArgb(aBody, 239, 68, 68)), 2.2)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        redPen.Freeze();
        dc.DrawLine(redPen, pts[steps - 1], pts[steps]);
    }

    private sealed class WhipEffect
    {
        public Point Tip;
        public double DirX;
        public double DirY;
        public double WaveSign;
        public double Length;
        public long StartTicks;
        public double DurationSeconds;
        public SparkParticle[] Sparks = Array.Empty<SparkParticle>();
    }

    private readonly record struct SparkParticle(double Vx, double Vy, double Radius);
}
