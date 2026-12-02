using System.Drawing.Drawing2D;

namespace PadSuite;

/// <summary>
/// Interactive gamepad diagram for Gamepad -> Keys: shared controller render over dot-grid,
/// symmetrical non-overlapping keycap chips (all 4 D-pad directions included), hover spotlight,
/// live XInput press highlight, and direct click-to-assign.
/// </summary>
public sealed class PadDiagram : Control
{
    private PadProfile _p = new();
    private Bitmap? _backdrop;
    private readonly List<(Gp Input, RectangleF Box)> _chips = new();
    private readonly ToolTip _tip = new();
    private Gp? _hover;
    private Gp? _capturing;
    private XInput.XINPUT_GAMEPAD _live;
    private bool _connected;

    // Measured normalized button centers on Assets/controller-crimson-3d.png (1536x1024)
    private static readonly (Gp Input, float X, float Y)[] Anchors =
    {
        (Gp.LT, .340f, .148f), (Gp.LB, .265f, .192f),
        (Gp.LS, .302f, .352f), (Gp.LUp, .302f, .295f), (Gp.LDown, .302f, .408f), (Gp.LLeft, .262f, .352f), (Gp.LRight, .342f, .352f),
        (Gp.DpadUp, .400f, .472f), (Gp.DpadDown, .400f, .594f), (Gp.DpadLeft, .360f, .533f), (Gp.DpadRight, .440f, .533f),
        (Gp.Back, .442f, .352f), (Gp.Start, .557f, .352f),
        (Gp.RT, .660f, .148f), (Gp.RB, .735f, .192f),
        (Gp.Y, .698f, .278f), (Gp.X, .645f, .352f), (Gp.B, .752f, .352f), (Gp.A, .698f, .428f),
        (Gp.RS, .600f, .522f),
    };

    private static readonly Dictionary<Gp, (float X, float Y)> AnchorMap =
        Anchors.ToDictionary(a => a.Input, a => (a.X, a.Y));

    // Exact 1:1 target-to-chip mapping (no ambiguous L-St label) + all 4 D-pad directions
    private static readonly Gp[] LeftOrder = { Gp.LT, Gp.LB, Gp.LS, Gp.DpadUp, Gp.DpadLeft, Gp.DpadRight, Gp.DpadDown };
    private static readonly Gp[] RightOrder = { Gp.RT, Gp.RB, Gp.Y, Gp.X, Gp.B, Gp.A, Gp.RS };

    public event Action<Gp>? TargetPicked;

    public PadDiagram()
    {
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
    }

    public PadProfile Profile
    {
        get => _p;
        set { _p = value; Invalidate(); }
    }

    public void SetCapturing(Gp? target)
    {
        if (_capturing == target) return;
        _capturing = target;
        Invalidate();
    }

    public void SetLiveState(bool connected, XInput.XINPUT_GAMEPAD g)
    {
        if (_connected == connected &&
            _live.wButtons == g.wButtons &&
            _live.bLeftTrigger == g.bLeftTrigger &&
            _live.bRightTrigger == g.bRightTrigger)
            return;
        _connected = connected;
        _live = g;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        _backdrop?.Dispose();
        _backdrop = null;
        base.OnResize(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _backdrop?.Dispose();
            _tip.Dispose();
        }
        base.Dispose(disposing);
    }

    private RectangleF ImageRect()
    {
        float sideSpace = Width >= 520 ? 256f : 16f;
        float maxW = Math.Max(1f, Width - sideSpace);
        float maxH = Math.Max(1f, Height - 66f);
        float w = Math.Min(maxW, maxH * 1.5f);
        float h = w / 1.5f;
        return new RectangleF((Width - w) / 2f, 36f + (maxH - h) / 2f, w, h);
    }

