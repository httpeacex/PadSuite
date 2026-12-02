using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;

namespace PadSuite;

/// <summary>Native Windows 10/11 dark-mode chrome, rounded corners, and dark scrollbars.</summary>
internal static class NativeUi
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(nint hwnd, string? pszSubAppName, string? pszSubIdList);

    public static void ApplyWindowChrome(Form form, bool rounded = true)
    {
        void Apply()
        {
            if (!form.IsHandleCreated) return;
            int dark = 1;
            _ = DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref dark, sizeof(int));
            if (rounded)
            {
                int pref = DWMWCP_ROUND;
                _ = DwmSetWindowAttribute(form.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            // Subtle carbon-crimson border in COLORREF (0x00BBGGRR)
            int border = 0x00241D3C;
            _ = DwmSetWindowAttribute(form.Handle, DWMWA_BORDER_COLOR, ref border, sizeof(int));
        }

        if (form.IsHandleCreated) Apply();
        else form.HandleCreated += (_, _) => Apply();
    }

    public static void ApplyDarkScrollbars(Control control)
    {
        void Apply()
        {
            if (!control.IsHandleCreated) return;
            _ = SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
        }

        if (control.IsHandleCreated) Apply();
        else control.HandleCreated += (_, _) => Apply();
    }
}

/// <summary>
/// Precision Zinc / Obsidian design tokens inspired by shadcn/ui, Linear, and 21st.dev.
/// Neutral zinc surfaces keep hierarchy sharp while accents remain purposeful and restrained.
/// </summary>
internal static class Theme
{
    public static readonly Color Bg           = Color.FromArgb(0x08, 0x08, 0x0A);   // carbon-950
    public static readonly Color Rail         = Color.FromArgb(0x0B, 0x0B, 0x0E);   // top chrome
    public static readonly Color Card         = Color.FromArgb(0x10, 0x10, 0x13);   // elevated charcoal
    public static readonly Color CardTop      = Color.FromArgb(0x16, 0x15, 0x1A);   // subtle top edge
    public static readonly Color Surface      = Color.FromArgb(0x18, 0x18, 0x1D);   // interactive pill
    public static readonly Color Hover        = Color.FromArgb(0x23, 0x21, 0x27);   // charcoal hover
    public static readonly Color Field        = Color.FromArgb(0x0A, 0x0A, 0x0D);   // recessed well
    public static readonly Color Border       = Color.FromArgb(0x23, 0x22, 0x28);   // graphite hairline
    public static readonly Color BorderHi     = Color.FromArgb(0x3D, 0x37, 0x40);   // hover hairline
    public static readonly Color BorderAccent = Color.FromArgb(0x88, 0x1E, 0x32);   // crimson focus edge

    public static readonly Color Text         = Color.FromArgb(0xFA, 0xFA, 0xFA);   // crisp white
    public static readonly Color Muted        = Color.FromArgb(0x9E, 0x9C, 0xA6);   // warm zinc-400
    public static readonly Color Faint        = Color.FromArgb(0x63, 0x61, 0x6B);   // zinc-500

    public static readonly Color Accent       = Color.FromArgb(0xE1, 0x1D, 0x48);   // crimson-600
    public static readonly Color AccentHi     = Color.FromArgb(0xF4, 0x3F, 0x5E);   // crimson-500 bright
    public static readonly Color AccentDim    = Color.FromArgb(0x9F, 0x12, 0x39);   // crimson-800 pressed
    public static readonly Color AccentSoft   = Color.FromArgb(0x2A, 0x12, 0x18);   // deep crimson tint
    public static readonly Color Cyan         = Color.FromArgb(0xFB, 0x92, 0x3C);   // warm amber-orange secondary series Y
    public static readonly Color Success      = Color.FromArgb(0x10, 0xB9, 0x81);   // emerald-500
    public static readonly Color Danger       = Color.FromArgb(0xEF, 0x44, 0x44);   // red-500
    public static readonly Color Warn         = Color.FromArgb(0xF5, 0x9E, 0x0B);   // amber-500

    public static readonly Font H1       = new("Segoe UI Semibold", 18f);
    public static readonly Font H2       = new("Segoe UI Semibold", 9.75f);
    public static readonly Font Section  = new("Segoe UI Semibold", 8.5f);
    public static readonly Font Body     = new("Segoe UI", 9.25f);
    public static readonly Font BodyBold = new("Segoe UI Semibold", 9.25f);
    public static readonly Font Small    = new("Segoe UI", 8.25f);
    public static readonly Font Micro    = new("Segoe UI Semibold", 7.5f);
    public static readonly Font Mono     = new("Consolas", 9f);
    public static readonly Font MonoSmall = new("Consolas", 8.25f);

