using System.Runtime.InteropServices;

namespace PadMap;

public sealed class MainForm : Form, IMessageFilter
{
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

    private readonly string _profilePath;
    private Profile _p;
    private int _swallowMouseUpMsg;

    private readonly Engine _engine = new();
    private Gp? _capture;
    private bool _running;

    private readonly ListView _list = new();
    private readonly CheckBox _chkRight = new(), _chkLeft = new();
    private readonly NumericUpDown _nRSens = new(), _nLSens = new(), _nDead = new(), _nTrig = new();
    private readonly Button _btnStart = new(), _btnStop = new(), _btnAssign = new(), _btnClear = new(),
                           _btnSave = new(), _btnLoad = new();
    private readonly Label _lblStatus = new(), _lblLive = new();
    private readonly System.Windows.Forms.Timer _ui = new();

    public MainForm(string profilePath)
    {
        _profilePath = profilePath;
        string? loadError = null;
        try { _p = Profile.Load(profilePath); }
        catch (Exception ex) { loadError = ex.Message; _p = Profile.Default(); }

        Text = "PadMap — gamepad to keyboard/mouse remapper";
        ClientSize = new Size(760, 560);
        KeyPreview = true;
        Font = new Font("Segoe UI", 9f);

        BuildUi();
        RefreshList();
        LoadFieldsFromProfile();
        if (loadError is not null) _lblStatus.Text = "load error — defaults used";

        _ui.Interval = 60;
        _ui.Tick += (_, _) => UpdateLive();
        _ui.Start();

        _engine.Changed += () => { /* UI reads snapshot on timer */ };
        Application.AddMessageFilter(this);
    }

