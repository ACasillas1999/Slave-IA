using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace LatigoCursor.UI;

/// <summary>
/// Hosts the physics whip that hangs from the cursor: steps the rope every frame and redraws only when it moved.
/// </summary>
internal sealed class WhipRenderElement : FrameworkElement
{
    private readonly WhipRope _rope = new();
    private readonly Func<Point> _anchorSource;
    private long _lastTicks;
    private bool _whipVisible = true;

    public WhipRenderElement(Func<Point> anchorSource)
    {
        _anchorSource = anchorSource;
        IsHitTestVisible = false;
        CompositionTarget.Rendering += OnCompositionRendering;
    }

    public bool WhipVisible
    {
        get => _whipVisible;
        set
        {
            _whipVisible = value;
            _rope.Invalidate(); // re-hang from the cursor when shown again
            InvalidateVisual();
        }
    }

    public void Crack(double dirX, double dirY, bool isFlick) => _rope.Crack(new Vector(dirX, dirY), isFlick);

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = _lastTicks == 0 ? 1.0 / 60.0 : (now - _lastTicks) / (double)Stopwatch.Frequency;
        _lastTicks = now;

        if (_whipVisible && _rope.Advance(_anchorSource(), dt))
            InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_whipVisible)
            WhipRope.Draw(dc, _rope);
    }
}

/// <summary>
/// Verlet rope pinned at the cursor. Bending stiffness fades toward the tip so it behaves like a tapered thong.
/// </summary>
internal sealed class WhipRope
{
    public const int Nodes = 36;
    public const double SegmentLength = 4.6; // ~160 px thong
    // Matches the crack offset baked into the whip_crack WAVs (~82 ms) so sight and sound line up.
    public const double CrackDelay = 0.085;

    private const double Gravity = 1500.0;
    private const double Step = 1.0 / 240.0;
    private const double Damping = 0.996;
    private const int Iterations = 14;
    private const double AirLife = 0.42;

    // The cursor grip points down-right from the hotspot, so the thong leaves it heading up-left.
    private static readonly Vector ExitDir = new(-0.7071, -0.7071);

    public readonly Point[] P = new Point[Nodes];
    private readonly Point[] _prev = new Point[Nodes];
    private readonly Point[] _lastDrawn = new Point[Nodes];
    private readonly Random _rng = new();
    private Point _anchor;
    private bool _initialized;
    private double _accum;
    private double _pendingCrackAt = -1;

    public double Time { get; private set; }
    public Point PrevTip { get; private set; }
    public double TipSpeed { get; private set; }
    public List<CrackAir> Airs { get; } = new();

    public void Invalidate() => _initialized = false;

    public void Reset(Point anchor)
    {
        var hang = new Vector(-0.25, 1);
        hang.Normalize();
        for (int i = 0; i < Nodes; i++)
            P[i] = _prev[i] = _lastDrawn[i] = anchor + hang * (SegmentLength * i);
        _anchor = anchor;
        PrevTip = P[^1];
        _accum = 0;
        _initialized = true;
    }

    /// <summary>Advances the simulation to follow the cursor. Returns true when something visible changed.</summary>
    public bool Advance(Point anchor, double frameDt)
    {
        if (!_initialized || (anchor - _anchor).Length > 900) Reset(anchor);

        frameDt = Math.Clamp(frameDt, 0.0, 0.05);
        _accum += frameDt;
        int steps = (int)(_accum / Step);
        _accum -= steps * Step;

        Point tipBefore = P[^1];
        Point from = _anchor;
        for (int s = 1; s <= steps; s++)
        {
            // Interpolate the cursor across substeps so fast mouse moves swing the rope instead of teleporting it
            Integrate(from + (anchor - from) * ((double)s / steps));
            Time += Step;
            if (_pendingCrackAt >= 0 && Time >= _pendingCrackAt)
            {
                SpawnAir();
                _pendingCrackAt = -1;
                // The crack dumps most of the thong's energy, so it recoils and drops instead of spinning on
                for (int i = 1; i < Nodes; i++)
                    _prev[i] = P[i] - (P[i] - _prev[i]) * 0.3;
            }
        }
        if (steps > 0) _anchor = anchor;

        PrevTip = tipBefore;
        TipSpeed = frameDt > 0 ? (P[^1] - tipBefore).Length / frameDt : 0;
        Airs.RemoveAll(a => Time - a.Start > AirLife);

        double moved = 0;
        for (int i = 0; i < Nodes; i++)
        {
            moved = Math.Max(moved, (P[i] - _lastDrawn[i]).LengthSquared);
            _lastDrawn[i] = P[i];
        }
        return moved > 0.0025 || Airs.Count > 0 || _pendingCrackAt >= 0;
    }

