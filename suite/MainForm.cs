using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PadSuite;

/// <summary>Borderless Windows 11 Zinc/Obsidian window with unified minimal header and shared capture.</summary>
public sealed class MainForm : Form, IMessageFilter
{
    private readonly Panel _content = new();
    private readonly NavButton _navPad;
    private readonly NavButton _navKb;
    private readonly Control _padTab;
    private readonly Control _kbTab;
    private readonly FlowLayoutPanel _chrome;
    private readonly FlatButton _btnMax;
    private readonly Font _brandFont = new("Segoe UI Semibold", 14.5f);
    private int _swallowMouseUpMsg;

    public MainForm()
    {
        Text = "PadSuite";
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        ClientSize = new Size(1380, 840);
        MinimumSize = new Size(1060, 720);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        KeyPreview = true;
        DoubleBuffered = true;
        NativeUi.ApplyWindowChrome(this, rounded: true);

        void BeginDrag(object? _, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, 2, 0);
            }
        }
        void ToggleMaximize(object? _, EventArgs __) =>
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;

        var header = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Theme.Rail };
        Theme.Smooth(header);
        header.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Rail);

            // Minimal geometric hardware emblem (zinc/white + crisp accent core)
            var emblem = new Rectangle(18, 15, 26, 26);
            Theme.FillRounded(g, emblem, 7, Theme.Surface);
            Theme.StrokeRounded(g, emblem, 7, Theme.BorderHi);
            using (var pen = new Pen(Theme.Text, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawEllipse(pen, 24, 21, 14, 14);
            using (var core = new SolidBrush(Theme.AccentHi))
                g.FillEllipse(core, 29, 26, 4, 4);

            TextRenderer.DrawText(g, "PadSuite", _brandFont, new Point(52, 15), Theme.Text, TextFormatFlags.NoPrefix);
            int brandW = TextRenderer.MeasureText("PadSuite", _brandFont, Size.Empty, TextFormatFlags.NoPadding).Width;

            var tag = new Rectangle(52 + brandW + 10, 20, 44, 17);
            Theme.FillRounded(g, tag, 5, Theme.Surface);
            Theme.StrokeRounded(g, tag, 5, Theme.Border);
            TextRenderer.DrawText(g, "v2.0", Theme.Micro, tag, Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            using var sep = new Pen(Theme.Border, 1f);
            g.DrawLine(sep, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        // Compact recessed mode switcher pill in the header
        var navWell = new Panel { BackColor = Theme.Rail, Height = 40, Width = 382, Location = new Point(220, 8) };
        Theme.Smooth(navWell);
        navWell.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Rail);
            var r = new Rectangle(0, 0, navWell.Width - 1, navWell.Height - 1);
            Theme.FillRounded(g, r, 9, Theme.Field);
            Theme.StrokeRounded(g, r, 9, Theme.Border);
        };
        navWell.MouseDown += BeginDrag;
        navWell.DoubleClick += ToggleMaximize;

        _navKb = new NavButton("Мышь → геймпад", "Клавиатура и мышь") { BackColor = Theme.Field };
        _navPad = new NavButton("Геймпад → клавиши", "Обратное направление") { BackColor = Theme.Field };
        _navKb.SetBounds(2, 2, 186, 36);
        _navPad.SetBounds(190, 2, 190, 36);
        _navKb.Click += (_, _) => Select(false);
        _navPad.Click += (_, _) => Select(true);
        navWell.Controls.Add(_navKb);
        navWell.Controls.Add(_navPad);
        header.Controls.Add(navWell);

        _chrome = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 128,
            Padding = new Padding(0, 12, 10, 0),
            BackColor = Theme.Rail,
            WrapContents = false,
        };
        Theme.Smooth(_chrome);
        _chrome.Paint += (_, e) =>
        {
            using var sep = new Pen(Theme.Border, 1f);
            e.Graphics.DrawLine(sep, 0, _chrome.Height - 1, _chrome.Width, _chrome.Height - 1);
        };

        var btnMin = new FlatButton("−", ButtonKind.Ghost) { Width = 34, Height = 30, BackColor = Theme.Rail, Radius = 6, Margin = new Padding(4, 0, 0, 0) };
        _btnMax = new FlatButton("□", ButtonKind.Ghost) { Width = 34, Height = 30, BackColor = Theme.Rail, Radius = 6, Margin = new Padding(4, 0, 0, 0) };
        var btnClose = new FlatButton("×", ButtonKind.Ghost) { Width = 34, Height = 30, BackColor = Theme.Rail, Radius = 6, DangerHover = true, Margin = new Padding(4, 0, 0, 0) };
        btnMin.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _btnMax.Click += ToggleMaximize;
        btnClose.Click += (_, _) => Close();
        _chrome.Controls.AddRange(new Control[] { btnMin, _btnMax, btnClose });
        header.Controls.Add(_chrome);

        header.MouseDown += BeginDrag;
        header.DoubleClick += ToggleMaximize;

        string baseDir = AppContext.BaseDirectory;
        _padTab = new GamepadToKeysTab(Path.Combine(baseDir, "profile.json")) { Dock = DockStyle.Fill };
        _kbTab = new KeysToGamepadTab(Path.Combine(baseDir, "config.ini")) { Dock = DockStyle.Fill };
        _content.Dock = DockStyle.Fill;
        _content.BackColor = Theme.Bg;
        _content.Padding = new Padding(16, 10, 16, 14);
        _content.Controls.Add(_kbTab);
        _content.Controls.Add(_padTab);
        Controls.Add(_content);
        Controls.Add(header);
        Select(false);

        Resize += (_, _) =>
        {
            bool active = WindowState != FormWindowState.Minimized;
            ((KeysToGamepadTab)_kbTab).SetLiveUpdates(active);
            ((GamepadToKeysTab)_padTab).SetLiveUpdates(active);
            string glyph = WindowState == FormWindowState.Maximized ? "❐" : "□";
            if (_btnMax.Text != glyph) _btnMax.Text = glyph;
            Invalidate();
        };
        Application.AddMessageFilter(this);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (WindowState == FormWindowState.Normal)
        {
            using var pen = new Pen(Theme.Border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public KbNative.POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize;
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint wparam, nint lparam);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0024)
        {
            base.WndProc(ref m);
            nint monitor = KbNative.MonitorFromWindow(Handle, 2);
            if (monitor != 0)
            {
                var info = new KbNative.MONITORINFO { cbSize = (uint)Marshal.SizeOf<KbNative.MONITORINFO>() };
                if (KbNative.GetMonitorInfoW(monitor, ref info))
                {
                    var mmi = Marshal.PtrToStructure<MINMAXINFO>(m.LParam);
                    mmi.ptMaxPosition = new KbNative.POINT
                    {
                        X = info.rcWork.Left - info.rcMonitor.Left,
                        Y = info.rcWork.Top - info.rcMonitor.Top,
                    };
                    mmi.ptMaxSize = new KbNative.POINT
                    {
                        X = info.rcWork.Right - info.rcWork.Left,
                        Y = info.rcWork.Bottom - info.rcWork.Top,
                    };
                    Marshal.StructureToPtr(mmi, m.LParam, false);
                }
            }
            m.Result = 0;
            return;
        }
        base.WndProc(ref m);
        if (m.Msg != 0x84 || WindowState != FormWindowState.Normal) return;
        var point = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
        bool left = point.X < 6, right = point.X >= ClientSize.Width - 6, top = point.Y < 6, bottom = point.Y >= ClientSize.Height - 6;
        if (top) m.Result = left ? 13 : right ? 14 : 12;
        else if (bottom) m.Result = left ? 16 : right ? 17 : 15;
        else if (left) m.Result = 10;
        else if (right) m.Result = 11;
    }

    private void Select(bool pad)
    {
        // Cancel any in-progress key capture cleanly before switching modes
        if (Active() is { Capturing: true } prev) prev.CaptureKey(0, true);
        _navPad.Active = pad;
        _navKb.Active = !pad;
        _padTab.Visible = pad;
        _kbTab.Visible = !pad;
        (_padTab.Visible ? _padTab : _kbTab).BringToFront();
        ActiveControl = _padTab.Visible ? _padTab : _kbTab;
    }

    internal void ShowTabForTest(bool pad) => Select(pad);

    internal void ImportRewasd()
    {
        string? path = Rewasd.PickFile(this);
        if (path is null) return;

        var (msg, applied) = ImportCore(path);
        MessageBox.Show(this, msg, "Импорт reWASD", MessageBoxButtons.OK,
            applied ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    internal (string msg, bool applied) ImportCore(string path)
    {
        RewasdImportResult r;
        try { r = Rewasd.Import(path); }
        catch (Exception e) { return (e.Message, false); }

        bool pad = _padTab is GamepadToKeysTab p && p.ApplyRewasd(r);
        bool kb = _kbTab is KeysToGamepadTab k && k.ApplyRewasd(r);

        if (pad) Select(true);
        else if (kb) Select(false);

        string msg = Rewasd.Summarize(r);
        if (!pad && !kb) msg = "Nothing importable in this preset.\n\n" + msg;
        return (msg, pad || kb);
    }

    internal string ImportForTest(string path)
    {
        var (msg, applied) = ImportCore(path);
        int pad = _padTab is GamepadToKeysTab p ? p.BindCount : -1;
        int kb = _kbTab is KeysToGamepadTab k ? k.BindCount : -1;
        int layers = _kbTab is KeysToGamepadTab kk ? kk.LayerCount : -1;
        return $"applied={applied} padBinds={pad} kbBinds={kb} kbLayers={layers}\n{msg}";
    }

    internal void LayerForTest(int i)
    {
        if (_kbTab is KeysToGamepadTab k) k.SelectLayerForTest(i);
    }

    private ICaptureTab? Active()
    {
        if (_padTab.Visible && _padTab is ICaptureTab p) return p;
        if (_kbTab.Visible && _kbTab is ICaptureTab k) return k;
        return null;
    }

    private bool BelongsToCaptureArea(nint hwnd)
    {
        for (Control? c = Control.FromChildHandle(hwnd); c is not null; c = c.Parent)
        {
            if (c == _chrome) return false;
            if (c == this) return true;
        }
        return false;
    }

    bool IMessageFilter.PreFilterMessage(ref Message m)
    {
        if (_swallowMouseUpMsg != 0 && m.Msg == _swallowMouseUpMsg)
        {
            _swallowMouseUpMsg = 0;
            return true;
        }
        if (Active() is { Capturing: true } cap && BelongsToCaptureArea(m.HWnd))
        {
            (MouseButtons button, int upMsg)? mapped = m.Msg switch
            {
                0x0201 or 0x0203 => (MouseButtons.Left, 0x0202),
                0x0204 or 0x0206 => (MouseButtons.Right, 0x0205),
                0x0207 or 0x0209 => (MouseButtons.Middle, 0x0208),
                0x020B or 0x020D => ((((int)((long)m.WParam >> 16) & 0xFFFF) == 1
                    ? MouseButtons.XButton1 : MouseButtons.XButton2), 0x020C),
                _ => null
            };
            if (mapped is { } hit)
            {
                _swallowMouseUpMsg = hit.upMsg;
                cap.CaptureMouse(hit.button);
                return true;
            }
        }
        return false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (Active() is { Capturing: true } cap && msg.Msg is 0x0100 or 0x0104)
        {
            int vk = (int)msg.WParam & 0xFF;
            if (vk == 0x10)
            {
                uint sc = (uint)(((long)msg.LParam >> 16) & 0xFF);
                uint mapped = MapVirtualKeyW(sc, 3);
                if (mapped is 0xA0 or 0xA1) vk = (int)mapped;
            }
            else if (vk == 0x11)
            {
                vk = ((long)msg.LParam & (1L << 24)) != 0 ? 0xA3 : 0xA2;
            }
            else if (vk == 0x12)
            {
                vk = ((long)msg.LParam & (1L << 24)) != 0 ? 0xA5 : 0xA4;
            }
            cap.CaptureKey(vk, (keyData & Keys.KeyCode) == Keys.Escape);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var c = Active();
        if (c is { Capturing: true })
        {
            c.CaptureKey(e.KeyValue, e.KeyCode == Keys.Escape);
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var c = Active();
        if (c is { Capturing: true }) c.CaptureMouse(e.Button);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Application.RemoveMessageFilter(this);
            _brandFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
