namespace PadSuite;

/// <summary>Tab contract for the shared key/mouse capture driven by MainForm.</summary>
public interface ICaptureTab
{
    bool Capturing { get; }
    void CaptureKey(int vk, bool isEscape);
    void CaptureMouse(MouseButtons button);
}

/// <summary>Gamepad -> keyboard/mouse tab (interactive obsidian mapping editor).</summary>
public sealed class GamepadToKeysTab : UserControl, ICaptureTab
{
    private readonly string _profilePath;
    private PadProfile _p;
    private readonly PadEngine _engine = new();
    private Gp? _capture;
    private bool _running;

    private readonly StyledList _list = new();
    private readonly PadDiagram _diagram = new();
    private readonly ToggleRow _rowRight = new("Правый стик → мышь");
    private readonly ToggleRow _rowLeft = new("Левый стик → мышь");
    private readonly NumField _nRSens = new("Скорость правого стика", 1, 200, 1);
    private readonly NumField _nLSens = new("Скорость левого стика", 1, 200, 1);
    private readonly NumField _nDead = new("Мёртвая зона стиков", 0, 30000, 100);
    private readonly NumField _nTrig = new("Порог триггеров", 0, 255, 1);
    private readonly FlatButton _btnStart = new("Запустить", ButtonKind.Primary);
    private readonly FlatButton _btnStop = new("Остановить", ButtonKind.Secondary);
    private readonly FlatButton _btnAssign = new("Назначить", ButtonKind.Primary);
    private readonly FlatButton _btnClear = new("Очистить", ButtonKind.Secondary);
    private readonly FlatButton _btnSave = new("Сохранить", ButtonKind.Secondary);
    private readonly FlatButton _btnLoad = new("Загрузить", ButtonKind.Secondary);
    private readonly FlatButton _btnDefault = new("Сбросить", ButtonKind.Secondary);
    private readonly FlatButton _btnImport = new("Импорт", ButtonKind.Secondary);
    private readonly StatusPill _pill = new();
    private readonly PadTelemetryStrip _telemetry = new();
    private readonly ToolTip _tip = new();
    private readonly System.Windows.Forms.Timer _ui = new();
    private bool _allowLiveUpdates = true;
    private long _nextDisconnectedScanMs;
    private int _cachedUiSlot = -1;

    public GamepadToKeysTab(string profilePath)
    {
        _profilePath = profilePath;
        string? loadError = null;
        try { _p = PadProfile.Load(profilePath); }
        catch (Exception ex) { loadError = ex.Message; _p = PadProfile.Default(); }

        BackColor = Theme.Bg;
        BuildUi();
        RefreshList();
        LoadFields();
        UpdateButtons();
        if (loadError is not null) SetStatus("Ошибка профиля — загружены умолчания", Theme.Danger);

        _ui.Interval = 60;
        _ui.Tick += (_, _) => UpdateLive();
        VisibleChanged += (_, _) => RefreshLiveUpdates();
        _ui.Start();
    }

    internal bool LiveUpdatesEnabled => _ui.Enabled;
    internal void SetLiveUpdates(bool allowed) { _allowLiveUpdates = allowed; RefreshLiveUpdates(); }

    private void RefreshLiveUpdates()
    {
        _ui.Enabled = Visible && _allowLiveUpdates;
        if (_ui.Enabled) UpdateLive();
    }

    public bool Capturing => _capture is not null;

    internal int BindCount => _p.Binds.Count;

    public void CaptureKey(int vk, bool isEscape)
    {
        if (_capture is null) return;
        if (isEscape)
        {
            _capture = null;
            _diagram.SetCapturing(null);
            SetStatus("Назначение отменено", Theme.Faint);
            return;
        }
        if (vk <= 0) return;
        _p.Set(_capture.Value, Act.Key, vk);
        _capture = null;
        _diagram.SetCapturing(null);
        RefreshList();
        if (_running) _engine.Profile = _p;
        SetStatus("Назначение изменено", Theme.Success);
    }

