using System.Drawing.Drawing2D;

namespace PadSuite;

/// <summary>Shared embedded 3D carbon-crimson controller render loaded once and reused by both tabs.</summary>
internal static class ControllerArt
{
    private static Bitmap? _image;

    public static Bitmap Image
    {
        get
        {
            if (_image is not null) return _image;
            using var stream = typeof(ControllerArt).Assembly.GetManifestResourceStream("PadSuite.Assets.controller-crimson-3d.png")
                ?? throw new InvalidOperationException("Controller image resource is missing");
            using var loaded = System.Drawing.Image.FromStream(stream);
            _image = new Bitmap(loaded);
            return _image;
        }
    }
}

internal sealed class ControllerSurface : Control
{
    private readonly record struct ChipInfo(string Primary, int ExtraCount, string Tooltip);

    private KbConfig _config = new();
    private Bitmap? _backdrop;
    private readonly ToolTip _tip = new();
    private readonly List<(Target Target, RectangleF Box)> _labels = new();
    private readonly Dictionary<Target, ChipInfo> _chipCache = new();
    private Target _hover;
    private Target _capturing;
    private float _x, _y;

    // Measured normalized button centers on Assets/controller-crimson-3d.png (1536x1024)
    private static readonly (Target Target, float X, float Y)[] Anchors =
    {
        (Target.LS, .302f, .352f), (Target.RS, .600f, .522f),
        (Target.Y, .698f, .278f), (Target.X, .645f, .352f), (Target.B, .752f, .352f), (Target.A, .698f, .428f),
        (Target.Back, .442f, .352f), (Target.Start, .557f, .352f),
        (Target.LT, .340f, .148f), (Target.RT, .660f, .148f), (Target.LB, .265f, .192f), (Target.RB, .735f, .192f),
        (Target.Up, .400f, .472f), (Target.Down, .400f, .594f), (Target.Left, .360f, .533f), (Target.Right, .440f, .533f),
    };

    private static readonly Dictionary<Target, (float X, float Y)> AnchorMap =
        Anchors.ToDictionary(a => a.Target, a => (a.X, a.Y));

    internal static (float X, float Y) GetAnchor(Target target) => AnchorMap[target];

    private static readonly Target[] WideLabels =
    {
        Target.LT, Target.LB, Target.LS, Target.Up, Target.Left, Target.Right, Target.Down,
        Target.Back, Target.Start,
        Target.RT, Target.RB, Target.Y, Target.X, Target.B, Target.A, Target.RS
    };

    private static readonly Target[] CompactLabels =
    {
        Target.LT, Target.LB, Target.Back, Target.LS,
        Target.RT, Target.RB, Target.Y, Target.Start,
        Target.X, Target.B, Target.A, Target.RS
    };

    public event Action<Target>? TargetPicked;
    internal RectangleF RenderedControllerBounds => ImageRect();

    public ControllerSurface()
    {
        Theme.Smooth(this);
        Name = "ControllerOverview";
        Dock = DockStyle.Fill;
        Cursor = Cursors.Hand;
        AccessibleName = "Интерактивная раскладка Xbox 360";
        RebuildChipCache();
    }

    public void SetConfig(KbConfig config)
    {
        _config = config;
        RebuildChipCache();
        Invalidate();
    }

    public void SetCapturing(Target target)
    {
        if (_capturing == target) return;
        _capturing = target;
        Invalidate();
    }

    public void SetPosition(float x, float y)
    {
        if (MathF.Abs(_x - x) < 0.002f && MathF.Abs(_y - y) < 0.002f) return;
        _x = x;
        _y = y;
        Invalidate();
    }

    private void RebuildChipCache()
    {
        _chipCache.Clear();
        foreach (var (target, _, _) in Anchors)
        {
            var raw = _config.Binds.Where(b => b.Target == target).Select(b => b.Source).Distinct().ToArray();
            if (raw.Length == 0)
            {
                _chipCache[target] = new ChipInfo("—", 0, $"{TargetTag(target)}: не назначено");
            }
            else
            {
                string primary = ShortSource(raw[0]);
                string tip = $"{TargetTag(target)}: {string.Join(" / ", raw.Select(KeyNames.Describe))}";
                _chipCache[target] = new ChipInfo(primary, raw.Length - 1, tip);
            }
        }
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
        bool compact = Width < 600;
        float sideReserve = compact ? 28f : 284f;
        float topReserve = compact ? 38f : 68f;
        float bottomReserve = compact ? 148f : 32f;
        float maxWidth = Math.Max(1f, Width - sideReserve);
        float maxHeight = Math.Max(1f, Height - topReserve - bottomReserve);
        float width = Math.Min(maxWidth, maxHeight * 1.5f);
        float height = width / 1.5f;
        return new RectangleF((Width - width) / 2f, topReserve + (maxHeight - height) / 2f, width, height);
    }