    public void Crack(Vector dir, bool isFlick)
    {
        if (!_initialized) return;
        _pendingCrackAt = Time + CrackDelay;

        // A flick already swings the rope through the mouse motion itself
        if (isFlick) return;

        // Wrist snap: spin the thong around the grip toward the click direction (biased upward so it
        // cracks over the cursor), faster toward the tip so it curls and then snaps straight.
        dir += new Vector(0, -0.8);
        if (dir.Length < 1e-6) dir = new Vector(0, -1);
        dir.Normalize();
        Vector r = P[^1] - P[0];
        double sign = r.X * dir.Y - r.Y * dir.X >= 0 ? 1.0 : -1.0;
        const double omega = 26.0;
        for (int i = 1; i < Nodes; i++)
        {
            Vector ri = P[i] - P[0];
            double gain = 0.5 + 0.9 * i / (Nodes - 1.0);
            Vector v = new Vector(-ri.Y, ri.X) * (sign * omega * gain);
            _prev[i] = P[i] - v * Step;
        }
    }

    private void Integrate(Point anchor)
    {
        double g = Gravity * Step * Step;
        for (int i = 1; i < Nodes; i++)
        {
            Vector v = (P[i] - _prev[i]) * Damping;
            _prev[i] = P[i];
            P[i] += v + new Vector(0, g);
        }

        P[0] = _prev[0] = anchor;
        // The first stretch of thong leaves the handle along the handle's axis
        P[1] += (anchor + ExitDir * SegmentLength - P[1]) * 0.35;

        for (int k = 0; k < Iterations; k++)
        {
            for (int i = 1; i < Nodes; i++)
            {
                Vector d = P[i] - P[i - 1];
                double len = d.Length;
                if (len < 1e-9) continue;
                Vector corr = d * ((len - SegmentLength) / len);
                if (i == 1) P[i] -= corr;
                else
                {
                    P[i - 1] += corr * 0.5;
                    P[i] -= corr * 0.5;
                }
            }

            // Bending stiffness: resist folding, strong near the handle, limp at the fall
            // (pull each node toward the midpoint of its neighbours, which also irons out zigzags)
            for (int i = 1; i < Nodes - 1; i++)
            {
                double stiff = 0.04 + 0.22 * (1.0 - (double)i / Nodes);
                Point mid = P[i - 1] + (P[i + 1] - P[i - 1]) * 0.5;
                P[i] += (mid - P[i]) * stiff;
            }
        }
    }

    private void SpawnAir()
    {
        Vector motion = P[^1] - P[^2];
        double baseAngle = Math.Atan2(motion.Y, motion.X);
        var puffs = new PuffParticle[7];
        for (int i = 0; i < puffs.Length; i++)
        {
            // Dust is thrown mostly along the direction the tip was travelling
            double angle = baseAngle + (_rng.NextDouble() - 0.5) * 2.4;
            double speed = 50.0 + _rng.NextDouble() * 150.0;
            puffs[i] = new PuffParticle(Math.Cos(angle) * speed, Math.Sin(angle) * speed, 3.0 + _rng.NextDouble() * 4.0);
        }
        Airs.Add(new CrackAir(P[^1], Time, puffs));
    }

    // ---------------------------------------------------------------- drawing

    private const double ThongEnd = 0.85;   // fraction of length where the thong becomes the fall
    private const double CrackerStart = 0.95;

    private static readonly Brush LeatherBrush = Frozen(new SolidColorBrush(Color.FromRgb(108, 60, 28)));
    private static readonly Brush HighlightBrush = Frozen(new SolidColorBrush(Color.FromArgb(150, 190, 125, 70)));
    private static readonly Pen OutlinePen = FrozenPen(Color.FromRgb(30, 16, 7), 1.1);
    private static readonly Pen BraidPen = FrozenPen(Color.FromArgb(120, 35, 18, 6), 0.8);
    private static readonly Pen FallOutlinePen = FrozenPen(Color.FromRgb(30, 16, 7), 2.6);
    private static readonly Pen FallPen = FrozenPen(Color.FromRgb(176, 126, 74), 1.3);
    private static readonly Pen CrackerOutlinePen = FrozenPen(Color.FromArgb(200, 30, 16, 7), 2.4);
    private static readonly Pen CrackerPen = FrozenPen(Color.FromRgb(236, 228, 208), 0.9);
    private static readonly Pen TrailLightPen = FrozenPen(Color.FromArgb(130, 255, 255, 255), 1.2);
    private static readonly Pen TrailDarkPen = FrozenPen(Color.FromArgb(60, 0, 0, 0), 2.4);
    private static readonly Pen ShockLightPen = FrozenPen(Color.FromArgb(170, 255, 255, 255), 1.4);
    private static readonly Pen ShockDarkPen = FrozenPen(Color.FromArgb(70, 0, 0, 0), 1.4);
    private static readonly Brush PuffBrush = Frozen(new RadialGradientBrush(
        Color.FromArgb(200, 214, 208, 196), Color.FromArgb(0, 214, 208, 196)));

    public static void Draw(DrawingContext dc, WhipRope rope)
    {
        if (!rope._initialized) return;

        // One-frame motion blur behind a fast tip
        if (rope.TipSpeed > 1800)
        {
            dc.DrawLine(TrailDarkPen, rope.PrevTip, rope.P[^1]);
            dc.DrawLine(TrailLightPen, rope.PrevTip, rope.P[^1]);
        }

        DrawThong(dc, rope.P);

        foreach (var air in rope.Airs)
            DrawCrackAir(dc, air, rope.Time - air.Start);
    }