    public static Color Lerp(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.A + (b.A - a.A) * t),
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    public static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRounded(Graphics g, Rectangle r, int radius, Color c)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var path = Round(r, radius);
        using var b = new SolidBrush(c);
        g.FillPath(b, path);
    }

    public static void FillGradientRounded(Graphics g, Rectangle r, int radius, Color top, Color bottom)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var path = Round(r, radius);
        using var b = new LinearGradientBrush(new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height)), top, bottom, 90f);
        g.FillPath(b, path);
    }

    public static void StrokeRounded(Graphics g, Rectangle r, int radius, Color c, float w = 1f)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var path = Round(r, radius);
        using var p = new Pen(c, w);
        g.DrawPath(p, path);
    }

    /// <summary>Turn on flicker-free custom painting for a control.</summary>
    public static void Smooth(Control c, bool transparent = false)
    {
        var styles = ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw;
        if (transparent) styles |= ControlStyles.SupportsTransparentBackColor;
        typeof(Control).GetMethod("SetStyle", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(c, new object[] { styles, true });
    }
}

/// <summary>Scrollable dark panel that opts into native Windows dark scrollbars.</summary>
public sealed class DarkScrollPanel : Panel
{
    public DarkScrollPanel()
    {
        BackColor = Theme.Card;
        NativeUi.ApplyDarkScrollbars(this);
    }
}