    private void PaintBackdrop(Graphics g)
    {
        if (_backdrop is null && Width > 0 && Height > 0)
        {
            _backdrop = new Bitmap(Width, Height);
            using var bg = Graphics.FromImage(_backdrop);
            bg.Clear(Theme.Card);
            bg.SmoothingMode = SmoothingMode.AntiAlias;

            using (var dotBrush = new SolidBrush(Color.FromArgb(0x20, 0x20, 0x28)))
            {
                for (int x = 14; x < Width - 10; x += 22)
                    for (int y = 14; y < Height - 20; y += 22)
                        bg.FillRectangle(dotBrush, x, y, 1.5f, 1.5f);
            }

            var img = ImageRect();
            float cx = img.Left + img.Width / 2f;
            float cy = img.Top + img.Height * 0.50f;
            float gw = Math.Max(80, img.Width * 1.32f);
            float gh = Math.Max(80, img.Height * 1.25f);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - gw / 2f, cy - gh / 2f, gw, gh);
                using var glow = new PathGradientBrush(path)
                {
                    CenterColor = Color.FromArgb(28, Theme.Accent),
                    SurroundColors = new[] { Color.FromArgb(0, Theme.Card) }
                };
                bg.FillPath(glow, path);
            }

            bg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            bg.DrawImage(ControllerArt.Image, img);
        }
        if (_backdrop is not null) g.DrawImageUnscaled(_backdrop, 0, 0);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        PaintBackdrop(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var img = ImageRect();
        LayoutChips(img);

        Gp? focus = _capturing ?? _hover;
        bool spotlight = focus is not null;
        bool wide = Width >= 520;

        if (wide)
        {
            foreach (var item in _chips)
                if (item.Input != focus)
                    DrawLeader(g, item.Input, item.Box, false, spotlight, img);
        }
        foreach (var item in _chips)
            if (item.Input == focus)
                DrawLeader(g, item.Input, item.Box, true, false, img);

        foreach (var item in _chips)
        {
            var gp = item.Input;
            var box = Rectangle.Round(item.Box);
            bool isCap = _capturing == gp;
            bool isHot = _hover == gp || isCap;
            bool pressed = _connected && IsPressed(gp);
            string value = isCap ? "Нажмите…" : (Short(_p.For(gp)) ?? "—");
            bool bound = value != "—";

            Color bg = isCap
                ? Theme.AccentSoft
                : pressed
                    ? Color.FromArgb(0x11, 0x2E, 0x24)
                    : isHot
                        ? Theme.Hover
                        : Color.FromArgb(236, Theme.Field);
            Color border = isCap
                ? Theme.Cyan
                : pressed
                    ? Theme.Success
                    : isHot
                        ? Theme.AccentHi
                        : bound ? Theme.BorderHi : Theme.Border;

            Theme.FillRounded(g, box, 6, bg);
            Theme.StrokeRounded(g, box, 6, border, isCap || pressed ? 1.5f : 1f);

            string tag = ShortGp(gp);
            TextRenderer.DrawText(g, tag, Theme.Micro, new Rectangle(box.Left + 5, box.Top, 30, box.Height),
                pressed ? Theme.Success : isCap ? Theme.Cyan : isHot ? Theme.Text : bound ? Theme.AccentHi : Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            using (var sep = new Pen(isHot ? Theme.BorderHi : Theme.Border))
                g.DrawLine(sep, box.Left + 37, box.Top + 5, box.Left + 37, box.Bottom - 5);
            TextRenderer.DrawText(g, value, Theme.Small, new Rectangle(box.Left + 43, box.Top, Math.Max(1, box.Width - 48), box.Height),
                isCap || pressed ? Color.White : bound ? Theme.Text : Theme.Faint,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        if (_connected)
        {
            foreach (var (gp, ax, ay) in Anchors)
            {
                if (!IsPressed(gp)) continue;
                var p = new PointF(img.X + ax * img.Width, img.Y + ay * img.Height);
                float r = Math.Max(8, img.Width * .026f);
                using var glow = new Pen(Color.FromArgb(95, Theme.Success), 6f);
                using var ring = new Pen(Theme.Success, 1.8f);
                g.DrawEllipse(glow, p.X - r, p.Y - r, r * 2f, r * 2f);
                g.DrawEllipse(ring, p.X - r, p.Y - r, r * 2f, r * 2f);
            }
        }

        if (focus is { } f && AnchorMap.TryGetValue(f, out var fa))
        {
            var p = new PointF(img.X + fa.X * img.Width, img.Y + fa.Y * img.Height);
            float r = Math.Max(9, img.Width * .028f);
            Color c = _capturing is not null ? Theme.Cyan : Theme.AccentHi;
            using var glow = new Pen(Color.FromArgb(65, c), 7f);
            using var ring = new Pen(c, 1.8f);
            g.DrawEllipse(glow, p.X - r, p.Y - r, r * 2f, r * 2f);
            g.DrawEllipse(ring, p.X - r, p.Y - r, r * 2f, r * 2f);
        }

        string hint = _capturing is { } cap
            ? $"Назначение {cap} · Нажмите клавишу или кнопку мыши · Esc — отмена"
            : "Клик по кнопке или чипу назначает клавишу · Направления стиков — в списке слева";
        TextRenderer.DrawText(g, hint, Theme.Small, new Rectangle(8, Height - 21, Width - 16, 17),
            _capturing is not null ? Theme.Cyan : Theme.Faint,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void LayoutChips(RectangleF img)
    {
        _chips.Clear();
        if (Width < 520) return;

        const float w = 114f;
        const float h = 25f;
        float top = 34f;
        float bottom = Math.Max(top + h * 7f, Height - 28f);

        void PlaceColumn(Gp[] items, float x)
        {
            if (items.Length == 0) return;
            float avail = Math.Max(h * items.Length, bottom - top);
            float step = Math.Min(33f, (avail - h) / Math.Max(1, items.Length - 1));
            float totalH = step * (items.Length - 1) + h;
            float startY = top + Math.Max(0f, (bottom - top - totalH) / 2f);
            for (int i = 0; i < items.Length; i++)
                _chips.Add((items[i], new RectangleF(x, startY + i * step, w, h)));
        }

        PlaceColumn(LeftOrder, 6f);
        PlaceColumn(RightOrder, Width - w - 6f);

        float menuY = Math.Max(4f, img.Top - 30f);
        _chips.Add((Gp.Back, new RectangleF(Width / 2f - w - 5f, menuY, w, h)));
        _chips.Add((Gp.Start, new RectangleF(Width / 2f + 5f, menuY, w, h)));
    }

    private void DrawLeader(Graphics g, Gp gp, RectangleF box, bool active, bool dimmed, RectangleF img)
    {
        if (!AnchorMap.TryGetValue(gp, out var a)) return;
        var pt = new PointF(img.X + a.X * img.Width, img.Y + a.Y * img.Height);
        PointF start, end, c1, c2;
        if (gp is Gp.Back or Gp.Start)
        {
            start = new PointF(box.Left + box.Width / 2f, box.Bottom + 1f);
            end = new PointF(pt.X, pt.Y - 8f);
            c1 = new PointF(start.X, start.Y + 15f);
            c2 = new PointF(end.X, end.Y - 15f);
        }
        else
        {
            float dir = a.X < .5f ? 1f : -1f;
            start = new PointF(dir > 0 ? box.Right + 1f : box.Left - 1f, box.Top + box.Height / 2f);
            end = new PointF(pt.X - dir * 10f, pt.Y);
            float bend = Math.Clamp(Math.Abs(end.X - start.X) * .4f, 16f, 54f);
            c1 = new PointF(start.X + dir * bend, start.Y);
            c2 = new PointF(end.X - dir * bend, end.Y);
        }

        Color c = _capturing == gp ? Theme.Cyan : active ? Theme.AccentHi : Theme.Muted;
        int alpha = active ? 235 : dimmed ? 24 : 70;
        using var path = new GraphicsPath();
        path.AddBezier(start, c1, c2, end);
        if (active)
        {
            using var glow = new Pen(Color.FromArgb(48, c), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawPath(glow, path);
        }
        using var line = new Pen(Color.FromArgb(alpha, c), active ? 1.6f : 1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawPath(line, path);
        using var dot = new SolidBrush(Color.FromArgb(active ? 240 : dimmed ? 30 : 100, c));
        g.FillEllipse(dot, end.X - 2f, end.Y - 2f, 4f, 4f);
    }

    private static string ShortGp(Gp gp) => gp switch
    {
        Gp.DpadUp => "D ▲",
        Gp.DpadDown => "D ▼",
        Gp.DpadLeft => "D ◄",
        Gp.DpadRight => "D ►",
        _ => gp.ToString()
    };

    private bool IsPressed(Gp gp) => gp switch
    {
        Gp.A => (_live.wButtons & XInput.A) != 0,
        Gp.B => (_live.wButtons & XInput.B) != 0,
        Gp.X => (_live.wButtons & XInput.X) != 0,
        Gp.Y => (_live.wButtons & XInput.Y) != 0,
        Gp.LB => (_live.wButtons & XInput.LEFT_SHOULDER) != 0,
        Gp.RB => (_live.wButtons & XInput.RIGHT_SHOULDER) != 0,
        Gp.LS => (_live.wButtons & XInput.LEFT_THUMB) != 0,
        Gp.RS => (_live.wButtons & XInput.RIGHT_THUMB) != 0,
        Gp.Start => (_live.wButtons & XInput.START) != 0,
        Gp.Back => (_live.wButtons & XInput.BACK) != 0,
        Gp.Guide => (_live.wButtons & XInput.GUIDE) != 0,
        Gp.DpadUp => (_live.wButtons & XInput.DPAD_UP) != 0,
        Gp.DpadDown => (_live.wButtons & XInput.DPAD_DOWN) != 0,
        Gp.DpadLeft => (_live.wButtons & XInput.DPAD_LEFT) != 0,
        Gp.DpadRight => (_live.wButtons & XInput.DPAD_RIGHT) != 0,
        Gp.LT => _live.bLeftTrigger > _p.TriggerThreshold,
        Gp.RT => _live.bRightTrigger > _p.TriggerThreshold,
        _ => false
    };

    private Gp? Hit(Point pt)
    {
        foreach (var item in _chips)
            if (item.Box.Contains(pt)) return item.Input;
        var img = ImageRect();
        float radius = Math.Max(12f, img.Width * .032f);
        Gp? best = null;
        float bestD2 = float.MaxValue;
        foreach (var (gp, ax, ay) in Anchors)
        {
            var p = new PointF(img.X + ax * img.Width, img.Y + ay * img.Height);
            float dx = p.X - pt.X, dy = p.Y - pt.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; best = gp; }
        }
        return bestD2 <= radius * radius ? best : null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = Hit(e.Location);
        if (hit == _hover) return;
        _hover = hit;
        _tip.SetToolTip(this, hit is { } g ? $"{g}: {_p.For(g)?.Describe() ?? "не назначено"}" : "");
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover is null) return;
        _hover = null;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Hit(e.Location) is { } gp)
            TargetPicked?.Invoke(gp);
    }

    private static string? Short(PadBind? b)
    {
        if (b is null || b.Action == Act.None) return null;
        if (b.Action == Act.MouseBtn)
            return b.Code switch { 0 => "ЛКМ", 1 => "ПКМ", 2 => "СКМ", 3 => "X1", 4 => "X2", _ => "?" };

        string v = KeyNames.DescribeVk(b.Code);
        return v switch
        {
            "LShift" or "RShift" => "Shift",
            "LCtrl" or "RCtrl" => "Ctrl",
            "LAlt" or "RAlt" => "Alt",
            "Backspace" => "Bksp",
            _ => v
        };
    }
}