    public void CaptureMouse(MouseButtons button)
    {
        if (_capture is null) return;
        int code = button switch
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
        _diagram.SetCapturing(null);
        RefreshList();
        if (_running) _engine.Profile = _p;
        SetStatus("Назначение изменено", Theme.Success);
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Bg,
            ColumnCount = 1,
            RowCount = 3
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));

        // ---- unified command bar ----
        var bar = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        var leftFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, WrapContents = false, Padding = new Padding(0, 3, 0, 0) };
        foreach (var b in new[] { _btnSave, _btnLoad, _btnDefault, _btnImport })
        {
            b.BackColor = Theme.Bg;
            b.Width = Math.Max(92, TextRenderer.MeasureText(b.Text, b.Font).Width + 26);
            b.Margin = new Padding(0, 0, 8, 0);
            leftFlow.Controls.Add(b);
        }

        var rightFlow = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 236, BackColor = Theme.Bg, WrapContents = false, Padding = new Padding(0, 3, 0, 0) };
        foreach (var b in new[] { _btnStart, _btnStop })
        {
            b.BackColor = Theme.Bg;
            b.Width = Math.Max(108, TextRenderer.MeasureText(b.Text, b.Font).Width + 28);
            b.Margin = new Padding(0, 0, 8, 0);
            rightFlow.Controls.Add(b);
        }

        var statusHost = new Panel { Dock = DockStyle.Right, Width = 228, BackColor = Theme.Bg, Padding = new Padding(0, 3, 12, 0) };
        _pill.Dock = DockStyle.Top;
        _pill.Height = 34;
        _pill.BackColor = Theme.Bg;
        _pill.MatchButtonHeight = true;
        statusHost.Controls.Add(_pill);

        _btnStart.Click += (_, _) => Start();
        _btnStop.Click += (_, _) => Stop();
        _btnSave.Click += (_, _) => SaveProfile();
        _btnLoad.Click += (_, _) => LoadProfile();
        _btnDefault.Click += (_, _) => UseDefaults();
        _btnImport.Click += (_, _) => ImportRewasd();
        _tip.SetToolTip(_btnImport, "Загрузить профиль из файла .rewasd");

        bar.Controls.Add(leftFlow);
        bar.Controls.Add(statusHost);
        bar.Controls.Add(rightFlow);
        _pill.Set("Ввод остановлен", Theme.Faint);

        // ---- main workspace: bindings list + interactive controller & options ----
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 6, 0, 8) };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));

        var listCard = new Card("Назначения") { Subtitle = "Выберите кнопку в списке или нажмите на контроллер", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0) };
        _list.Dock = DockStyle.Fill;
        _list.Columns.Add("Геймпад", 150);
        _list.Columns.Add("Действие", 180);
        _list.DoubleClick += (_, _) => BeginCapture();
        var listBtns = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.Card };
        _btnAssign.SetBounds(0, 8, 156, 34);
        _btnClear.SetBounds(164, 8, 100, 34);
        _btnAssign.Click += (_, _) => BeginCapture();
        _btnClear.Click += (_, _) => ClearSel();
        listBtns.Controls.Add(_btnAssign);
        listBtns.Controls.Add(_btnClear);
        listCard.Controls.Add(_list);
        listCard.Controls.Add(listBtns);

        var diagCard = new Card("Интерактивная раскладка") { Subtitle = "Нажмите кнопку на геймпаде для быстрого назначения", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10) };
        _diagram.Dock = DockStyle.Fill;
        _diagram.TargetPicked += gp =>
        {
            SelectGpInList(gp);
            BeginCaptureFor(gp);
        };
        diagCard.Controls.Add(_diagram);

        var optCard = new Card("Стики и триггеры") { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var opts = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Card, ColumnCount = 2, RowCount = 3 };
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        opts.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        opts.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        opts.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        foreach (var field in new Control[] { _rowRight, _rowLeft, _nRSens, _nLSens, _nDead, _nTrig })
        {
            field.Dock = DockStyle.Fill;
            field.Margin = new Padding(4, 2, 4, 2);
            opts.Controls.Add(field);
        }
        _rowRight.CheckedChanged += (_, _) => { _p.RightStickToMouse = _rowRight.Checked; if (_running) _engine.Profile = _p; };
        _rowLeft.CheckedChanged += (_, _) => { _p.LeftStickToMouse = _rowLeft.Checked; if (_running) _engine.Profile = _p; };
        _nRSens.ValueChanged += (_, _) => { _p.RightStickSens = (float)_nRSens.Value; if (_running) _engine.Profile = _p; };
        _nLSens.ValueChanged += (_, _) => { _p.LeftStickSens = (float)_nLSens.Value; if (_running) _engine.Profile = _p; };
        _nDead.ValueChanged += (_, _) => { _p.StickDeadzone = (int)_nDead.Value; if (_running) _engine.Profile = _p; };
        _nTrig.ValueChanged += (_, _) => { _p.TriggerThreshold = (int)_nTrig.Value; if (_running) _engine.Profile = _p; };
        optCard.Controls.Add(opts);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 248));
        right.Controls.Add(diagCard, 0, 0);
        right.Controls.Add(optCard, 0, 1);
        body.Controls.Add(listCard, 0, 0);
        body.Controls.Add(right, 1, 0);

        // ---- live telemetry strip ----
        var liveCard = new Card("Телеметрия геймпада") { Dock = DockStyle.Fill, Padding = new Padding(16, 38, 16, 10), Margin = Padding.Empty };
        _telemetry.Dock = DockStyle.Fill;
        liveCard.Controls.Add(_telemetry);

        root.Controls.Add(bar, 0, 0);
        root.Controls.Add(body, 0, 1);
        root.Controls.Add(liveCard, 0, 2);
        Controls.Add(root);
    }

    private void SelectGpInList(Gp gp)
    {
        foreach (ListViewItem item in _list.Items)
        {
            if (item.Tag is Gp itemGp && itemGp == gp)
            {
                item.Selected = true;
                item.EnsureVisible();
                break;
            }
        }
    }

    private void LoadFields()
    {
        _rowRight.Checked = _p.RightStickToMouse;
        _rowLeft.Checked = _p.LeftStickToMouse;
        _nRSens.Value = Clamp(_p.RightStickSens, 1, 200);
        _nLSens.Value = Clamp(_p.LeftStickSens, 1, 200);
        _nDead.Value = Clamp(_p.StickDeadzone, 0, 30000);
        _nTrig.Value = Clamp(_p.TriggerThreshold, 0, 255);
    }

    private void UpdateButtons()
    {
        _btnStart.Enabled = !_running;
        _btnStop.Enabled = _running;
    }

    private static decimal Clamp(float v, decimal lo, decimal hi) => Math.Min(hi, Math.Max(lo, (decimal)v));

    private void RefreshList()
    {
        Gp? keep = Selected();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var gp in Enum.GetValues<Gp>())
        {
            var b = _p.For(gp);
            var it = new ListViewItem(gp.ToString()) { Tag = gp };
            it.SubItems.Add(b?.Describe() ?? "-");
            if (keep == gp) it.Selected = true;
            _list.Items.Add(it);
        }
        _list.EndUpdate();
        _diagram.Profile = _p;
    }

    private Gp? Selected()
        => _list.SelectedItems.Count > 0 ? (Gp?)_list.SelectedItems[0].Tag : null;

    private void BeginCapture()
    {
        var sel = Selected();
        if (sel is null) { SetStatus("Сначала выберите строку", Theme.Warn); return; }
        BeginCaptureFor(sel.Value);
    }

    private void BeginCaptureFor(Gp target)
    {
        _capture = target;
        _diagram.SetCapturing(target);
        SetStatus($"Нажмите клавишу для {target}", Theme.Accent);
    }

    private void ClearSel()
    {
        var sel = Selected();
        if (sel is null) return;
        _p.Clear(sel.Value);
        RefreshList();
        if (_running) _engine.Profile = _p;
    }

    private void UseDefaults()
    {
        _p = PadProfile.Default();
        RefreshList();
        LoadFields();
        if (_running) _engine.Profile = _p;
        SetStatus("Настройки сброшены", Theme.Success);
    }

    private void ImportRewasd() => (FindForm() as MainForm)?.ImportRewasd();

    /// <summary>Apply the gamepad→keys side of an imported preset. False if it had none.</summary>
    internal bool ApplyRewasd(RewasdImportResult r)
    {
        if (r.Profile is null) return false;
        if (_running) { _engine.Stop(); _running = false; }
        _p = r.Profile;
        RefreshList();
        LoadFields();
        UpdateButtons();
        SetStatus($"Импортировано: {r.ProfileImported}", Theme.Success);
        return true;
    }

    private void Start()
    {
        _engine.Start(_p);
        _running = true;
        UpdateButtons();
        SetStatus("Ввод включён", Theme.Success);
    }

    private void Stop()
    {
        _engine.Stop();
        _running = false;
        UpdateButtons();
        SetStatus("Ввод остановлен", Theme.Faint);
    }

    private void SaveProfile()
    {
        try
        {
            _p.Save(_profilePath);
            SetStatus("Профиль сохранён", Theme.Success);
        }
        catch (Exception ex)
        {
            SetStatus("Ошибка сохранения: " + ex.Message, Theme.Danger);
        }
    }

    private void LoadProfile()
    {
        try
        {
            _p = PadProfile.Load(_profilePath);
            RefreshList();
            LoadFields();
            if (_running) { _engine.Stop(); _engine.Start(_p); }
            SetStatus("Профиль загружен", Theme.Success);
        }
        catch (Exception ex)
        {
            SetStatus("Ошибка загрузки: " + ex.Message, Theme.Danger);
        }
    }

    private void SetStatus(string text, Color dot) => _pill.Set(text, dot);

    private void UpdateLive()
    {
        int slot;
        bool conn;
        XInput.XINPUT_GAMEPAD g = default;

        if (_running)
        {
            slot = _engine.Slot;
            conn = _engine.Connected;
            g = _engine.Last;
        }
        else
        {
            long nowMs = Environment.TickCount64;
            int skip = KbEngine.ActiveVirtualSlot;
            XInput.XINPUT_STATE st = default;
            conn = false;
            if (_cachedUiSlot >= 0 && _cachedUiSlot != skip)
            {
                conn = XInput.Get(_cachedUiSlot, out st);
                if (!conn) { _cachedUiSlot = -1; _nextDisconnectedScanMs = nowMs + 250; }
            }
            else if (nowMs >= _nextDisconnectedScanMs)
            {
                _cachedUiSlot = XInput.FirstConnected(out st, skip);
                conn = _cachedUiSlot >= 0;
                if (!conn) _nextDisconnectedScanMs = nowMs + 250;
            }
            slot = conn ? _cachedUiSlot : -1;
            if (conn) g = st.Gamepad;
        }

        _telemetry.UpdateState(conn, slot, g);
        _diagram.SetLiveState(conn, g);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _ui.Dispose(); _tip.Dispose(); _engine.Dispose(); }
        base.Dispose(disposing);
    }
}