/// <summary>
/// Motion.dev-inspired segmented tab dock with a spring-eased sliding active pill indicator.
/// Child FlatButtons remain real Buttons so keyboard navigation and automated UI tests work natively.
/// </summary>
public sealed class SegmentedDock : Panel
{
    private readonly List<FlatButton> _tabs = new();
    private FlatButton? _active;
    private float _pillX, _pillW;
    private float _velX, _velW;
    private bool _initialized;
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 14 };

    public SegmentedDock()
    {
        Theme.Smooth(this);
        BackColor = Theme.Bg;
        Height = 38;
        _anim.Tick += (_, _) => StepSpring();
    }

    public void AddTabs(params FlatButton[] buttons)
    {
        int x = 4;
        foreach (var btn in buttons)
        {
            btn.BackColor = Theme.Field;
            btn.Height = 30;
            btn.Radius = 7;
            btn.Width = Math.Max(78, TextRenderer.MeasureText(btn.Text, Theme.BodyBold).Width + 26);
            btn.Location = new Point(x, 4);
            btn.UseTransparentPillHost = true;
            x += btn.Width + 2;
            _tabs.Add(btn);
            Controls.Add(btn);
        }
        Width = x + 2;
    }

    public void SetActive(FlatButton active)
    {
        _active = active;
        foreach (var b in _tabs)
        {
            bool isSel = b == active;
            b.Kind = isSel ? ButtonKind.Primary : ButtonKind.Ghost;
            b.ActiveInDock = isSel;
            b.Invalidate();
        }
        if (!_initialized || !IsHandleCreated)
        {
            _pillX = active.Left;
            _pillW = active.Width;
            _velX = _velW = 0f;
            _initialized = true;
            Invalidate();
            return;
        }
        _anim.Start();
    }

    private void StepSpring()
    {
        if (_active is null) { _anim.Stop(); return; }
        const float stiffness = 0.42f;
        const float damping = 0.60f;
        float tx = _active.Left;
        float tw = _active.Width;
        _velX = (_velX + (tx - _pillX) * stiffness) * damping;
        _velW = (_velW + (tw - _pillW) * stiffness) * damping;
        _pillX += _velX;
        _pillW += _velW;
        if (MathF.Abs(tx - _pillX) < 0.4f && MathF.Abs(tw - _pillW) < 0.4f &&
            MathF.Abs(_velX) < 0.25f && MathF.Abs(_velW) < 0.25f)
        {
            _pillX = tx;
            _pillW = tw;
            _velX = _velW = 0f;
            _anim.Stop();
        }
        Invalidate(true);
    }

    internal RectangleF ActivePillBounds => new(_pillX, 4f, _pillW, Height - 8f);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Bg);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        Theme.FillRounded(g, r, 10, Theme.Field);
        Theme.StrokeRounded(g, r, 10, Theme.Border);

        if (_initialized && _pillW > 2f)
        {
            var pill = Rectangle.Round(ActivePillBounds);
            Theme.FillRounded(g, pill, 7, Theme.AccentSoft);
            Theme.StrokeRounded(g, pill, 7, Theme.BorderAccent);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _anim.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Shadcn/21st.dev-style tactile buttons with smooth hover/press transitions.</summary>
public enum ButtonKind { Primary, Secondary, Ghost, Danger }

public sealed class FlatButton : Button
{
    public ButtonKind Kind = ButtonKind.Secondary;
    public bool DangerHover { get; set; }
    public int Radius { get; set; } = 7;
    internal bool UseTransparentPillHost { get; set; }
    internal bool ActiveInDock { get; set; }

    private bool _hover, _down;
    private float _hoverT;
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 14 };

    public FlatButton(string text, ButtonKind kind = ButtonKind.Secondary)
    {
        Kind = kind;
        Text = text;
        Theme.Smooth(this);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Body;
        Height = 32;
        Cursor = Cursors.Hand;
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        TabStop = true;
        _anim.Tick += (_, _) => StepHover();
    }

    private void StepHover()
    {
        float target = _hover && Enabled ? 1f : 0f;
        _hoverT += (target - _hoverT) * 0.35f;
        if (MathF.Abs(target - _hoverT) < 0.03f) { _hoverT = target; _anim.Stop(); }
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; if (IsHandleCreated) _anim.Start(); else _hoverT = 1f; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; if (IsHandleCreated) _anim.Start(); else _hoverT = 0f; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _anim.Dispose();
        base.Dispose(disposing);
    }

    private (Color bg, Color fg, Color border) Palette()
    {
        if (!Enabled) return (Theme.Field, Theme.Faint, Color.FromArgb(0x1B, 0x1B, 0x21));

        switch (Kind)
        {
            case ButtonKind.Primary:
                // High-contrast crimson-red primary CTA with clean hover/press feedback
                if (_down) return (Theme.AccentDim, Color.White, Color.Transparent);
                return (Theme.Lerp(Theme.Accent, Theme.AccentHi, _hoverT),
                        Color.White,
                        Color.FromArgb(95, Theme.AccentHi));
            case ButtonKind.Danger:
                if (_down) return (Color.FromArgb(0xBE, 0x12, 0x3C), Color.White, Color.Transparent);
                return (Theme.Lerp(Theme.Danger, Color.FromArgb(0xFB, 0x71, 0x85), _hoverT),
                        Color.White,
                        Color.Transparent);
            case ButtonKind.Ghost:
                if (DangerHover && (_hover || _down))
                    return (_down ? Color.FromArgb(0xBE, 0x12, 0x3C) : Theme.Danger, Color.White, Color.Transparent);
                return (Theme.Lerp(Color.FromArgb(0, Theme.Hover), Theme.Hover, _hoverT),
                        Theme.Lerp(Theme.Muted, Theme.Text, _hoverT),
                        Color.Transparent);
            default:
                if (_down) return (Theme.Field, Theme.Text, Theme.BorderHi);
                return (Theme.Lerp(Theme.Surface, Theme.Hover, _hoverT),
                        Theme.Text,
                        Theme.Lerp(Theme.Border, Theme.BorderHi, _hoverT));
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (UseTransparentPillHost && Parent is SegmentedDock dock)
        {
            g.Clear(Theme.Field);
            var pill = dock.ActivePillBounds;
            var localPill = new Rectangle((int)MathF.Round(pill.X - Left), (int)MathF.Round(pill.Y - Top),
                (int)MathF.Round(pill.Width), (int)MathF.Round(pill.Height));
            if (localPill.Right > 0 && localPill.Left < Width)
            {
                Theme.FillRounded(g, localPill, 7, Theme.AccentSoft);
                Theme.StrokeRounded(g, localPill, 7, Theme.BorderAccent);
            }
            if (!ActiveInDock && _hoverT > 0.02f)
            {
                var hr = new Rectangle(0, 0, Width - 1, Height - 1);
                Theme.FillRounded(g, hr, 7, Color.FromArgb((int)(90 * _hoverT), Theme.Hover));
            }
            var textRect = new Rectangle(0, _down ? 1 : 0, Width, Height);
            Color fgColor = ActiveInDock ? Theme.Text : Theme.Lerp(Theme.Muted, Theme.Text, _hoverT);
            TextRenderer.DrawText(g, Text, ActiveInDock ? Theme.BodyBold : Font, textRect, fgColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused) Theme.StrokeRounded(g, new Rectangle(1, 1, Width - 3, Height - 3), 6, Theme.AccentHi);
            return;
        }

        g.Clear(BackColor);
        int yOff = _down ? 1 : 0;
        var r = new Rectangle(0, yOff, Width - 1, Height - 1 - yOff);
        var (bg, fg, border) = Palette();
        if (bg.A > 0) Theme.FillRounded(g, r, Radius, bg);
        if (border.A > 0) Theme.StrokeRounded(g, r, Radius, border);
        if (Focused) Theme.StrokeRounded(g, Rectangle.Inflate(r, -2, -2), Math.Max(3, Radius - 2), Theme.AccentHi);

        var font = Kind == ButtonKind.Primary && Font == Theme.Body ? Theme.BodyBold : Font;
        TextRenderer.DrawText(g, Text, font, r, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Clean shadcn/Linear dark zinc card with hairline border and crisp typography header.</summary>
public sealed class Card : Panel
{
    private string _title = "";
    private string _subtitle = "";

    public string Subtitle
    {
        get => _subtitle;
        set
        {
            _subtitle = value;
            if (_title.Length > 0) Padding = new Padding(Padding.Left, value.Length > 0 ? 54 : 38, Padding.Right, Padding.Bottom);
            Invalidate();
        }
    }

    public Card(string title = "")
    {
        Theme.Smooth(this);
        BackColor = Theme.Bg;
        _title = title;
        Padding = title.Length > 0 ? new Padding(14, 38, 14, 12) : new Padding(12);
    }

    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            Padding = value.Length > 0 ? new Padding(14, Subtitle.Length > 0 ? 54 : 38, 14, 12) : new Padding(12);
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        Theme.FillRounded(g, r, 12, Theme.Card);
        using (var topLine = new Pen(Color.FromArgb(18, 255, 255, 255), 1f))
            g.DrawLine(topLine, r.Left + 12, r.Top + 1, r.Right - 12, r.Top + 1);
        Theme.StrokeRounded(g, r, 12, Theme.Border);

        if (_title.Length > 0)
        {
            TextRenderer.DrawText(g, _title, Theme.H2, new Point(14, 11), Theme.Text, TextFormatFlags.NoPrefix);
            if (Subtitle.Length > 0)
                TextRenderer.DrawText(g, Subtitle, Theme.Small, new Point(14, 30), Theme.Muted, TextFormatFlags.NoPrefix);
        }
    }
}

/// <summary>Minimal status pill with semantic LED dot and crisp hairline ring.</summary>
public sealed class StatusPill : Control
{
    public bool MatchButtonHeight { get; set; }
    private string _text = "";
    private Color _dot = Theme.Faint;

    public StatusPill()
    {
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Font = Theme.Small;
        Height = 28;
        Width = 170;
    }

    public void Set(string text, Color dot)
    {
        if (_text == text && _dot == dot) return;
        _text = text;
        _dot = dot;
        AccessibleName = text;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        int h = MatchButtonHeight ? 32 : 26;
        var r = new Rectangle(0, (Height - h) / 2, Width - 1, h - 1);
        int radius = MatchButtonHeight ? 7 : (h - 1) / 2;
        Theme.FillRounded(g, r, radius, Theme.Field);
        Color border = _dot == Theme.Faint ? Theme.Border : Color.FromArgb(80, _dot);
        Theme.StrokeRounded(g, r, radius, border);

        int cy = r.Top + h / 2;
        using (var halo = new SolidBrush(Color.FromArgb(45, _dot))) g.FillEllipse(halo, 9, cy - 5, 10, 10);
        using (var core = new SolidBrush(_dot)) g.FillEllipse(core, 11, cy - 3, 6, 6);

        TextRenderer.DrawText(g, _text, Font, new Rectangle(26, r.Top, Math.Max(1, Width - 34), h), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Smooth eased toggle switch (shadcn crisp white/accent style).</summary>
public sealed class Toggle : Control
{
    private bool _checked;
    private float _knob;
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 12 };
    private bool _hover;

    public Toggle()
    {
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Height = 22;
        Width = 40;
        Cursor = Cursors.Hand;
        TabStop = true;
        _anim.Tick += (_, _) => Step();
    }

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            if (!IsHandleCreated) _knob = value ? 1f : 0f;
            else _anim.Start();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
    }

    public event EventHandler? CheckedChanged;

    private void Step()
    {
        float target = _checked ? 1f : 0f;
        _knob += (target - _knob) * 0.35f;
        if (Math.Abs(target - _knob) < 0.02f) { _knob = target; _anim.Stop(); }
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _anim.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (!Enabled) return;
        Focus();
        Checked = !Checked;
        base.OnMouseDown(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Space or Keys.Enter || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled) return;
        if (e.KeyCode is Keys.Space or Keys.Enter) { Checked = !Checked; e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        var track = new Rectangle(1, (Height - 20) / 2, 36, 20);
        Color trackBg = !Enabled ? Theme.Field : _checked ? Theme.Accent : (_hover ? Theme.Hover : Theme.Surface);
        Theme.FillRounded(g, track, 10, trackBg);
        Theme.StrokeRounded(g, track, 10, Enabled && _checked ? Theme.Accent : (_hover && Enabled ? Theme.BorderHi : Theme.Border));

        int kx = track.X + 2 + (int)((track.Width - 20) * _knob);
        using (var b = new SolidBrush(Enabled ? Color.White : Theme.Faint))
            g.FillEllipse(b, kx, track.Y + 2, 16, 16);

        if (Enabled && Focused)
            Theme.StrokeRounded(g, Rectangle.Inflate(track, 1, 1), 11, Theme.AccentHi);
    }
}

/// <summary>Compact captioned numeric field with an integrated shadcn precision slider underneath.</summary>
public sealed class NumField : Control
{
    private readonly NumericUpDown _num = new();
    public string Caption;
    private bool _focus;
    private bool _hoverSlider;

    public NumField(string caption, decimal min, decimal max, decimal inc, int decimals = 0)
    {
        Caption = caption;
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Height = 66;

        _num.BorderStyle = BorderStyle.None;
        _num.BackColor = Theme.Field;
        _num.ForeColor = Theme.Text;
        _num.Font = Theme.Body;
        _num.TextAlign = HorizontalAlignment.Left;
        _num.Minimum = min;
        _num.Maximum = max;
        _num.Increment = inc;
        _num.DecimalPlaces = decimals;
        _num.AccessibleName = caption;
        _num.ValueChanged += (_, _) => { Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty); };
        _num.GotFocus += (_, _) => { _focus = true; Invalidate(); };
        _num.LostFocus += (_, _) => { _focus = false; Invalidate(); };
        Controls.Add(_num);
    }

    public event EventHandler? ValueChanged;

    public decimal Value { get => _num.Value; set => _num.Value = Math.Min(_num.Maximum, Math.Max(_num.Minimum, value)); }
    public decimal Minimum => _num.Minimum;
    public decimal Maximum => _num.Maximum;

    protected override void OnEnabledChanged(EventArgs e)
    {
        _num.Enabled = Enabled;
        _num.ForeColor = Enabled ? Theme.Text : Theme.Faint;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        foreach (Control c in _num.Controls)
            if (c is not TextBox) c.Visible = false;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _num.SetBounds(10, 24, Math.Max(1, Width - 20), 20);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        TextRenderer.DrawText(g, Caption, Theme.Small, new Rectangle(1, 0, Math.Max(1, Width - 2), 18),
            Enabled ? Theme.Muted : Theme.Faint, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var box = new Rectangle(0, 18, Width - 1, 30);
        Theme.FillRounded(g, box, 7, Theme.Field);
        Color boxBorder = !Enabled ? Color.FromArgb(0x19, 0x19, 0x20) : _focus ? Theme.Text : Theme.Border;
        Theme.StrokeRounded(g, box, 7, boxBorder, _focus ? 1.3f : 1f);

        int trackY = 56;
        int left = 7;
        int right = Math.Max(left + 1, Width - 8);
        float fraction = Maximum == Minimum ? 0 : (float)((Value - Minimum) / (Maximum - Minimum));
        float end = left + fraction * (right - left);

        using (var track = new Pen(Theme.Border, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(track, left, trackY, right, trackY);

        if (end > left + 0.5f)
        {
            using var active = new Pen(Enabled ? Theme.AccentHi : Theme.Faint, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(active, left, trackY, end, trackY);
        }

        float thumbR = (_hoverSlider || Capture) && Enabled ? 5.5f : 4.5f;
        using (var fill = new SolidBrush(Enabled ? Theme.Text : Theme.Faint))
            g.FillEllipse(fill, end - thumbR, trackY - thumbR, thumbR * 2f, thumbR * 2f);
        if (Enabled)
        {
            using var ring = new Pen(Theme.Accent, 1.5f);
            g.DrawEllipse(ring, end - thumbR, trackY - thumbR, thumbR * 2f, thumbR * 2f);
        }
    }

    private void DragValue(int x)
    {
        decimal fraction = Math.Clamp((decimal)(x - 7) / Math.Max(1, Width - 15), 0, 1);
        decimal value = Minimum + fraction * (Maximum - Minimum);
        Value = Math.Round(Math.Round((value - Minimum) / _num.Increment) * _num.Increment + Minimum, _num.DecimalPlaces);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (Enabled && e.Button == MouseButtons.Left && e.Y >= 48)
        {
            Capture = true;
            _num.Focus();
            DragValue(e.X);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool over = Enabled && e.Y >= 48;
        if (over != _hoverSlider)
        {
            _hoverSlider = over;
            Cursor = over ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        if (Capture && e.Button == MouseButtons.Left) DragValue(e.X);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverSlider) { _hoverSlider = false; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e) { Capture = false; Invalidate(); base.OnMouseUp(e); }
}

/// <summary>Captioned boolean row: label on the left, Toggle on the right.</summary>
public sealed class ToggleRow : Control
{
    private readonly Toggle _toggle = new();
    public string Caption;
    private bool _hover;

    public ToggleRow(string caption)
    {
        Caption = caption;
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Height = 32;
        Cursor = Cursors.Hand;
        _toggle.BackColor = Theme.Card;
        _toggle.AccessibleName = caption;
        Controls.Add(_toggle);
        _toggle.CheckedChanged += (_, _) => CheckedChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? CheckedChanged;
    public bool Checked { get => _toggle.Checked; set => _toggle.Checked = value; }

    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        _toggle.BackColor = BackColor;
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        _toggle.Enabled = Enabled;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled) return;
        if (e.Button == MouseButtons.Left) { _toggle.Focus(); Checked = !Checked; }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _toggle.SetBounds(Width - _toggle.Width, (Height - _toggle.Height) / 2, _toggle.Width, _toggle.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        Color fg = !Enabled ? Theme.Faint : _hover ? Color.White : Theme.Text;
        TextRenderer.DrawText(g, Caption, Theme.Body, new Rectangle(1, 0, Math.Max(1, Width - 48), Height),
            fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Compact top-bar mode switcher segment.</summary>
public sealed class NavButton : Control
{
    public string Title;
    public string Caption;
    private bool _hover;
    private bool _active;

    public NavButton(string title, string caption)
    {
        Title = title;
        Caption = caption;
        Theme.Smooth(this);
        BackColor = Theme.Field;
        Height = 36;
        Cursor = Cursors.Hand;
        AccessibleName = title;
        AccessibleRole = AccessibleRole.PushButton;
        TabStop = true;
    }

    public bool Active
    {
        get => _active;
        set { if (_active == value) return; _active = value; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space) { OnClick(EventArgs.Empty); e.SuppressKeyPress = true; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        var r = new Rectangle(1, 1, Width - 3, Height - 3);
        if (_active)
        {
            Theme.FillRounded(g, r, 7, Theme.Surface);
            Theme.StrokeRounded(g, r, 7, Theme.BorderHi);
        }
        else if (_hover)
        {
            Theme.FillRounded(g, r, 7, Color.FromArgb(120, Theme.Hover));
        }

        if (_active)
        {
            int cy = Height / 2;
            using var dot = new SolidBrush(Theme.AccentHi);
            g.FillEllipse(dot, r.Left + 11, cy - 3, 6, 6);
        }

        Color fg = _active ? Theme.Text : _hover ? Theme.Text : Theme.Muted;
        int leftPad = _active ? 24 : 12;
        TextRenderer.DrawText(g, Title, _active ? Theme.BodyBold : Theme.Body,
            new Rectangle(r.Left + leftPad, r.Top, r.Width - leftPad - 8, r.Height), fg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (Focused) Theme.StrokeRounded(g, Rectangle.Inflate(r, -2, -2), 5, Theme.AccentHi);
    }
}

/// <summary>Minimal precision radar scope showing live right-stick vector, deadzone ring, and clip alert.</summary>
internal sealed class StickMonitor : Control
{
    private float _x, _y;
    private float _deadzone;
    private bool _clipping;

    public StickMonitor()
    {
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Height = 160;
    }

    public void SetPosition(float x, float y, bool clipping = false)
    {
        if (MathF.Abs(x - _x) < 0.0005f && MathF.Abs(y - _y) < 0.0005f && _clipping == clipping) return;
        _x = x;
        _y = y;
        _clipping = clipping;
        Invalidate();
    }

    public void SetDeadzone(float fraction)
    {
        float clamped = Math.Clamp(fraction, 0f, 0.9f);
        if (MathF.Abs(clamped - _deadzone) < 0.002f) return;
        _deadzone = clamped;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float radius = Math.Max(12f, Math.Min(Width, Height) / 2f - 8f);
        float cx = Width / 2f, cy = Height / 2f;
        var circle = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);

        using (var well = new SolidBrush(Theme.Field))
            g.FillEllipse(well, circle);

        using (var sub = new Pen(Color.FromArgb(0x1B, 0x1B, 0x22), 1f))
        {
            g.DrawEllipse(sub, cx - radius * 0.25f, cy - radius * 0.25f, radius * 0.5f, radius * 0.5f);
            g.DrawEllipse(sub, cx - radius * 0.75f, cy - radius * 0.75f, radius * 1.5f, radius * 1.5f);
        }
        using (var grid = new Pen(Theme.Border, 1f))
        {
            g.DrawEllipse(grid, cx - radius * 0.5f, cy - radius * 0.5f, radius, radius);
            g.DrawLine(grid, cx - radius, cy, cx + radius, cy);
            g.DrawLine(grid, cx, cy - radius, cx, cy + radius);
        }

        if (_deadzone > 0.01f)
        {
            float dzR = radius * _deadzone;
            using var dzPen = new Pen(Color.FromArgb(130, Theme.Cyan), 1f) { DashStyle = DashStyle.Dot };
            g.DrawEllipse(dzPen, cx - dzR, cy - dzR, dzR * 2f, dzR * 2f);
        }

        using (var rim = new Pen(_clipping ? Theme.Warn : Theme.BorderHi, _clipping ? 1.8f : 1f))
            g.DrawEllipse(rim, circle);

        float mag = MathF.Sqrt(_x * _x + _y * _y);
        float px = cx + Math.Clamp(_x, -1f, 1f) * radius;
        float py = cy - Math.Clamp(_y, -1f, 1f) * radius;
        Color activeColor = _clipping ? Theme.Warn : Theme.AccentHi;

        if (mag > 0.005f)
        {
            using var beam = new Pen(activeColor, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(beam, cx, cy, px, py);
        }

        using (var halo = new SolidBrush(Color.FromArgb(55, activeColor)))
            g.FillEllipse(halo, px - 7f, py - 7f, 14f, 14f);
        using (var point = new SolidBrush(activeColor))
            g.FillEllipse(point, px - 4f, py - 4f, 8f, 8f);
        using (var core = new SolidBrush(Color.White))
            g.FillEllipse(core, px - 1.8f, py - 1.8f, 3.6f, 3.6f);
    }
}

/// <summary>Structured key-value telemetry readout with subtle hairline row dividers.</summary>
internal sealed class TelemetryPanel : Control
{
    private (string Label, string Value, Color ValueColor)[] _rows = Array.Empty<(string, string, Color)>();

    public TelemetryPanel()
    {
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Height = 92;
    }

    public void SetRows(params (string Label, string Value, Color ValueColor)[] rows)
    {
        if (_rows.Length == rows.Length)
        {
            bool same = true;
            for (int i = 0; i < rows.Length; i++)
                if (_rows[i] != rows[i]) { same = false; break; }
            if (same) return;
        }
        _rows = rows;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_rows.Length == 0) return;

        int rowH = Math.Max(18, Height / _rows.Length);
        using var sep = new Pen(Color.FromArgb(0x1C, 0x1C, 0x23), 1f);
        for (int i = 0; i < _rows.Length; i++)
        {
            int y = i * rowH;
            if (i > 0) g.DrawLine(sep, 0, y, Width, y);
            var (label, value, color) = _rows[i];
            TextRenderer.DrawText(g, label, Theme.Small, new Rectangle(2, y, Width / 2, rowH),
                Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, value, Theme.MonoSmall, new Rectangle(Width / 2 - 8, y, Width / 2 + 6, rowH),
                color, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}

/// <summary>Live visual telemetry strip for Gamepad -> Keys (dual mini stick scopes + analog triggers).</summary>
internal sealed class PadTelemetryStrip : Control
{
    private bool _connected;
    private int _slot = -1;
    private XInput.XINPUT_GAMEPAD _g;

    public PadTelemetryStrip()
    {
        Theme.Smooth(this);
        BackColor = Theme.Card;
        Height = 44;
    }

    public void UpdateState(bool connected, int slot, XInput.XINPUT_GAMEPAD g)
    {
        if (_connected == connected && _slot == slot &&
            _g.sThumbLX == g.sThumbLX && _g.sThumbLY == g.sThumbLY &&
            _g.sThumbRX == g.sThumbRX && _g.sThumbRY == g.sThumbRY &&
            _g.bLeftTrigger == g.bLeftTrigger && _g.bRightTrigger == g.bRightTrigger &&
            _g.wButtons == g.wButtons)
            return;
        _connected = connected;
        _slot = slot;
        _g = g;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int cy = Height / 2;
        Color dot = _connected ? Theme.Success : Theme.Faint;
        using (var glow = new SolidBrush(Color.FromArgb(45, dot))) g.FillEllipse(glow, 2, cy - 6, 12, 12);
        using (var b = new SolidBrush(dot)) g.FillEllipse(b, 5, cy - 3, 6, 6);

        string title = _connected ? $"XInput · Слот {_slot + 1}" : "Геймпад не обнаружен";
        string sub = _connected ? $"Кнопки 0x{_g.wButtons:X4}" : "Подключите контроллер для проверки";
        TextRenderer.DrawText(g, title, Theme.BodyBold, new Rectangle(22, 3, 240, 18), _connected ? Theme.Text : Theme.Muted, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, sub, Theme.Small, new Rectangle(22, 21, 240, 16), Theme.Faint, TextFormatFlags.NoPrefix);

        int x = Math.Max(268, Width - 620);
        DrawMiniStick(g, x, 4, "LS", _g.sThumbLX / 32767f, _g.sThumbLY / 32767f, Theme.AccentHi);
        DrawMiniStick(g, x + 160, 4, "RS", _g.sThumbRX / 32767f, _g.sThumbRY / 32767f, Theme.Cyan);
        int trigW = Math.Min(132, Math.Max(80, (Width - x - 344) / 2));
        DrawTriggerBar(g, x + 324, 6, trigW, "LT", _g.bLeftTrigger);
        DrawTriggerBar(g, x + 324 + trigW + 16, 6, trigW, "RT", _g.bRightTrigger);
    }

    private static void DrawMiniStick(Graphics g, int x, int y, string label, float sx, float sy, Color color)
    {
        const int sz = 34;
        var rect = new Rectangle(x, y, sz, sz);
        using (var fill = new SolidBrush(Theme.Field)) g.FillEllipse(fill, rect);
        using (var rim = new Pen(Theme.BorderHi, 1f)) g.DrawEllipse(rim, rect);
        float cx = x + sz / 2f, cy = y + sz / 2f, r = sz / 2f - 4f;
        float px = cx + Math.Clamp(sx, -1f, 1f) * r;
        float py = cy - Math.Clamp(sy, -1f, 1f) * r;
        using (var line = new Pen(color, 1.5f)) g.DrawLine(line, cx, cy, px, py);
        using (var dot = new SolidBrush(color)) g.FillEllipse(dot, px - 2.5f, py - 2.5f, 5f, 5f);

        TextRenderer.DrawText(g, label, Theme.Micro, new Rectangle(x + sz + 8, y + 1, 108, 14), color, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, $"{(int)(sx * 100),4}%  {(int)(sy * 100),4}%", Theme.MonoSmall,
            new Rectangle(x + sz + 8, y + 16, 108, 16), Theme.Muted, TextFormatFlags.NoPrefix);
    }

    private static void DrawTriggerBar(Graphics g, int x, int y, int w, string label, byte value)
    {
        if (w < 40) return;
        TextRenderer.DrawText(g, label, Theme.Micro, new Rectangle(x, y, 24, 14), Theme.Muted, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, $"{value * 100 / 255}%", Theme.MonoSmall, new Rectangle(x + w - 42, y, 42, 14),
            value > 10 ? Theme.Text : Theme.Faint, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
        var track = new Rectangle(x, y + 19, w, 7);
        Theme.FillRounded(g, track, 3, Theme.Field);
        Theme.StrokeRounded(g, track, 3, Theme.Border);
        int fillW = (int)Math.Round(w * (value / 255f));
        if (fillW > 2) Theme.FillRounded(g, new Rectangle(x, y + 19, fillW, 7), 3, Theme.AccentHi);
    }
}

/// <summary>Dark zinc owner-drawn list view with dark scrollbars and crisp keycap badges.</summary>
public sealed class StyledList : ListView
{
    public StyledList()
    {
        View = View.Details;
        FullRowSelect = true;
        MultiSelect = false;
        HeaderStyle = ColumnHeaderStyle.Nonclickable;
        OwnerDraw = true;
        BorderStyle = BorderStyle.None;
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        SmallImageList = new ImageList { ImageSize = new Size(1, 34) };
        NativeUi.ApplyDarkScrollbars(this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) SmallImageList?.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        if (Columns.Count != 2 || ClientSize.Width < 80) return;
        int width = ClientSize.Width;
        Columns[0].Width = width * 2 / 5;
        Columns[1].Width = width - Columns[0].Width;
    }

    protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
    {
        using (var b = new SolidBrush(Theme.Card))
            e.Graphics.FillRectangle(b, new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width + 4, e.Bounds.Height));
        TextRenderer.DrawText(e.Graphics, e.Header!.Text.ToUpperInvariant(), Theme.Micro,
            new Rectangle(e.Bounds.X + 12, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 16), e.Bounds.Height),
            Theme.Faint, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right + 4, e.Bounds.Bottom - 1);
    }

    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        bool sel = e.Item!.Selected;
        Color rowBg = sel
            ? Theme.Surface
            : (e.ItemIndex % 2 == 1 ? Color.FromArgb(0x14, 0x14, 0x19) : Theme.Card);
        using (var b = new SolidBrush(rowBg))
            e.Graphics.FillRectangle(b, e.Bounds);
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool sel = e.Item!.Selected;
        string text = e.SubItem!.Text;

        if (e.ColumnIndex == 0)
        {
            if (sel)
                Theme.FillRounded(g, new Rectangle(e.Bounds.Left + 2, e.Bounds.Top + 6, 3, e.Bounds.Height - 12), 2, Theme.AccentHi);
            TextRenderer.DrawText(g, text, sel ? Theme.BodyBold : Font,
                new Rectangle(e.Bounds.X + 12, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 16), e.Bounds.Height),
                sel ? Color.White : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        bool unbound = text is "-" or "—" || text.StartsWith("- ");
        if (unbound)
        {
            TextRenderer.DrawText(g, text, Theme.Small,
                new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 14), e.Bounds.Height),
                sel ? Theme.Muted : Theme.Faint,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        var measured = TextRenderer.MeasureText(text, Theme.Small);
        int pillW = Math.Min(Math.Max(34, measured.Width + 16), Math.Max(34, e.Bounds.Width - 18));
        var pill = new Rectangle(e.Bounds.X + 10, e.Bounds.Y + (e.Bounds.Height - 23) / 2, pillW, 23);
        Theme.FillRounded(g, pill, 6, sel ? Theme.Hover : Theme.Field);
        Theme.StrokeRounded(g, pill, 6, sel ? Theme.BorderHi : Theme.Border);
        TextRenderer.DrawText(g, text, Theme.Small, pill, sel ? Color.White : Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Dark Windows 11 modal text prompt.</summary>
public static class Prompt
{
    public static bool Show(IWin32Window owner, string title, string label, string initial, out string value)
    {
        string result = initial;
        using var f = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(360, 126),
            BackColor = Theme.Bg,
            ForeColor = Theme.Text,
            Font = Theme.Body,
        };
        NativeUi.ApplyWindowChrome(f, rounded: true);
        var lbl = new Label { Text = label, AutoSize = true, Left = 18, Top = 16, ForeColor = Theme.Muted };
        var tb = new TextBox
        {
            Text = initial,
            Left = 18,
            Top = 38,
            Width = 324,
            BackColor = Theme.Field,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
        };
        var ok = new FlatButton("OK", ButtonKind.Primary) { Left = 164, Top = 78, Width = 86, BackColor = Theme.Bg };
        var no = new FlatButton("Отмена", ButtonKind.Secondary) { Left = 256, Top = 78, Width = 86, BackColor = Theme.Bg };
        bool accepted = false;
        ok.Click += (_, _) => { result = tb.Text.Trim(); accepted = true; f.DialogResult = DialogResult.OK; };
        no.Click += (_, _) => { f.DialogResult = DialogResult.Cancel; };
        f.Controls.Add(lbl);
        f.Controls.Add(tb);
        f.Controls.Add(ok);
        f.Controls.Add(no);
        f.AcceptButton = ok;
        f.CancelButton = no;
        bool ok2 = f.ShowDialog(owner) == DialogResult.OK && accepted;
        value = result;
        return ok2;
    }
}