    private void BuildUi()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 42 };
        Place(_btnStart, 8, 8, 90, 26, "Start"); _btnStart.Click += (_, _) => Start();
        Place(_btnStop, 104, 8, 90, 26, "Stop"); _btnStop.Click += (_, _) => Stop();
        Place(_btnSave, 210, 8, 90, 26, "Save"); _btnSave.Click += (_, _) => SaveProfile();
        Place(_btnLoad, 306, 8, 90, 26, "Load"); _btnLoad.Click += (_, _) => LoadProfile();
        _lblStatus.AutoSize = true; _lblStatus.Location = new Point(410, 14); _lblStatus.Text = "stopped";
        top.Controls.AddRange([_btnStart, _btnStop, _btnSave, _btnLoad, _lblStatus]);

        _list.View = View.Details; _list.FullRowSelect = true; _list.MultiSelect = false;
        _list.Columns.Add("Gamepad", 150); _list.Columns.Add("Action", 200);
        _list.Location = new Point(8, 50); _list.Size = new Size(470, 420);
        _list.DoubleClick += (_, _) => BeginCapture();

        Place(_btnAssign, 8, 478, 150, 26, "Assign key/mouse"); _btnAssign.Click += (_, _) => BeginCapture();
        Place(_btnClear, 164, 478, 90, 26, "Clear"); _btnClear.Click += (_, _) => ClearSel();

        var grp = new GroupBox { Text = "Analog / options", Location = new Point(490, 50), Size = new Size(262, 420) };
        int y = 26;
        _chkRight.Text = "Right stick -> mouse"; _chkRight.Location = new Point(12, y); y += 26;
        y = NumRow(grp, "sensitivity", _nRSens, 1, 200, y);
        _chkLeft.Text = "Left stick -> mouse"; _chkLeft.Location = new Point(12, y + 6); y += 32;
        y = NumRow(grp, "sensitivity", _nLSens, 1, 200, y);
        y = NumRow(grp, "stick deadzone", _nDead, 0, 30000, y);
        y = NumRow(grp, "trigger threshold", _nTrig, 0, 255, y);
        grp.Controls.Add(_chkRight); grp.Controls.Add(_chkLeft);
        _chkRight.CheckedChanged += (_, _) => { _p.RightStickToMouse = _chkRight.Checked; if (_running) _engine.Profile = _p; };
        _chkLeft.CheckedChanged += (_, _) => { _p.LeftStickToMouse = _chkLeft.Checked; if (_running) _engine.Profile = _p; };
        _nRSens.ValueChanged += (_, _) => { _p.RightStickSens = (float)_nRSens.Value; if (_running) _engine.Profile = _p; };
        _nLSens.ValueChanged += (_, _) => { _p.LeftStickSens = (float)_nLSens.Value; if (_running) _engine.Profile = _p; };
        _nDead.ValueChanged += (_, _) => { _p.StickDeadzone = (int)_nDead.Value; if (_running) _engine.Profile = _p; };
        _nTrig.ValueChanged += (_, _) => { _p.TriggerThreshold = (int)_nTrig.Value; if (_running) _engine.Profile = _p; };

        _lblLive.Location = new Point(8, 510); _lblLive.Size = new Size(744, 42);
        _lblLive.BorderStyle = BorderStyle.FixedSingle;

        Controls.AddRange([_list, _btnAssign, _btnClear, grp, top, _lblLive]);
    }

    private static int NumRow(Control parent, string caption, NumericUpDown n, int lo, int hi, int y)
    {
        var lbl = new Label { Text = caption, Location = new Point(12, y + 3), AutoSize = true };
        n.Location = new Point(150, y); n.Width = 90;
        n.Minimum = lo; n.Maximum = hi;
        parent.Controls.Add(lbl); parent.Controls.Add(n);
        return y + 26;
    }

    private static void Place(Control c, int x, int y, int w, int h, string text)
    {
        c.Location = new Point(x, y); c.Size = new Size(w, h); c.Text = text;
    }

    private void LoadFieldsFromProfile()
    {
        _chkRight.Checked = _p.RightStickToMouse;
        _chkLeft.Checked = _p.LeftStickToMouse;
        _nRSens.Value = Clamp((int)_p.RightStickSens, 1, 200);
        _nLSens.Value = Clamp((int)_p.LeftStickSens, 1, 200);
        _nDead.Value = Clamp(_p.StickDeadzone, 0, 30000);
        _nTrig.Value = Clamp(_p.TriggerThreshold, 0, 255);
    }

    private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

    private void RefreshList()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var gp in Enum.GetValues<Gp>())
        {
            var b = _p.For(gp);
            var it = new ListViewItem(gp.ToString()) { Tag = gp };
            it.SubItems.Add(b?.Describe() ?? "-");
            _list.Items.Add(it);
        }
        _list.EndUpdate();
    }

    private Gp? Selected()
        => _list.SelectedItems.Count > 0 ? (Gp?)_list.SelectedItems[0].Tag : null;

    private void BeginCapture()
    {
        var sel = Selected();
        if (sel is null) return;
        _capture = sel;
        _lblStatus.Text = $"press a key or mouse button for {sel} (Esc = cancel)";
    }

    private void ClearSel()
    {
        var sel = Selected();
        if (sel is null) return;
        _p.Clear(sel.Value);
        RefreshList();
        if (_running) _engine.Profile = _p;
    }

    private bool BelongsToForm(nint hwnd)
    {
        for (Control? c = Control.FromChildHandle(hwnd); c is not null; c = c.Parent)
            if (c == this) return true;
        return false;
    }

    bool IMessageFilter.PreFilterMessage(ref Message m)
    {
        if (_swallowMouseUpMsg != 0 && m.Msg == _swallowMouseUpMsg)
        {
            _swallowMouseUpMsg = 0;
            return true;
        }
        if (_capture is not null && BelongsToForm(m.HWnd))
        {
            (int code, int upMsg)? mapped = m.Msg switch
            {
                0x0201 or 0x0203 => (0, 0x0202),
                0x0204 or 0x0206 => (1, 0x0205),
                0x0207 or 0x0209 => (2, 0x0208),
                0x020B or 0x020D => ((((int)((long)m.WParam >> 16) & 0xFFFF) == 1 ? 3 : 4), 0x020C),
                _ => null
            };
            if (mapped is { } hit)
            {
                _swallowMouseUpMsg = hit.upMsg;
                _p.Set(_capture.Value, Act.MouseBtn, hit.code);
                _capture = null;
                RefreshList();
                if (_running) _engine.Profile = _p;
                _lblStatus.Text = "bound";
                return true;
            }
        }
        return false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_capture is not null && msg.Msg is 0x0100 or 0x0104)
        {
            if ((keyData & Keys.KeyCode) == Keys.Escape)
            {
                _capture = null;
                _lblStatus.Text = "cancelled";
                return true;
            }
            int vk = (int)msg.WParam & 0xFF;
            if (vk == 0x10)
            {
                uint sc = (uint)(((long)msg.LParam >> 16) & 0xFF);
                uint mapped = MapVirtualKeyW(sc, 3);
                if (mapped is 0xA0 or 0xA1) vk = (int)mapped;
            }
            else if (vk == 0x11) vk = ((long)msg.LParam & (1L << 24)) != 0 ? 0xA3 : 0xA2;
            else if (vk == 0x12) vk = ((long)msg.LParam & (1L << 24)) != 0 ? 0xA5 : 0xA4;
            if (vk > 0)
            {
                _p.Set(_capture.Value, Act.Key, vk);
                _capture = null;
                RefreshList();
                if (_running) _engine.Profile = _p;
                _lblStatus.Text = "bound";
            }
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_capture is null) return;
        e.Handled = true;
        if (e.KeyCode == Keys.Escape) { _capture = null; _lblStatus.Text = "cancelled"; return; }
        int vk = e.KeyValue;
        if (vk <= 0) return;
        _p.Set(_capture.Value, Act.Key, vk);
        _capture = null;
        RefreshList();
        if (_running) _engine.Profile = _p;
        _lblStatus.Text = "bound";
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_capture is null) return;
        int code = e.Button switch
        {
            MouseButtons.Left => 0,
            MouseButtons.Right => 1,
            MouseButtons.Middle => 2,
            MouseButtons.XButton1 => 3,
            MouseButtons.XButton2 => 4,
            _ => -1
        };
        if (code < 0) return;
        _p.Set(_capture.Value, Act.MouseBtn, code);
        _capture = null;
        RefreshList();
        if (_running) _engine.Profile = _p;
        _lblStatus.Text = "bound";
    }

    private void Start()
    {
        _engine.Start(_p);
        _running = true;
        _lblStatus.Text = "mapping ON";
    }

    private void Stop()
    {
        _engine.Stop();
        _running = false;
        _lblStatus.Text = "stopped";
    }

    private void SaveProfile()
    {
        try
        {
            _p.Save(_profilePath);
            _lblStatus.Text = "saved " + Path.GetFileName(_profilePath);
        }
        catch (Exception ex)
        {
            _lblStatus.Text = "save failed: " + ex.Message;
        }
    }

    private void LoadProfile()
    {
        try
        {
            _p = Profile.Load(_profilePath);
            RefreshList();
            LoadFieldsFromProfile();
            if (_running) { _engine.Stop(); _engine.Start(_p); }
            _lblStatus.Text = "loaded";
        }
        catch (Exception ex)
        {
            _lblStatus.Text = "load failed: " + ex.Message;
        }
    }

    private void UpdateLive()
    {
        var g = _engine.Last;
        _lblLive.Text =
            $"slot {(_engine.Connected ? _engine.Slot.ToString() : "-")}   btn=0x{g.wButtons:X4}\n" +
            $"L({g.sThumbLX,6},{g.sThumbLY,6})  R({g.sThumbRX,6},{g.sThumbRY,6})  LT={g.bLeftTrigger,3} RT={g.bRightTrigger,3}";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        Application.RemoveMessageFilter(this);
        _ui.Stop();
        _engine.Dispose();
        base.OnFormClosing(e);
    }
}
