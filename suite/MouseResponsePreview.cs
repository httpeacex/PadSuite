using System.Drawing.Drawing2D;

namespace PadSuite;

/// <summary>
/// Interactive shadcn/ui-inspired Area Chart supporting both steady-state X/Y response curves
/// and a real-time rolling telemetry stream, with floating hover tooltip and mode switch pills.
/// </summary>
internal sealed class MouseResponsePreview : Control
{
    private readonly float[] _x = new float[65], _y = new float[65];
    private static readonly int[] KnotPercents = { 10, 25, 40, 50, 65, 75, 90 };
    private readonly float[] _knotY = new float[KnotPercents.Length];

    private const int StreamLen = 64;
    private readonly float[] _streamMag = new float[StreamLen];
    private readonly float[] _streamX = new float[StreamLen];
    private int _streamHead;

    private bool _imported;
    private bool _custom;
    private bool _liveMode;
    private float _hoverT = -1f;
    private Rectangle _pillCurve, _pillLive;

    public bool ShowModeToggle { get; set; }

    public MouseResponsePreview()
    {
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Height = 208;
        Cursor = Cursors.Cross;
        AccessibleName = "Предпросмотр кривой X/Y базового профиля";
    }

    public void SetConfig(KbConfig config)
    {
        var imported = config.UseImportedMouse ? config.ImportedMouse : null;
        _imported = imported is not null;
        _custom = !_imported && config.CustomMouseCurve;
        for (int i = 0; i < _x.Length; i++)
        {
            float input = i / 64f;
            _x[i] = KbMapping.ShapeMouseVector(input * config.SensX, 0, config, imported).X;
            _y[i] = KbMapping.ShapeMouseVector(0, input * config.SensY, config, imported).Y;
        }
        if (_custom)
        {
            for (int k = 0; k < KnotPercents.Length; k++)
            {
                float u = KnotPercents[k] / 100f;
                _knotY[k] = KbMapping.ShapeMouseVector(u * config.SensX, 0, config, null).X;
            }
        }
        if (!_liveMode) Invalidate();
    }

    public void PushLiveSample(float stickX, float stickY)
    {
        float mag = Math.Clamp(MathF.Sqrt(stickX * stickX + stickY * stickY), 0f, 1f);
        float absX = Math.Clamp(MathF.Abs(stickX), 0f, 1f);
        bool hadActivity = mag > 0.002f || _streamMag[(_streamHead + StreamLen - 1) % StreamLen] > 0.002f;
        _streamMag[_streamHead] = mag;
        _streamX[_streamHead] = absX;
        _streamHead = (_streamHead + 1) % StreamLen;
        if (_liveMode && hadActivity) Invalidate();
    }