    private PointF Project(float x, float y)
    {
        var r = ImageRect();
        return new PointF(r.X + x * r.Width, r.Y + y * r.Height);
    }

    private void PaintBackdrop(Graphics g)
    {
        if (_backdrop is null && Width > 0 && Height > 0)
        {
            _backdrop = new Bitmap(Width, Height);
            using var bg = Graphics.FromImage(_backdrop);
            bg.Clear(Theme.Card);
            bg.SmoothingMode = SmoothingMode.AntiAlias;

            // Subtle architectural dot-matrix grid (21st.dev / Linear aesthetic)
            using (var dotBrush = new SolidBrush(Color.FromArgb(0x20, 0x20, 0x28)))
            {
                for (int x = 18; x < Width - 12; x += 22)
                    for (int y = 36; y < Height - 20; y += 22)
                        bg.FillRectangle(dotBrush, x, y, 1.5f, 1.5f);
            }

            // Soft grounded dark radial halo behind controller so it floats cleanly
            var imgRect = ImageRect();
            float cx = imgRect.Left + imgRect.Width / 2f;
            float cy = imgRect.Top + imgRect.Height * 0.50f;
            float gw = Math.Max(100, imgRect.Width * 1.32f);
            float gh = Math.Max(100, imgRect.Height * 1.25f);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - gw / 2f, cy - gh / 2f, gw, gh);
                using var glow = new PathGradientBrush(path)
                {
                    CenterColor = Color.FromArgb(30, Theme.Accent),
                    SurroundColors = new[] { Color.FromArgb(0, Theme.Card) }
                };
                bg.FillPath(glow, path);
            }