    private static double WidthAt(double x) => 1.5 + 4.2 * Math.Pow(Math.Max(0.0, 1.0 - x / ThongEnd), 1.1);

    private static void DrawThong(DrawingContext dc, Point[] c)
    {
        int last = c.Length - 1;
        int iFall = (int)Math.Round(ThongEnd * last);
        int iCracker = (int)Math.Round(CrackerStart * last);

        var normals = new Vector[c.Length];
        var tangents = new Vector[c.Length];
        var widths = new double[c.Length];
        for (int i = 0; i < c.Length; i++)
        {
            Vector tan = c[Math.Min(i + 1, last)] - c[Math.Max(i - 1, 0)];
            if (tan.Length < 1e-6) tan = new Vector(1, 0);
            tan.Normalize();
            tangents[i] = tan;
            normals[i] = new Vector(-tan.Y, tan.X);
            widths[i] = WidthAt((double)i / last);
        }

        // Fall (lighter leather strip) and cracker (frayed strands) first, so the thong overlaps them
        var fall = Polyline(c, iFall, iCracker);
        dc.DrawGeometry(null, FallOutlinePen, fall);
        dc.DrawGeometry(null, FallPen, fall);

        dc.DrawGeometry(null, CrackerOutlinePen, Polyline(c, iCracker, last));
        Point mid = c[(iCracker + last) / 2];
        for (int k = -1; k <= 1; k++)
        {
            dc.DrawLine(CrackerPen, c[iCracker], mid + normals[last] * (k * 0.8));
            dc.DrawLine(CrackerPen, mid + normals[last] * (k * 0.8), c[last] + normals[last] * (k * 2.2));
        }

        // Tapered thong
        dc.DrawGeometry(LeatherBrush, OutlinePen, Taper(c, normals, widths, 0, iFall, 1.0, 0.0));
        dc.DrawGeometry(HighlightBrush, null, Taper(c, normals, widths, 0, iFall, 0.22, 0.2));

        // Braid: alternating diagonal ticks read as plaited leather
        for (int i = 1; i < iFall; i++)
        {
            double half = widths[i] * 0.42;
            Vector slant = tangents[i] * ((i & 1) == 0 ? 1.3 : -1.3);
            dc.DrawLine(BraidPen, c[i] + normals[i] * half + slant, c[i] - normals[i] * half - slant);
        }
    }

    private static void DrawCrackAir(DrawingContext dc, CrackAir air, double v)
    {
        // Pressure ring: a light and a dark edge so it reads like refraction on any background
        if (v < 0.16)
        {
            double r = 4.0 + 52.0 * (1.0 - Math.Exp(-v / 0.045));
            dc.PushOpacity(1.0 - v / 0.16);
            dc.DrawEllipse(null, ShockDarkPen, air.At, r + 1.3, r + 1.3);
            dc.DrawEllipse(null, ShockLightPen, air.At, r, r);
            dc.DrawEllipse(null, ShockLightPen, air.At, r * 0.55, r * 0.55);
            dc.Pop();
        }

        double k = 1.0 - Math.Exp(-v / 0.09);
        dc.PushOpacity(0.6 * Math.Pow(Math.Max(0.0, 1.0 - v / AirLife), 1.5));
        foreach (var p in air.Puffs)
        {
            var pos = new Point(air.At.X + p.Vx * 0.09 * k, air.At.Y + p.Vy * 0.09 * k + 10.0 * v);
            double r = p.Radius * (1.0 + 2.5 * k);
            dc.DrawEllipse(PuffBrush, null, pos, r, r);
        }
        dc.Pop();
    }

    private static StreamGeometry Polyline(Point[] c, int from, int to)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(c[from], isFilled: false, isClosed: false);
            for (int i = from + 1; i <= to; i++)
                ctx.LineTo(c[i], isStroked: true, isSmoothJoin: true);
        }
        geo.Freeze();
        return geo;
    }

    /// <summary>Closed outline of a variable-width band along the centerline.</summary>
    private static StreamGeometry Taper(Point[] c, Vector[] nrm, double[] w, int from, int to, double widthScale, double offset)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (int i = from; i <= to; i++)
            {
                Point p = c[i] + nrm[i] * (w[i] * (offset + widthScale * 0.5));
                if (i == from) ctx.BeginFigure(p, isFilled: true, isClosed: true);
                else ctx.LineTo(p, isStroked: true, isSmoothJoin: true);
            }
            for (int i = to; i >= from; i--)
                ctx.LineTo(c[i] + nrm[i] * (w[i] * (offset - widthScale * 0.5)), isStroked: true, isSmoothJoin: true);
        }
        geo.Freeze();
        return geo;
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static Pen FrozenPen(Color color, double thickness) => Frozen(new Pen(new SolidColorBrush(color), thickness)
    {
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round,
        LineJoin = PenLineJoin.Round
    });

    internal sealed record CrackAir(Point At, double Start, PuffParticle[] Puffs);

    internal readonly record struct PuffParticle(double Vx, double Vy, double Radius);
}