    private Rectangle PlotRect() => new(36, 30, Math.Max(1, Width - 48), Math.Max(1, Height - 52));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!ShowModeToggle || e.Button != MouseButtons.Left) return;
        if (_pillCurve.Contains(e.Location) && _liveMode)
        {
            _liveMode = false;
            Invalidate();
        }
        else if (_pillLive.Contains(e.Location) && !_liveMode)
        {
            _liveMode = true;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (ShowModeToggle && (_pillCurve.Contains(e.Location) || _pillLive.Contains(e.Location)))
        {
            Cursor = Cursors.Hand;
            if (_hoverT >= 0f) { _hoverT = -1f; Invalidate(); }
            return;
        }
        Cursor = Cursors.Cross;
        var plot = PlotRect();
        float next = plot.Contains(e.Location)
            ? Math.Clamp((e.X - plot.Left) / (float)Math.Max(1, plot.Width), 0f, 1f)
            : -1f;
        if (MathF.Abs(next - _hoverT) < 0.004f) return;
        _hoverT = next;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverT < 0f) return;
        _hoverT = -1f;
        Invalidate();
    }

    private static float Sample(float[] arr, float t)
    {
        float pos = Math.Clamp(t, 0f, 1f) * (arr.Length - 1);
        int i0 = (int)pos;
        int i1 = Math.Min(arr.Length - 1, i0 + 1);
        float frac = pos - i0;
        return arr[i0] + (arr[i1] - arr[i0]) * frac;
    }

    private float[] OrderedStream(float[] ring)
    {
        var arr = new float[StreamLen];
        for (int i = 0; i < StreamLen; i++)
            arr[i] = ring[(_streamHead + i) % StreamLen];
        return arr;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        Theme.FillRounded(g, outer, 10, Theme.Field);
        Theme.StrokeRounded(g, outer, 10, Theme.Border);

        var plot = PlotRect();

        // shadcn/ui horizontal-only hairline dashed gridlines
        using (var grid = new Pen(Color.FromArgb(0x1E, 0x1E, 0x26), 1f) { DashStyle = DashStyle.Dash })
        {
            for (int i = 0; i <= 4; i++)
            {
                float gy = plot.Top + plot.Height * i / 4f;
                g.DrawLine(grid, plot.Left, gy, plot.Right, gy);
            }
        }

        float[] primary, secondary;
        string s1Name, s2Name;
        if (_liveMode)
        {
            primary = OrderedStream(_streamMag);
            secondary = OrderedStream(_streamX);
            s1Name = "Вектор";
            s2Name = "Ось X";
        }
        else
        {
            primary = _x;
            secondary = _y;
            s1Name = "Ось X";
            s2Name = "Ось Y";

            // Subtle 1:1 linear diagonal baseline
            using var diag = new Pen(Color.FromArgb(65, Theme.Faint), 1f) { DashStyle = DashStyle.Dot };
            g.DrawLine(diag, plot.Left, plot.Bottom, plot.Right, plot.Top);
        }

        DrawAreaSeries(g, plot, secondary, Theme.Cyan, 42, 1.7f);
        DrawAreaSeries(g, plot, primary, Theme.AccentHi, 76, 2.1f);

        // Custom curve knots
        if (!_liveMode && _custom)
        {
            using var knotFill = new SolidBrush(Theme.Field);
            using var knotRing = new Pen(Theme.AccentHi, 1.5f);
            for (int k = 0; k < KnotPercents.Length; k++)
            {
                float kx = plot.Left + plot.Width * (KnotPercents[k] / 100f);
                float ky = plot.Bottom - _knotY[k] * plot.Height;
                g.FillEllipse(knotFill, kx - 3.2f, ky - 3.2f, 6.4f, 6.4f);
                g.DrawEllipse(knotRing, kx - 3.2f, ky - 3.2f, 6.4f, 6.4f);
            }
        }

        // Top legend (left)
        using (var bx = new SolidBrush(Theme.AccentHi)) g.FillEllipse(bx, plot.Left, 11, 6, 6);
        TextRenderer.DrawText(g, s1Name, Theme.Micro, new Point(plot.Left + 9, 7), Theme.Muted, TextFormatFlags.NoPrefix);
        int l2x = plot.Left + (_liveMode ? 62 : 52);
        using (var by = new SolidBrush(Theme.Cyan)) g.FillEllipse(by, l2x, 11, 6, 6);
        TextRenderer.DrawText(g, s2Name, Theme.Micro, new Point(l2x + 9, 7), Theme.Muted, TextFormatFlags.NoPrefix);

        // Top-right mode toggle pills OR mode badge
        if (ShowModeToggle)
        {
            _pillLive = new Rectangle(plot.Right - 56, 6, 56, 19);
            _pillCurve = new Rectangle(_pillLive.Left - 60, 6, 58, 19);
            DrawMiniTab(g, _pillCurve, "Кривая", !_liveMode);
            DrawMiniTab(g, _pillLive, "Поток", _liveMode);
        }
        else
        {
            string badgeText = _imported ? "reWASD" : _custom ? "Своя кривая" : "Степенная";
            TextRenderer.DrawText(g, badgeText, Theme.Micro,
                new Rectangle(l2x + 48, 7, Math.Max(1, plot.Right - l2x - 48), 16), Theme.Faint,
                TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }

        // Y-axis ticks (left)
        TextRenderer.DrawText(g, "100", Theme.MonoSmall, new Point(4, plot.Top - 6), Theme.Faint, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, "50", Theme.MonoSmall, new Point(10, plot.Top + plot.Height / 2 - 6), Theme.Faint, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, "0", Theme.MonoSmall, new Point(16, plot.Bottom - 12), Theme.Faint, TextFormatFlags.NoPrefix);

        // X-axis ticks (bottom)
        if (_liveMode)
        {
            TextRenderer.DrawText(g, "−6 с", Theme.MonoSmall, new Point(plot.Left, plot.Bottom + 4), Theme.Faint, TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "−3 с", Theme.MonoSmall, new Rectangle(plot.Left, plot.Bottom + 4, plot.Width, 16), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "сейчас", Theme.MonoSmall, new Rectangle(plot.Left, plot.Bottom + 4, plot.Width, 16), Theme.Faint,
                TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }
        else
        {
            TextRenderer.DrawText(g, "0%", Theme.MonoSmall, new Point(plot.Left, plot.Bottom + 4), Theme.Faint, TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "50%", Theme.MonoSmall, new Rectangle(plot.Left, plot.Bottom + 4, plot.Width, 16), Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "100%", Theme.MonoSmall, new Rectangle(plot.Left, plot.Bottom + 4, plot.Width, 16), Theme.Faint,
                TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        }

        // Interactive shadcn floating tooltip card on hover
        if (_hoverT >= 0f)
        {
            float v1 = Sample(primary, _hoverT);
            float v2 = Sample(secondary, _hoverT);
            float hx = plot.Left + _hoverT * plot.Width;
            float hy1 = plot.Bottom - v1 * plot.Height;
            float hy2 = plot.Bottom - v2 * plot.Height;

            using (var cursor = new Pen(Color.FromArgb(110, Theme.Muted), 1f))
                g.DrawLine(cursor, hx, plot.Top, hx, plot.Bottom);

            using (var b2 = new SolidBrush(Theme.Cyan)) g.FillEllipse(b2, hx - 3.5f, hy2 - 3.5f, 7f, 7f);
            using (var b1 = new SolidBrush(Theme.AccentHi)) g.FillEllipse(b1, hx - 4f, hy1 - 4f, 8f, 8f);
            using (var core = new SolidBrush(Color.White)) g.FillEllipse(core, hx - 1.8f, hy1 - 1.8f, 3.6f, 3.6f);

            const int tipW = 128;
            const int tipH = 54;
            int tipX = hx + 12 + tipW <= plot.Right ? (int)hx + 12 : Math.Max(plot.Left + 4, (int)hx - tipW - 12);
            int tipY = Math.Clamp((int)Math.Min(hy1, hy2) - 10, plot.Top + 4, Math.Max(plot.Top + 4, plot.Bottom - tipH - 4));
            var tipRect = new Rectangle(tipX, tipY, tipW, tipH);

            Theme.FillRounded(g, tipRect, 8, Color.FromArgb(242, Theme.Surface));
            Theme.StrokeRounded(g, tipRect, 8, Theme.BorderHi);

            string header = _liveMode ? $"Кадр {Math.Round((1f - _hoverT) * -6f, 1):0.0} с" : $"Вход {Math.Round(_hoverT * 100)}%";
            TextRenderer.DrawText(g, header, Theme.Micro, new Rectangle(tipRect.Left + 8, tipRect.Top + 5, tipW - 16, 14),
                Theme.Muted, TextFormatFlags.Left | TextFormatFlags.NoPrefix);

            DrawTipRow(g, tipRect.Left + 8, tipRect.Top + 21, tipW - 16, Theme.AccentHi, s1Name, $"{Math.Round(v1 * 100)}%");
            DrawTipRow(g, tipRect.Left + 8, tipRect.Top + 36, tipW - 16, Theme.Cyan, s2Name, $"{Math.Round(v2 * 100)}%");
        }
    }

    private static void DrawMiniTab(Graphics g, Rectangle r, string text, bool active)
    {
        if (active)
        {
            Theme.FillRounded(g, r, 5, Theme.Surface);
            Theme.StrokeRounded(g, r, 5, Theme.BorderHi);
        }
        TextRenderer.DrawText(g, text, Theme.Micro, r, active ? Theme.Text : Theme.Faint,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    private static void DrawTipRow(Graphics g, int x, int y, int w, Color dot, string label, string val)
    {
        using (var b = new SolidBrush(dot)) g.FillEllipse(b, x, y + 4, 5, 5);
        TextRenderer.DrawText(g, label, Theme.Small, new Rectangle(x + 9, y, w - 46, 15), Theme.Muted, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, val, Theme.MonoSmall, new Rectangle(x + w - 42, y, 42, 15), Theme.Text, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
    }

    private static void DrawAreaSeries(Graphics g, Rectangle plot, float[] values, Color color, int topAlpha, float strokeW)
    {
        if (values.Length < 2 || plot.Width <= 2 || plot.Height <= 2) return;
        var pts = new PointF[values.Length];
        float denom = values.Length - 1;
        for (int i = 0; i < values.Length; i++)
            pts[i] = new PointF(plot.Left + plot.Width * (i / denom), plot.Bottom - Math.Clamp(values[i], 0f, 1f) * plot.Height);

        using (var area = new GraphicsPath())
        {
            area.StartFigure();
            area.AddLine(plot.Left, plot.Bottom, pts[0].X, pts[0].Y);
            area.AddCurve(pts, 0.35f);
            area.AddLine(pts[^1].X, pts[^1].Y, plot.Right, plot.Bottom);
            area.CloseFigure();
            using var wash = new LinearGradientBrush(plot, Color.FromArgb(topAlpha, color), Color.FromArgb(0, color), 90f);
            g.FillPath(wash, area);
        }

        using var pen = new Pen(color, strokeW) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawCurve(pen, pts, 0.35f);
    }
}