            bg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            bg.DrawImage(ControllerArt.Image, imgRect);
        }

        if (_backdrop is not null)
            g.DrawImageUnscaled(_backdrop, 0, 0);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        PaintBackdrop(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Clean minimal header strip
        TextRenderer.DrawText(g, "Интерактивная раскладка", Theme.H2, new Point(16, 11), Theme.Text, TextFormatFlags.NoPrefix);
        var modePill = new Rectangle(Width - 88, 10, 74, 20);
        Theme.FillRounded(g, modePill, 6, Theme.Surface);
        Theme.StrokeRounded(g, modePill, 6, Theme.Border);
        TextRenderer.DrawText(g, "XBOX 360", Theme.Micro, modePill, Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        bool compact = Width < 600;
        var r = ImageRect();
        LayoutLabels(compact, r);

        Target focusTarget = _capturing != Target.None ? _capturing : _hover;
        bool spotlight = focusTarget != Target.None;

        // Hover spotlight: inactive leaders fade down so the hovered connection reads instantly
        foreach (var label in _labels)
            if (!compact && label.Target != focusTarget)
                DrawLeader(g, label.Target, label.Box, false, spotlight, false, r);
        foreach (var label in _labels)
            if (label.Target == focusTarget)
                DrawLeader(g, label.Target, label.Box, true, false, compact, r);

        foreach (var label in _labels)
        {
            var target = label.Target;
            var bounds = Rectangle.Round(label.Box);
            var info = _chipCache.TryGetValue(target, out var cached) ? cached : new ChipInfo("—", 0, "");
            bool isCapturing = target == _capturing;
            bool hot = target == _hover || isCapturing;
            bool bound = info.Primary != "—";

            Color fill = isCapturing
                ? Theme.AccentSoft
                : hot
                    ? Theme.Hover
                    : Color.FromArgb(236, Theme.Field);
            Color border = isCapturing
                ? Theme.Cyan
                : hot
                    ? Theme.AccentHi
                    : bound ? Theme.BorderHi : Theme.Border;

            Theme.FillRounded(g, bounds, 7, fill);
            Theme.StrokeRounded(g, bounds, 7, border, isCapturing ? 1.5f : 1f);

            string tag = TargetTag(target);
            TextRenderer.DrawText(g, tag, Theme.Micro, new Rectangle(bounds.Left + 6, bounds.Top, 30, bounds.Height),
                isCapturing ? Theme.Cyan : hot ? Theme.Text : bound ? Theme.AccentHi : Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            using (var divider = new Pen(hot ? Theme.BorderHi : Theme.Border))
                g.DrawLine(divider, bounds.Left + 38, bounds.Top + 6, bounds.Left + 38, bounds.Bottom - 6);

            string display = isCapturing ? "Нажмите…" : info.Primary;
            int badgeWidth = !isCapturing && info.ExtraCount > 0 ? 24 : 0;
            TextRenderer.DrawText(g, display, Theme.Small,
                new Rectangle(bounds.Left + 44, bounds.Top, Math.Max(1, bounds.Width - 50 - badgeWidth), bounds.Height),
                isCapturing ? Color.White : hot ? Color.White : bound ? Theme.Text : Theme.Faint,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            if (!isCapturing && info.ExtraCount > 0)
            {
                var badge = new Rectangle(bounds.Right - 24, bounds.Top + 5, 19, bounds.Height - 10);
                Theme.FillRounded(g, badge, 4, Theme.Surface);
                TextRenderer.DrawText(g, $"+{info.ExtraCount}", Theme.Micro, badge, Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }

        if (focusTarget != Target.None && AnchorMap.TryGetValue(focusTarget, out var anchor))
        {
            var p = Project(anchor.X, anchor.Y);
            float radius = Math.Max(9f, r.Width * .028f);
            Color ringColor = _capturing != Target.None ? Theme.Cyan : Theme.AccentHi;
            using var glow = new Pen(Color.FromArgb(65, ringColor), 7f);
            using var ring = new Pen(ringColor, 1.8f);
            g.DrawEllipse(glow, p.X - radius, p.Y - radius, radius * 2f, radius * 2f);
            g.DrawEllipse(ring, p.X - radius, p.Y - radius, radius * 2f, radius * 2f);
        }

        if (MathF.Abs(_x) > 0.005f || MathF.Abs(_y) > 0.005f)
        {
            var p = Project(.600f, .522f);
            float dx = _x * r.Width * .022f;
            float dy = -_y * r.Width * .022f;
            using var beam = new Pen(Color.FromArgb(200, Theme.Cyan), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var point = new SolidBrush(Theme.Cyan);
            g.DrawLine(beam, p.X, p.Y, p.X + dx, p.Y + dy);
            g.FillEllipse(point, p.X + dx - 3, p.Y + dy - 3, 6, 6);
        }

        string footer = _capturing != Target.None
            ? $"Назначение {TargetTag(_capturing)} · Нажмите клавишу или кнопку мыши · Esc — отмена"
            : "Наведите для подсветки связи · Клик по кнопке или чипу для назначения";
        TextRenderer.DrawText(g, footer, Theme.Small,
            new Rectangle(12, Height - 24, Width - 24, 18),
            _capturing != Target.None ? Theme.Cyan : Theme.Faint,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void LayoutLabels(bool compact, RectangleF image)
    {
        _labels.Clear();
        if (compact)
        {
            float width = (Width - 28) / 4f;
            for (int i = 0; i < CompactLabels.Length; i++)
                _labels.Add((CompactLabels[i], new RectangleF(14 + (i % 4) * width, Height - 134 + (i / 4) * 34, width - 6, 28)));
            return;
        }

        const float chipW = 122f;
        float topBound = 42f;
        float bottomBound = Math.Max(topBound + 180f, Height - 30f);
        float availH = bottomBound - topBound;
        float chipH = availH < 245f ? 25f : 28f;
        float step = Math.Min(35f, (availH - chipH) / 6f);
        float colTotalH = step * 6f + chipH;
        float colStartY = topBound + Math.Max(0f, (availH - colTotalH) / 2f);

        foreach (bool left in new[] { true, false })
        {
            var group = WideLabels.Where(target =>
                target is not Target.Back and not Target.Start &&
                (AnchorMap[target].X < .5f) == left).ToArray();
            float x = left ? 14f : Width - chipW - 14f;
            for (int i = 0; i < group.Length; i++)
                _labels.Add((group[i], new RectangleF(x, colStartY + i * step, chipW, chipH)));
        }

        float menuY = Math.Max(36f, image.Top - chipH - 10f);
        _labels.Add((Target.Back, new RectangleF(Width / 2f - chipW - 5f, menuY, chipW, chipH)));
        _labels.Add((Target.Start, new RectangleF(Width / 2f + 5f, menuY, chipW, chipH)));
    }

    private void DrawLeader(Graphics g, Target target, RectangleF box, bool active, bool dimmed, bool compact, RectangleF image)
    {
        if (!AnchorMap.TryGetValue(target, out var anchor)) return;
        var point = new PointF(image.X + anchor.X * image.Width, image.Y + anchor.Y * image.Height);
        float radius = image.Width * (target is Target.LS or Target.RS ? .068f : target is Target.Back or Target.Start ? .022f : .028f) + 3f;
        PointF start, end, c1, c2;

        if (compact)
        {
            start = new PointF(box.Left + box.Width / 2f, box.Top - 2f);
            end = new PointF(point.X, point.Y + radius);
            c1 = new PointF(start.X, start.Y - 26f);
            c2 = new PointF(end.X, end.Y + 32f);
        }
        else if (target is Target.Back or Target.Start)
        {
            start = new PointF(box.Left + box.Width / 2f, box.Bottom + 2f);
            end = new PointF(point.X, point.Y - radius);
            c1 = new PointF(start.X, start.Y + 18f);
            c2 = new PointF(end.X, end.Y - 18f);
        }
        else
        {
            float direction = anchor.X < .5f ? 1f : -1f;
            start = new PointF(direction > 0 ? box.Right + 2f : box.Left - 2f, box.Top + box.Height / 2f);
            end = new PointF(point.X - direction * radius, point.Y);
            float bend = Math.Clamp(Math.Abs(end.X - start.X) * .42f, 18f, 68f);
            c1 = new PointF(start.X + direction * bend, start.Y);
            c2 = new PointF(end.X - direction * bend, end.Y);
        }

        Color accent = _capturing == target ? Theme.Cyan : active ? Theme.AccentHi : Theme.Muted;
        int alpha = active ? 235 : dimmed ? 24 : 70;
        using var path = new GraphicsPath();
        path.AddBezier(start, c1, c2, end);
        if (active)
        {
            using var glow = new Pen(Color.FromArgb(48, accent), 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawPath(glow, path);
        }
        using var line = new Pen(Color.FromArgb(alpha, accent), active ? 1.7f : 1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawPath(line, path);

        using var dot = new SolidBrush(Color.FromArgb(active ? 240 : dimmed ? 30 : 100, accent));
        g.FillEllipse(dot, end.X - 2f, end.Y - 2f, 4f, 4f);
    }

    private static string TargetTag(Target target) => target switch
    {
        Target.Up => "D ▲",
        Target.Down => "D ▼",
        Target.Left => "D ◄",
        Target.Right => "D ►",
        _ => target.ToString()
    };

    private static string ShortSource(int source) => source switch
    {
        Src.MouseL => "ЛКМ",
        Src.MouseR => "ПКМ",
        Src.MouseM => "СКМ",
        Src.MouseX1 => "X1",
        Src.MouseX2 => "X2",
        _ => KeyNames.Describe(source)
    };

    private Target Hit(Point point)
    {
        foreach (var item in _labels)
            if (item.Box.Contains(point)) return item.Target;
        var r = ImageRect();
        float radius = Math.Max(14f, r.Width * .030f);
        Target best = Target.None;
        float bestDistSq = float.MaxValue;
        foreach (var a in Anchors)
        {
            var p = new PointF(r.X + a.X * r.Width, r.Y + a.Y * r.Height);
            float dx = p.X - point.X, dy = p.Y - point.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestDistSq) { bestDistSq = d2; best = a.Target; }
        }
        return bestDistSq <= radius * radius ? best : Target.None;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var target = Hit(e.Location);
        if (target == _hover) return;
        _hover = target;
        _tip.SetToolTip(this, target != Target.None && _chipCache.TryGetValue(target, out var info) ? info.Tooltip : "");
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover == Target.None) return;
        _hover = Target.None;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Hit(e.Location) is var target && target != Target.None)
            TargetPicked?.Invoke(target);
    }
}

/// <summary>Compact precision rotary encoder with radial ticks, eased arc, and exact text entry.</summary>
internal sealed class DialField : Control
{
    private readonly TextBox _number = new();
    private readonly decimal _minimum, _maximum, _step;
    private readonly int _decimals;
    private decimal _value;
    private int _dragY;
    private decimal _dragStart;
    private bool _hover;
    private bool _focused;

    public event EventHandler? ValueChanged;
    public string Caption { get; }

    public decimal Value
    {
        get => _value;
        set
        {
            decimal next = Math.Round(Math.Clamp(value, _minimum, _maximum), _decimals);
            if (_value == next) return;
            _value = next;
            ShowValue();
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public DialField(string caption, decimal min, decimal max, decimal step, int decimals = 0)
    {
        Caption = caption;
        Height = 98;
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Cursor = Cursors.SizeNS;
        _minimum = min;
        _maximum = max;
        _step = step;
        _decimals = decimals;
        _value = min;

        _number.BorderStyle = BorderStyle.None;
        _number.BackColor = Theme.Field;
        _number.ForeColor = Theme.Text;
        _number.TextAlign = HorizontalAlignment.Center;
        _number.Font = Theme.H2;
        _number.AccessibleName = caption;
        _number.Cursor = Cursors.IBeam;
        _number.Enter += (_, _) => { _focused = true; _number.SelectAll(); Invalidate(); };
        _number.Leave += (_, _) => { _focused = false; CommitValue(); Invalidate(); };
        _number.MouseWheel += (_, e) => { Value += Math.Sign(e.Delta) * _step; if (e is HandledMouseEventArgs wheel) wheel.Handled = true; };
        _number.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { CommitValue(); Parent?.Focus(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { ShowValue(); Parent?.Focus(); e.SuppressKeyPress = true; }
            else if (e.KeyCode is Keys.Up or Keys.Down) { CommitValue(); Value += e.KeyCode == Keys.Up ? _step : -_step; e.SuppressKeyPress = true; }
        };
        Controls.Add(_number);
        ShowValue();
    }

    private void ShowValue() => _number.Text = _value.ToString("F" + _decimals, System.Globalization.CultureInfo.CurrentCulture);

    private void CommitValue()
    {
        if (decimal.TryParse(_number.Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out var value))
            Value = value;
        ShowValue();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        _number.Enabled = Enabled;
        _number.ForeColor = Enabled ? Theme.Text : Theme.Faint;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        int height = _number.PreferredHeight;
        _number.SetBounds(Math.Max(0, Width / 2 - 22), 57 - height / 2, 44, height);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (!Enabled) return; Value += Math.Sign(e.Delta) * _step; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left) return;
        _dragY = e.Y;
        _dragStart = Value;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Capture && e.Button == MouseButtons.Left) Value = _dragStart + (_dragY - e.Y) * _step;
    }

    protected override void OnMouseUp(MouseEventArgs e) { Capture = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        TextRenderer.DrawText(g, Caption, Theme.Micro, new Rectangle(0, 1, Width, 16),
            Enabled ? (_hover || Capture ? Theme.Text : Theme.Muted) : Theme.Faint,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);

        float cx = Width / 2f;
        float cy = 57f;
        const float outerR = 31f;
        const float faceR = 25f;

        using (var well = new SolidBrush(Theme.Field))
            g.FillEllipse(well, cx - faceR, cy - faceR, faceR * 2f, faceR * 2f);
        using (var wellRim = new Pen(_focused || Capture ? Theme.Text : _hover && Enabled ? Theme.BorderHi : Theme.Border, 1f))
            g.DrawEllipse(wellRim, cx - faceR, cy - faceR, faceR * 2f, faceR * 2f);

        float fraction = _maximum == _minimum ? 0f : (float)((Value - _minimum) / (_maximum - _minimum));
        using (var tickDim = new Pen(Color.FromArgb(60, Theme.Faint), 1f))
        using (var tickLit = new Pen(Color.FromArgb(145, Theme.AccentHi), 1f))
        {
            for (int i = 0; i <= 12; i++)
            {
                float t = i / 12f;
                float rad = (135f + t * 270f) * MathF.PI / 180f;
                float x1 = cx + MathF.Cos(rad) * (outerR + 3f);
                float y1 = cy + MathF.Sin(rad) * (outerR + 3f);
                float x2 = cx + MathF.Cos(rad) * (outerR + 5.5f);
                float y2 = cy + MathF.Sin(rad) * (outerR + 5.5f);
                g.DrawLine(Enabled && t <= fraction + 0.01f ? tickLit : tickDim, x1, y1, x2, y2);
            }
        }

        var arcRect = new RectangleF(cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
        using var track = new Pen(Theme.Border, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(track, arcRect, 135f, 270f);

        float sweep = Math.Max(1f, fraction * 270f);
        Color activeColor = !Enabled ? Theme.Faint : (Capture || _focused ? Theme.Text : Theme.AccentHi);
        using (var arc = new Pen(activeColor, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(arc, arcRect, 135f, sweep);

        if (Enabled)
        {
            float tipRad = (135f + sweep) * MathF.PI / 180f;
            float tx = cx + MathF.Cos(tipRad) * outerR;
            float ty = cy + MathF.Sin(tipRad) * outerR;
            using var tip = new SolidBrush(Color.White);
            g.FillEllipse(tip, tx - 2f, ty - 2f, 4f, 4f);
        }
    }
}
