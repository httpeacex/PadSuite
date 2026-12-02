namespace PadSuite;

/// <summary>Keyboard/mouse -> virtual gamepad tab (the KbmPad side, in the GUI).</summary>
public sealed class KeysToGamepadTab : UserControl, ICaptureTab
{
    private readonly string _configPath;
    private KbConfig _c;
    private readonly KbEngine _engine = new();
    private int _captureRow = -1;
    private bool _captureActivation;
    private bool _captureAppend;
    private int _editLayer = -1;              // -1 = base, else index into _c.Layers

    private static readonly Target[] TargetOrder =
    {
        Target.A, Target.B, Target.X, Target.Y, Target.LB, Target.RB, Target.LT, Target.RT,
        Target.LS, Target.RS, Target.Start, Target.Back, Target.Guide, Target.Up, Target.Down, Target.Left, Target.Right
    };

    private readonly FlowLayoutPanel _layerBar = new();
    private readonly FlowLayoutPanel _layerPanel = new();
    private readonly FlatButton _btnAct = new("Клавиша слоя", ButtonKind.Primary);
    private readonly ToggleRow _rowLatch = new("По нажатию");
    private readonly FlatButton _btnRename = new("Переименовать", ButtonKind.Secondary);
    private readonly FlatButton _btnLayerSens = new("Сенса слоя", ButtonKind.Secondary) { Width = 184, Margin = new Padding(0, 4, 6, 0) };
    private readonly FlatButton _btnLayerRecoil = new("Отдача ЛКМ", ButtonKind.Secondary) { Width = 156, Margin = new Padding(0, 4, 6, 0) };
    private readonly ToolTip _tip = new();

    private KbLayer? CurLayer => _editLayer >= 0 && _editLayer < _c.Layers.Count ? _c.Layers[_editLayer] : null;

    private sealed class Row
    {
        public string Label = "";
        public Func<int> Get = () => 0;
        public Func<string>? DescribeText;
        public Action<int> Set = _ => { };
        public Action? Clear;                    // null -> Set(Src.None)
        public Func<string?>? Note;              // extra marker, e.g. "(off)"
    }

    private readonly List<Row> _rows = new();

    private readonly StyledList _list = new();
    private readonly NumField _nTick = new("Обновление, мс", 1, 100, 1);
    private readonly NumField _nDead = new("Зона LS, %", 0, 90, 1);
    private readonly NumField _nSX = new("Скорость X", 0.1m, 20m, 0.1m, 2);
    private readonly NumField _nSY = new("Скорость Y", 0.1m, 20m, 0.1m, 2);
    private readonly NumField _nCurve = new("Степень кривой", 0.1m, 4m, 0.1m, 2);
    private readonly ToggleRow _rowCustomCurve = new("Своя кривая отклика");
    private readonly ToggleRow _rowSmoothCurve = new("Сгладить кривую (сплайн)");
    private readonly ToggleRow _rowRadial = new("Радиальная кривая");
    private readonly ToggleRow _rowImported = new("Мышь из reWASD");
    private readonly ToggleRow _rowOneEuro = new("Адаптивный фильтр (One Euro)");
    private readonly ToggleRow _rowSmartRecoil = new("Умная анти-отдача");
    private readonly NumField _nOneEuroMin = new("Плавность, Гц", 2m, 60m, 1m, 1);
    private readonly NumField _nOneEuroBeta = new("Резкость (Beta)", 0m, 0.5m, 0.005m, 3);
    private readonly NumField _nWindow = new("Окно скорости, мс", 8, 250, 1);
    private readonly FlatButton _btnPresetLinear = new("Линейная", ButtonKind.Secondary) { Height = 30, Font = Theme.Small };
    private readonly FlatButton _btnPresetStandard = new("Standard⁻¹", ButtonKind.Secondary) { Height = 30, Font = Theme.Small };
    private readonly FlatButton _btnPresetDynamic = new("Dynamic⁻¹", ButtonKind.Secondary) { Height = 30, Font = Theme.Small };
    private readonly FlatButton _btnPresetPrecise = new("Точный", ButtonKind.Secondary) { Height = 30, Font = Theme.Small };
    private readonly FlatButton _btnQuickLinear = new("Линейная", ButtonKind.Secondary) { Height = 32, Font = Theme.Small };
    private readonly FlatButton _btnQuickStandard = new("Standard⁻¹", ButtonKind.Secondary) { Height = 32, Font = Theme.Small };
    private readonly FlatButton _btnQuickDynamic = new("Dynamic⁻¹", ButtonKind.Secondary) { Height = 32, Font = Theme.Small };
    private readonly FlatButton _btnQuickPrecise = new("Точный", ButtonKind.Secondary) { Height = 32, Font = Theme.Small };
    private readonly NumField _nCurve10 = new("10%", 0, 100, 1);
    private readonly NumField _nCurve25 = new("25%", 0, 100, 1);
    private readonly NumField _nCurve40 = new("40%", 0, 100, 1);
    private readonly NumField _nCurve50 = new("50%", 0, 100, 1);
    private readonly NumField _nCurve65 = new("65%", 0, 100, 1);
    private readonly NumField _nCurve75 = new("75%", 0, 100, 1);
    private readonly NumField _nCurve90 = new("90%", 0, 100, 1);
    private readonly NumField _nSmooth = new("Отклик (1 — сразу)", 0.05m, 1m, 0.05m, 2);
    private readonly NumField _nTransition = new("Плавность переходов, мс", 0, 16, 1);
    private readonly NumField _nFlickCarry = new("Доводка флика, мс", 0, 60, 2);
    private readonly NumField _nLayerTransition = new("Переход слоёв, мс", 0, 400, 10);
    private readonly NumField _nFull = new("Полный ход, отсчётов/с", 100, 32000, 50);
    private readonly NumField _nGameYRatio = new("Баланс Y/X игры", 0.25m, 4m, 0.05m, 2);
    private readonly NumField _nNoise = new("Порог шума, отсчётов", 0, 20, 1);
    private readonly FlatButton _btnDzRadial = new("Круг", ButtonKind.Primary) { Height = 30, Font = Theme.Small };
    private readonly FlatButton _btnDzAxial = new("Квадрат", ButtonKind.Secondary) { Height = 30, Font = Theme.Small };
    private readonly FlatButton _btnDzHybrid = new("Гибрид", ButtonKind.Secondary) { Height = 30, Font = Theme.Small };
    private readonly NumField _nGameDz = new("Старт X, %", 0, 90, 1);
    private readonly NumField _nGameDzY = new("Старт Y, %", 0, 90, 1);
    private readonly NumField _nGameDzSoft = new("Мягкий, %", 0, 25, 1);
    private readonly NumField _nMaxDeflection = new("Предел, %", 0, 100, 1);
    private readonly NumField _nNeutralMs = new("Возврат в центр, мс", 0, 250, 1);
    private readonly FlatButton _btnStart = new("Подключить", ButtonKind.Primary);
    private readonly FlatButton _btnToggle = new("Включить ввод", ButtonKind.Secondary);
    private readonly FlatButton _btnStop = new("Отключить", ButtonKind.Secondary);
    private readonly FlatButton _btnAssign = new("Назначить", ButtonKind.Primary);
    private readonly FlatButton _btnAddKey = new("+ Клавиша", ButtonKind.Secondary);
    private readonly FlatButton _btnClear = new("Очистить", ButtonKind.Secondary);
    private readonly FlatButton _btnSave = new("Сохранить", ButtonKind.Secondary);
    private readonly FlatButton _btnLoad = new("Загрузить", ButtonKind.Secondary);
    private readonly FlatButton _btnDefault = new("Сбросить", ButtonKind.Secondary);
    private readonly FlatButton _btnImport = new("Импорт", ButtonKind.Secondary);
    private readonly FlatButton _btnMappings = new("Назначения", ButtonKind.Ghost) { Name = "MappingsView" };
    private readonly FlatButton _btnMouse = new("Сенса", ButtonKind.Ghost) { Name = "MouseTuning" };
    private readonly FlatButton _btnTrace = new("Записать ввод · 20 с") { Name = "InputTrace" };
    private readonly Label _traceInfo = new() { Height = 46, Font = Theme.Small, ForeColor = Theme.Muted,
        Text = "Начало через 5 с. Вернитесь в игру и включите ввод клавишей F12." };
    private readonly StatusPill _pill = new();
    private readonly StatusPill _connection = new();
    private readonly TelemetryPanel _telemetry = new();
    private readonly Label _axes = new();
    private readonly StickMonitor _stick = new();
    private readonly MouseResponsePreview _overviewChart = new() { ShowModeToggle = true };
    private readonly MouseResponsePreview _response = new();
    private readonly MouseResponsePreview _curveResponse = new();
    private readonly ControllerSurface _surface = new();
    private readonly DialField _dialX = new("СЕНСА X", .1m, 20, .1m, 2);
    private readonly DialField _dialY = new("СЕНСА Y", .1m, 20, .1m, 2);
    private readonly DialField _dialWindow = new("ОКНО, МС", 8, 250, 1);
    private readonly DialField _dialLimit = new("ПРЕДЕЛ, %", 0, 100, 1);
    private readonly ToggleRow _overviewMouse = new("Мышь → стик");
    private readonly ToggleRow _overviewCursor = new("Фиксация курсора");
    private readonly ToggleRow _overviewRadial = new("Радиальная кривая");
    private readonly ToggleRow _overviewOneEuro = new("Фильтр One Euro");
    private readonly FlowLayoutPanel _overviewLayers = new();
    private Action<int>? _openLayerInMappings;
    private readonly System.Windows.Forms.Timer _ui = new();
    private bool _allowLiveUpdates = true;
    private bool _loadingFields;

    public KeysToGamepadTab(string configPath)
    {
        _configPath = configPath;
        string? loadError = null;
        try { _c = KbConfigLoader.Load(configPath); }
        catch (Exception ex)
        {
            loadError = ex.Message;
            _c = KbConfigLoader.Load(Path.Combine(Path.GetTempPath(), $"padsuite_no_such_{Guid.NewGuid():N}.ini"));
        }

        BackColor = Theme.Bg;
        BuildUi();
        BuildRows();
        RefreshList();
        LoadFields();
        RebuildLayerBar();
        UpdateLayerPanel();
        if (loadError is not null) SetStatus("Ошибка конфига — загружены умолчания", Theme.Danger);

        _ui.Interval = 100;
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

    public bool Capturing => _captureRow >= 0 || _captureActivation;

    internal int BindCount => _c.Binds.Count;

    internal int LayerCount => _c.Layers.Count;

    internal void SelectLayerForTest(int i) => SelectLayer(i);

    public void CaptureKey(int vk, bool isEscape)
    {
        if (_captureActivation)
        {
            _captureActivation = false;
            if (isEscape) { SetStatus("Назначение отменено", Theme.Faint); return; }
            if (vk > 0) SetActivation(vk);
            return;
        }
        if (_captureRow < 0) return;
        if (isEscape) { _captureRow = -1; _captureAppend = false; _surface.SetCapturing(Target.None); SetStatus("Назначение отменено", Theme.Faint); return; }
        if (vk <= 0) return;
        if (_captureAppend && _captureRow < TargetOrder.Length) AddOrToggleTargetSrc(TargetOrder[_captureRow], vk);
        else _rows[_captureRow].Set(vk);
        _captureRow = -1;
        _captureAppend = false;
        _surface.SetCapturing(Target.None);
        RefreshList();
        PushToEngine();
        SetStatus("Назначение изменено", Theme.Success);
    }

    public void CaptureMouse(MouseButtons button)
    {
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

        if (_captureActivation)
        {
            _captureActivation = false;
            SetActivation(Src.MouseL + code);
            return;
        }
        if (_captureRow < 0) return;
        if (_captureAppend && _captureRow < TargetOrder.Length) AddOrToggleTargetSrc(TargetOrder[_captureRow], Src.MouseL + code);
        else _rows[_captureRow].Set(Src.MouseL + code);
        _captureRow = -1;
        _captureAppend = false;
        _surface.SetCapturing(Target.None);
        RefreshList();
        PushToEngine();
        SetStatus("Назначение изменено", Theme.Success);
    }

    // ---- layer-aware row values ------------------------------------------

    private int GetTargetSrc(Target t)
    {
        if (CurLayer is { } L)
        {
            foreach (var b in L.Binds) if (b.Target == t) return b.Source;
            if (L.Cleared.Contains(t)) return Src.None;
        }
        foreach (var b in _c.Binds) if (b.Target == t) return b.Source;
        return Src.None;
    }

    private string DescribeTarget(Target t)
    {
        if (CurLayer is { } L)
        {
            var over = L.Binds.Where(b => b.Target == t).Select(b => KeyNames.Describe(b.Source)).Distinct().ToArray();
            if (over.Length > 0) return string.Join(" / ", over);
            if (L.Cleared.Contains(t)) return "-";
        }
        var baseSrcs = _c.Binds.Where(b => b.Target == t).Select(b => KeyNames.Describe(b.Source)).Distinct().ToArray();
        return baseSrcs.Length > 0 ? string.Join(" / ", baseSrcs) : "-";
    }

    private bool LayerClears(Target t) => CurLayer is { } L && L.Cleared.Contains(t)
                                          && !L.Binds.Any(b => b.Target == t);

    private void SetTargetSrc(Target t, int s)
    {
        if (CurLayer is { } L)
        {
            L.Binds.RemoveAll(b => b.Target == t);
            L.Cleared.RemoveAll(x => x == t);
            if (s != Src.None) L.Binds.Add(new KbBind(t, s));   // base stays inherited unless overridden
            KbConfigLoader.MarkConsumed(_c);
            return;
        }
        _c.Binds.RemoveAll(b => b.Target == t);
        if (s != Src.None) _c.Binds.Add(new KbBind(t, s));
        KbConfigLoader.MarkConsumed(_c);
    }

    private void AddOrToggleTargetSrc(Target t, int s)
    {
        if (s == Src.None) return;
        if (CurLayer is { } L)
        {
            L.Cleared.RemoveAll(x => x == t);
            if (!L.Binds.Any(b => b.Target == t))
            {
                foreach (var bb in _c.Binds)
                    if (bb.Target == t && !L.Binds.Any(x => x.Target == t && x.Source == bb.Source))
                        L.Binds.Add(bb);
            }
            if (L.Binds.RemoveAll(b => b.Target == t && b.Source == s) == 0)
                L.Binds.Add(new KbBind(t, s));
            KbConfigLoader.MarkConsumed(_c);
            return;
        }
        if (_c.Binds.RemoveAll(b => b.Target == t && b.Source == s) == 0)
            _c.Binds.Add(new KbBind(t, s));
        KbConfigLoader.MarkConsumed(_c);
    }

    private void ClearTarget(Target t)
    {
        if (CurLayer is { } L)
        {
            if (L.Binds.RemoveAll(b => b.Target == t) > 0) { KbConfigLoader.MarkConsumed(_c); return; }
            if (L.Cleared.RemoveAll(x => x == t) > 0) { KbConfigLoader.MarkConsumed(_c); return; }
            if (_c.Binds.Any(b => b.Target == t)) L.Cleared.Add(t);
            KbConfigLoader.MarkConsumed(_c);
            return;
        }
        _c.Binds.RemoveAll(b => b.Target == t);
        KbConfigLoader.MarkConsumed(_c);
    }

    private int GetLayerVar(Func<KbLayer, int?> get, int baseVal) =>
        CurLayer is { } L ? get(L) ?? baseVal : baseVal;

    private int GetStick(Func<KbConfig, int> get, Func<KbLayer, int?> lget) =>
        CurLayer is { } L ? lget(L) ?? get(_c) : get(_c);

    private void SetStick(Action<KbConfig, int> set, Action<KbLayer, int> lset, int v)
    {
        if (CurLayer is { } L) lset(L, v);
        else set(_c, v);
        KbConfigLoader.MarkConsumed(_c);
    }

    private void ClearStick(Action<KbConfig, int> set, Action<KbLayer, int?> lset)
    {
        if (CurLayer is { } L) lset(L, null);   // null = inherit base
        else set(_c, Src.None);
        KbConfigLoader.MarkConsumed(_c);
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, ColumnCount = 1, RowCount = 3 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        var profileButtons = ButtonRow(Theme.Bg, _btnSave, _btnLoad, _btnDefault, _btnImport);
        profileButtons.Dock = DockStyle.Fill;
        var controls = ButtonRow(Theme.Bg, _btnStart, _btnToggle, _btnStop);
        controls.Dock = DockStyle.Right;
        controls.Width = _btnStart.Width + _btnToggle.Width + _btnStop.Width + 24;
        var profileStatus = new Panel { Dock = DockStyle.Right, Width = 244, BackColor = Theme.Bg, Padding = new Padding(0, 3, 12, 0) };
        _pill.Dock = DockStyle.Top; _pill.Height = 32; _pill.BackColor = Theme.Bg; _pill.MatchButtonHeight = true;
        profileStatus.Controls.Add(_pill);
        bar.Controls.Add(profileButtons); bar.Controls.Add(profileStatus); bar.Controls.Add(controls);
        _btnStart.Click += (_, _) => Start();
        _btnToggle.Click += (_, _) => ToggleInput();
        _btnStop.Click += (_, _) => Stop();
        _btnSave.Click += (_, _) => SaveConfig();
        _btnLoad.Click += (_, _) => LoadConfig();
        _btnDefault.Click += (_, _) => UseDefaults();
        _btnImport.Click += (_, _) => ImportRewasd();
        _tip.SetToolTip(_btnImport, "Загрузить профиль из файла .rewasd");
        _pill.Set("Профиль загружен", Theme.Accent);

        // ---- body (Bento 3-column workspace on Overview, 2-column on detail views) ----
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, ColumnCount = 3, RowCount = 1 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 248));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));

        // Left rail: 2 balanced Bento cards filling 100% height (zero empty void!)
        var overviewLeft = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 2, 10, 0) };
        overviewLeft.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        overviewLeft.RowStyles.Add(new RowStyle(SizeType.Absolute, 254));
        overviewLeft.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var dialsCard = new Card("Чувствительность и ход") { Dock = DockStyle.Fill, Padding = new Padding(12, 36, 12, 8), Margin = new Padding(0, 0, 0, 10) };
        var dialsGrid = SettingsColumn("", "", SettingsRow(_dialX, _dialY), SettingsRow(_dialWindow, _dialLimit));
        dialsGrid.Dock = DockStyle.Top;
        dialsCard.Controls.Add(dialsGrid);

        var quickCard = new Card("Быстрое управление") { Dock = DockStyle.Fill, Padding = new Padding(14, 38, 14, 12), Margin = Padding.Empty };
        var quickToggles = SettingsColumn("", "", _overviewMouse, _overviewCursor, _overviewRadial, _overviewOneEuro);
        quickToggles.Dock = DockStyle.Top;
        var layersHeader = new Label { Text = "СЛОИ ПРОФИЛЯ", Dock = DockStyle.Top, Height = 26, BackColor = Theme.Card, Font = Theme.Micro, ForeColor = Theme.Faint, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(1, 0, 0, 4) };
        _overviewLayers.Dock = DockStyle.Fill;
        _overviewLayers.BackColor = Theme.Card;
        _overviewLayers.WrapContents = true;
        _overviewLayers.Padding = new Padding(0, 4, 0, 0);
        quickCard.Controls.Add(_overviewLayers);
        quickCard.Controls.Add(layersHeader);
        quickCard.Controls.Add(quickToggles);

        overviewLeft.Controls.Add(dialsCard, 0, 0);
        overviewLeft.Controls.Add(quickCard, 0, 1);

        var overviewButton = new FlatButton("Обзор", ButtonKind.Ghost) { Name = "OverviewSection" };

        // Center Bento stage on Overview: Controller surface (top) + Live shadcn Area Chart (bottom)
        var hero = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        hero.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        hero.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        hero.RowStyles.Add(new RowStyle(SizeType.Absolute, 218));

        var surfaceCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(0, 0, 0, 10) };
        surfaceCard.Controls.Add(_surface);

        var chartCard = new Card("Отклик и телеметрия") { Dock = DockStyle.Fill, Padding = new Padding(12, 34, 12, 10), Margin = Padding.Empty };
        _overviewChart.Dock = DockStyle.Fill;
        chartCard.Controls.Add(_overviewChart);

        hero.Controls.Add(surfaceCard, 0, 0);
        hero.Controls.Add(chartCard, 0, 1);
        hero.Resize += (_, _) =>
        {
            bool showChart = hero.Height >= 595;
            if (chartCard.Visible == showChart) return;
            chartCard.Visible = showChart;
            hero.RowStyles[1].Height = showChart ? 218 : 0;
            surfaceCard.Margin = showChart ? new Padding(0, 0, 0, 10) : Padding.Empty;
        };

        _surface.TargetPicked += target => {
            _captureRow = Array.IndexOf(TargetOrder, target);
            _captureAppend = false;
            if (_captureRow >= 0)
            {
                _surface.SetCapturing(target);
                SetStatus($"Назначение {target} · Esc — отмена", Theme.Accent);
            }
        };
        _dialX.ValueChanged += (_, _) => _nSX.Value = _dialX.Value;
        _dialY.ValueChanged += (_, _) => _nSY.Value = _dialY.Value;
        _dialWindow.ValueChanged += (_, _) => _nWindow.Value = _dialWindow.Value;
        _dialLimit.ValueChanged += (_, _) => _nMaxDeflection.Value = _dialLimit.Value;
        _overviewMouse.CheckedChanged += (_, _) => { if (_loadingFields) return; _c.MouseEnabled = _overviewMouse.Checked; PushToEngine(); };
        _overviewCursor.CheckedChanged += (_, _) => { if (_loadingFields) return; _c.LockCursor = _overviewCursor.Checked; PushToEngine(); };
        _overviewRadial.CheckedChanged += (_, _) => { if (_loadingFields) return; _rowRadial.Checked = _overviewRadial.Checked; };
        _overviewOneEuro.CheckedChanged += (_, _) => { if (_loadingFields) return; _rowOneEuro.Checked = _overviewOneEuro.Checked; };

        var listCard = new Panel { Name = "MappingsPanel", Dock = DockStyle.Fill, BackColor = Theme.Card };
        _list.Dock = DockStyle.Fill;
        _list.Columns.Add("Геймпад", 218);
        _list.Columns.Add("Клавиша или кнопка мыши", 240);
        _list.DoubleClick += (_, _) => BeginCapture();
        var listBtns = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Theme.Card };
        _btnAssign.SetBounds(0, 8, 136, 34);
        _btnAddKey.SetBounds(144, 8, 110, 34);
        _btnClear.SetBounds(262, 8, 100, 34);
        _btnAssign.Click += (_, _) => BeginCapture(append: false);
        _btnAddKey.Click += (_, _) => BeginCapture(append: true);
        _btnClear.Click += (_, _) => ClearSel();
        listBtns.Controls.Add(_btnAssign);
        listBtns.Controls.Add(_btnAddKey);
        listBtns.Controls.Add(_btnClear);

        // ---- shift layers ----
        _layerBar.Dock = DockStyle.Top; _layerBar.Height = 44; _layerBar.BackColor = Theme.Card;
        _layerBar.WrapContents = false; _layerBar.Padding = new Padding(0, 2, 0, 4);
        _layerPanel.Dock = DockStyle.Top; _layerPanel.Height = 88; _layerPanel.BackColor = Theme.Card;
        _layerPanel.WrapContents = true; _layerPanel.Visible = false; _layerPanel.Padding = new Padding(0, 2, 0, 6);
        _btnAct.Width = 188; _btnAct.Margin = new Padding(0, 2, 8, 4);
        _rowLatch.Width = 152; _rowLatch.Margin = new Padding(4, 2, 8, 4);
        _btnRename.Width = 124; _btnRename.Margin = new Padding(0, 2, 8, 4);
        _btnLayerSens.Margin = new Padding(0, 2, 8, 4);
        _btnLayerRecoil.Margin = new Padding(0, 2, 8, 4);
        _btnAct.Click += (_, _) => BeginLayerCapture();
        _btnRename.Click += (_, _) => RenameLayer();
        _btnLayerSens.Click += (_, _) => EditLayerSens();
        _btnLayerRecoil.Click += (_, _) => EditLayerRecoil();
        _rowLatch.CheckedChanged += (_, _) => {
            if (CurLayer is { } L) {
                L.Toggle = _rowLatch.Checked;
                KbConfigLoader.SyncLayerJumpsForLayer(_c, L);
                KbConfigLoader.MarkConsumed(_c);
                PushToEngine(); UpdateLayerPanel();
            }
        };
        _layerPanel.Controls.Add(_btnAct);
        _layerPanel.Controls.Add(_rowLatch);
        _layerPanel.Controls.Add(_btnRename);
        _layerPanel.Controls.Add(_btnLayerSens);
        _layerPanel.Controls.Add(_btnLayerRecoil);
        _layerPanel.SetFlowBreak(_rowLatch, true);

        listCard.Controls.Add(_list);
        listCard.Controls.Add(listBtns);
        listCard.Controls.Add(_layerPanel);
        listCard.Controls.Add(_layerBar);

        var editor = new Card("Редактор профиля") { Dock = DockStyle.Fill, Padding = new Padding(20, 44, 20, 16) };
        var opts = new DarkScrollPanel { Name = "MouseSettings", Dock = DockStyle.Fill, BackColor = Theme.Card, AutoScroll = true };
        var tuningViews = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card };
        var basic = TuningPage(
            SettingsColumn("Чувствительность", "Начните с X/Y и скорости полного хода.",
                SettingsRow(_nSX, _nSY), _nFull, _nGameYRatio,
                Hint("Включение мыши, фиксация курсора и быстрые фильтры — на вкладке «Обзор».\n\nБаланс Y/X подгоняет вертикаль под игру после радиальной кривой.", 78)),
            SettingsColumn("Предпросмотр отклика", "Базовый профиль · X / Y (наведите на график)", _response,
                Hint("Выше X/Y — быстрее поворот. Выше полный ход — ниже сенса.\n\nГрафик показывает выход стика при постоянной скорости мыши; задержка фильтров не учитывается.", 98)));
        var curves = TuningPage(
            SettingsColumn("Форма движения", "Радиальный режим сохраняет направление.",
                _rowImported, _rowRadial, _rowCustomCurve, _rowSmoothCurve, _nCurve,
                SettingsRow(_btnPresetLinear, _btnPresetStandard, _btnPresetDynamic, _btnPresetPrecise),
                SettingsRow(_nCurve10, _nCurve25, _nCurve40, _nCurve50),
                SettingsRow(_nCurve65, _nCurve75, _nCurve90)),
            SettingsColumn("Диапазон стика", "Форма и старт компенсируют мёртвую зону игры.",
                SettingsRow(_btnDzRadial, _btnDzAxial, _btnDzHybrid),
                SettingsRow(_nGameDz, _nGameDzY, _nGameDzSoft, _nMaxDeflection), _curveResponse,
                Hint("Круг — ровный вектор, Квадрат — убирает крестовую зону, Гибрид — компромисс. Мягкий % сглаживает вход в старт.", 64)));
        var advanced = TuningPage(
            SettingsColumn("Фильтрация", "Баланс плавности и задержки.", _rowOneEuro, SettingsRow(_nOneEuroMin, _nOneEuroBeta), _nWindow, SettingsRow(_nSmooth, _nTransition), SettingsRow(_nNeutralMs, _nFlickCarry), _nNoise, _rowSmartRecoil),
            SettingsColumn("Частота и движение", "Параметры цикла, слоёв и левого стика.", SettingsRow(_nTick, _nDead), _nLayerTransition,
                Hint("Окно 16–24 мс: быстрый отклик. Редкие отсчёты расширяют его до 250 мс.\n\nПлавность переходов 4–6 мс смягчает ступеньки между пакетами; 0 отключает её. Переход слоёв плавно меняет сенсу и кривую.\n\nОтклик 1 отключает сглаживание скорости; окно и плавность работают отдельно.", 172),
                _btnTrace, _traceInfo));
        _btnTrace.Click += (_, _) => {
            try {
                if (!_engine.Running) Start();
                if (!_engine.Running) return;
                _engine.StartInputTrace(Path.Combine(AppContext.BaseDirectory, "diagnostics"));
                UpdateLive();
            } catch (Exception error) { SetStatus(error.Message, Theme.Warn); }
        };
        var basicButton = _btnMouse;
        var curveButton = new FlatButton("Кривая", ButtonKind.Ghost) { Name = "CurveSection" };
        var advancedButton = new FlatButton("Фильтры", ButtonKind.Ghost) { Name = "FilterSection" };
        var tabs = new SegmentedDock { Location = new Point(0, 3) };
        tabs.AddTabs(overviewButton, _btnMappings, basicButton, curveButton, advancedButton);
        foreach (var page in new[] { basic, curves, advanced }) tuningViews.Controls.Add(page);

        void HighlightTab(FlatButton active) => tabs.SetActive(active);

        void SelectTuning(Panel selected, FlatButton button)
        {
            ShowMouseSettings(true, button);
            foreach (var page in new[] { basic, curves, advanced }) page.Visible = page == selected;
        }
        basicButton.Click += (_, _) => SelectTuning(basic, basicButton);
        curveButton.Click += (_, _) => SelectTuning(curves, curveButton);
        advancedButton.Click += (_, _) => SelectTuning(advanced, advancedButton);
        opts.Controls.Add(tuningViews);
        _rowRadial.CheckedChanged += (_, _) => {
            if (_loadingFields) return;
            _c.RadialMouseCurve = _rowRadial.Checked;
            UpdateDeadzoneShapeButtons();
            PushToEngine();
        };
        _rowImported.CheckedChanged += (_, _) => {
            if (_loadingFields) return;
            _c.UseImportedMouse = _rowImported.Checked;
            UpdateCurveFields();
            PushToEngine();
        };
        _rowOneEuro.CheckedChanged += (_, _) => {
            if (_loadingFields) return;
            _c.OneEuroFilter = _rowOneEuro.Checked;
            UpdateFilterFields();
            PushToEngine();
        };
        _nOneEuroMin.ValueChanged += (_, _) => { if (_loadingFields) return; _c.OneEuroMinCutoff = (float)_nOneEuroMin.Value; PushToEngine(); };
        _nOneEuroBeta.ValueChanged += (_, _) => { if (_loadingFields) return; _c.OneEuroBeta = (float)_nOneEuroBeta.Value; PushToEngine(); };
        _nWindow.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseVelocityWindowMs = (int)_nWindow.Value; PushToEngine(); };
        _nTick.ValueChanged += (_, _) => { if (_loadingFields) return; _c.TickMs = (int)_nTick.Value; PushToEngine(); };
        _nDead.ValueChanged += (_, _) => { if (_loadingFields) return; _c.LeftDeadzone = (int)_nDead.Value; PushToEngine(); };
        _nLayerTransition.ValueChanged += (_, _) => { if (_loadingFields) return; _c.LayerTransitionMs = (int)_nLayerTransition.Value; PushToEngine(); };
        _nSX.ValueChanged += (_, _) => { if (_loadingFields) return; _c.SensX = (float)_nSX.Value; PushToEngine(); };
        _nSY.ValueChanged += (_, _) => { if (_loadingFields) return; _c.SensY = (float)_nSY.Value; PushToEngine(); };
        _nCurve.ValueChanged += (_, _) => { if (_loadingFields) return; _c.Curve = (float)_nCurve.Value; PushToEngine(); };
        _rowCustomCurve.CheckedChanged += (_, _) =>
        {
            if (_loadingFields) return;
            _c.CustomMouseCurve = _rowCustomCurve.Checked;
            UpdateCurveFields();
            PushToEngine();
        };
        _rowSmoothCurve.CheckedChanged += (_, _) => { if (_loadingFields) return; _c.SmoothMouseCurve = _rowSmoothCurve.Checked; PushToEngine(); };
        _rowSmartRecoil.CheckedChanged += (_, _) => { if (_loadingFields) return; _c.SmartRecoilBlend = _rowSmartRecoil.Checked; PushToEngine(); };
        _btnPresetLinear.Click += (_, _) => ApplyCurvePreset(10, 25, 40, 50, 65, 75, 90);
        _btnPresetStandard.Click += (_, _) => ApplyCurvePreset(28, 47, 60, 68, 79, 85, 94);
        _btnPresetDynamic.Click += (_, _) => ApplyCurvePreset(14, 30, 48, 60, 76, 85, 94);
        _btnPresetPrecise.Click += (_, _) => ApplyCurvePreset(4, 13, 26, 37, 54, 66, 86);
        _btnQuickLinear.Click += (_, _) => ApplyCurvePreset(10, 25, 40, 50, 65, 75, 90);
        _btnQuickStandard.Click += (_, _) => ApplyCurvePreset(28, 47, 60, 68, 79, 85, 94);
        _btnQuickDynamic.Click += (_, _) => ApplyCurvePreset(14, 30, 48, 60, 76, 85, 94);
        _btnQuickPrecise.Click += (_, _) => ApplyCurvePreset(4, 13, 26, 37, 54, 66, 86);
        _nCurve10.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseCurve10 = (int)_nCurve10.Value; PushToEngine(); };
        _nCurve25.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseCurve25 = (int)_nCurve25.Value; SyncOptionalCurvePreview(); PushToEngine(); };
        _nCurve40.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseCurve40 = (int)_nCurve40.Value; PushToEngine(); };
        _nCurve50.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseCurve50 = (int)_nCurve50.Value; SyncOptionalCurvePreview(); PushToEngine(); };
        _nCurve65.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseCurve65 = (int)_nCurve65.Value; PushToEngine(); };
        _nCurve75.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseCurve75 = (int)_nCurve75.Value; SyncOptionalCurvePreview(); PushToEngine(); };
        _nCurve90.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseCurve90 = (int)_nCurve90.Value; PushToEngine(); };
        _nSmooth.ValueChanged += (_, _) => { if (_loadingFields) return; _c.Smooth = (float)_nSmooth.Value; PushToEngine(); };
        _nTransition.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseTransitionMs = (int)_nTransition.Value; PushToEngine(); };
        _nFlickCarry.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseFlickCarryMs = (int)_nFlickCarry.Value; PushToEngine(); };
        _nFull.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseFullPps = (int)_nFull.Value; PushToEngine(); };
        _nGameYRatio.ValueChanged += (_, _) => { if (_loadingFields) return; _c.GameYRatio = (float)_nGameYRatio.Value; PushToEngine(); };
        _nNoise.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseNoisePx = (int)_nNoise.Value; PushToEngine(); };
        _btnDzRadial.Click += (_, _) => { _c.GameDeadzoneShape = DeadzoneShape.Radial; UpdateDeadzoneShapeButtons(); PushToEngine(); };
        _btnDzAxial.Click += (_, _) => { _c.GameDeadzoneShape = DeadzoneShape.Axial; UpdateDeadzoneShapeButtons(); PushToEngine(); };
        _btnDzHybrid.Click += (_, _) => { _c.GameDeadzoneShape = DeadzoneShape.Hybrid; UpdateDeadzoneShapeButtons(); PushToEngine(); };
        _nGameDz.ValueChanged += (_, _) => {
            if (_loadingFields) return;
            _c.GameDeadzone = (float)_nGameDz.Value / 100f;
            if (_c.GameDeadzoneY is null)
            {
                _loadingFields = true;
                try { _nGameDzY.Value = _nGameDz.Value; }
                finally { _loadingFields = false; }
            }
            PushToEngine();
        };
        _nGameDzY.ValueChanged += (_, _) => {
            if (_loadingFields) return;
            float y = (float)_nGameDzY.Value / 100f;
            _c.GameDeadzoneY = MathF.Abs(y - _c.GameDeadzone) < 0.0005f ? null : y;
            PushToEngine();
        };
        _nGameDzSoft.ValueChanged += (_, _) => { if (_loadingFields) return; _c.GameDeadzoneSoft = (float)_nGameDzSoft.Value / 100f; PushToEngine(); };
        _nMaxDeflection.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseMaxDeflection = (int)_nMaxDeflection.Value; PushToEngine(); };
        _nNeutralMs.ValueChanged += (_, _) => { if (_loadingFields) return; _c.MouseNeutralMs = (int)_nNeutralMs.Value; PushToEngine(); };
        _tip.SetToolTip(_rowSmoothCurve, "Проводит гладкий монотонный сплайн (PCHIP) через точки кривой вместо ломаной с изломами.");
        _tip.SetToolTip(_nGameDzSoft, "Плавный вход в стартовую мёртвую зону игры до указанного % скорости мыши; 0 — мгновенный шаг.");
        _tip.SetToolTip(_nGameYRatio, "Масштаб вертикали после радиальной кривой: >1 ускоряет вертикальный ход стика, сохраняя круглые диагонали.");
        _tip.SetToolTip(_rowSmartRecoil, "В ADS при ручном ведении вниз не складывает анти-отдачу с движением мыши, а берёт максимум из двух.");
        _tip.SetToolTip(_nFlickCarry, "Сохраняет избыток скорости коротких резких фликов до указанного лимита (мс) и сразу сбрасывается при развороте. 0 — выключено.");
        _tip.SetToolTip(_nLayerTransition, "Глобальное время (мс) плавного перехода сенсы, кривой и предела при смене слоя. 0 — мгновенно; у слоя можно задать своё.");
        _tip.SetToolTip(_btnPresetLinear, "Прямая 1:1 кривая: 10 / 25 / 40 / 50 / 65 / 75 / 90");
        _tip.SetToolTip(_btnPresetStandard, "Компенсация кривой Standard в COD/Warzone: выше отзывчивость в начале хода");
        _tip.SetToolTip(_btnPresetDynamic, "Компенсация S-кривой Dynamic в Warzone для ровной скорости доводки");
        _tip.SetToolTip(_btnPresetPrecise, "Точный режим: мягче у центра, быстрее к краю стика");
        _tip.SetToolTip(_btnDzRadial, "Круглая (радиальная) компенсация: сохраняет равномерный вектор во всех направлениях");
        _tip.SetToolTip(_btnDzAxial, "Квадратная (аксиальная) компенсация: убирает крестовую мёртвую зону по X и Y отдельно");
        _tip.SetToolTip(_btnDzHybrid, "Гибридная компенсация: среднее между кругом и квадратом");
        _tip.SetToolTip(_nGameDz, "Начальное отклонение по горизонтали (X) при движении мыши, в процентах");
        _tip.SetToolTip(_nGameDzY, "Начальное отклонение по вертикали (Y) в процентах; удобно, если в игре вертикальная зона шире");
        _tip.SetToolTip(_nMaxDeflection, "Максимальное отклонение правого стика от движения мыши, в процентах");
        _tip.SetToolTip(_overviewCursor, "Фиксирует курсор, пока PadSuite получает движение через Raw Input");
        _tip.SetToolTip(_nWindow, "Меньше — быстрее отклик и остановка; больше — ровнее медленное движение. При редких отсчётах окно растёт автоматически до 250 мс. Возврат в центр ограничен этим окном.");
        _tip.SetToolTip(_rowRadial, "Кривая, старт и предел применяются к длине вектора. Направление после множителей X/Y сохраняется. Кривые из reWASD остаются поосевыми.");
        _tip.SetToolTip(_rowImported, "Использовать кривые, масштаб, шум и сглаживание импортированного активного слоя или базового профиля. Отключите для ручной настройки кривой.");
        _tip.SetToolTip(_nFull, "Скорость после множителей X/Y, достигающая полного входа кривой. Больше значение — ниже сенса. Это отсчёты сенсора, а не экранные пиксели; результат зависит от DPI мыши.");
        _tip.SetToolTip(_rowOneEuro, "Адаптивный режим под 800 DPI: плавный на медленной микродоводке и мгновенный на фликах и остановке.");
        _tip.SetToolTip(_nOneEuroMin, "Нижняя частота среза (Гц) при медленном движении: меньше — плавнее доводка.");
        _tip.SetToolTip(_nOneEuroBeta, "Рост резкости с ростом скорости: больше — быстрее отклик на фликах.");
        _tip.SetToolTip(_nNoise, "0 или 1 — выключено; значения от 2 отсекают мелкие сдвиги меньше порога.");
        _tip.SetToolTip(_nSmooth, "1 отключает дополнительное сглаживание; окно скорости продолжает работать. Значение задаёт отклик за 16 мс независимо от частоты обновления.");
        var tabsHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(0, 2, 0, 4) };
        tabsHost.Controls.Add(tabs);

        // Center stage wrapper: hosts either the Bento Overview (hero) OR the single detail Card (editor)
        var centerHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Margin = new Padding(0, 2, 0, 0) };
        var detailView = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card };
        detailView.Controls.Add(opts);
        detailView.Controls.Add(listCard);
        editor.Controls.Add(detailView);
        editor.Dock = DockStyle.Fill;
        centerHost.Controls.Add(hero);
        centerHost.Controls.Add(editor);

        _btnMappings.Click += (_, _) => ShowMouseSettings(false);
        overviewButton.Click += (_, _) => ShowOverview();
        _openLayerInMappings = idx => { SelectLayer(idx); ShowMouseSettings(false); };
        ShowOverview();

        var liveCard = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, ColumnCount = 1, RowCount = 3, Margin = new Padding(10, 2, 0, 0) };
        liveCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        liveCard.RowStyles.Add(new RowStyle(SizeType.Absolute, 174));
        liveCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        liveCard.RowStyles.Add(new RowStyle(SizeType.Absolute, 128));
        var statusCard = new Card("Телеметрия") { Dock = DockStyle.Fill, Padding = new Padding(14, 38, 14, 10), Margin = new Padding(0, 0, 0, 10) };
        var statusContent = SettingsColumn("", "", _connection, _telemetry);
        statusContent.Dock = DockStyle.Top; statusCard.Controls.Add(statusContent);
        var signalCard = new Card("Правый стик") { Dock = DockStyle.Fill, Padding = new Padding(14, 38, 14, 8), Margin = new Padding(0, 0, 0, 10) };
        _stick.Dock = DockStyle.Fill;
        _axes.Dock = DockStyle.Bottom; _axes.Height = 22;
        signalCard.Controls.Add(_stick); signalCard.Controls.Add(_axes);
        var presetsCard = new Card("Быстрые пресеты") { Dock = DockStyle.Fill, Padding = new Padding(12, 36, 12, 10), Margin = Padding.Empty };
        var presetsGrid = SettingsColumn("", "", SettingsRow(_btnQuickLinear, _btnQuickStandard), SettingsRow(_btnQuickDynamic, _btnQuickPrecise));
        presetsGrid.Dock = DockStyle.Top;
        presetsCard.Controls.Add(presetsGrid);
        liveCard.Controls.Add(statusCard, 0, 0); liveCard.Controls.Add(signalCard, 0, 1); liveCard.Controls.Add(presetsCard, 0, 2);
        _axes.TextAlign = ContentAlignment.MiddleCenter;
        _axes.Font = Theme.MonoSmall;
        _axes.ForeColor = Theme.Muted;
        _axes.BackColor = Theme.Card;
        body.Controls.Add(overviewLeft, 0, 0);
        body.Controls.Add(centerHost, 1, 0);
        body.Controls.Add(liveCard, 2, 0);

        root.Controls.Add(bar, 0, 0);
        root.Controls.Add(tabsHost, 0, 1);
        root.Controls.Add(body, 0, 2);
        Controls.Add(root);
        UpdateLive();

        void ShowOverview()
        {
            if (Capturing) CaptureKey(0, true);
            if (_editLayer != -1) SelectLayer(-1);
            hero.Visible = true;
            editor.Visible = false;
            opts.Visible = listCard.Visible = false;
            overviewLeft.Visible = true;
            body.ColumnStyles[0].Width = 248;
            HighlightTab(overviewButton);
        }
        void ShowMouseSettings(bool show, FlatButton? activeTab = null)
        {
            if (Capturing) CaptureKey(0, true);
            hero.Visible = false;
            editor.Visible = true;
            overviewLeft.Visible = false;
            body.ColumnStyles[0].Width = 0;
            editor.Title = show ? "Параметры движения" : "Назначения и слои";
            editor.Padding = new Padding(20, 42, 20, 14);
            listCard.Visible = !show;
            opts.Visible = show;
            HighlightTab(activeTab ?? (show ? basicButton : _btnMappings));
        }
    }

    private static FlowLayoutPanel ButtonRow(Color bg, params FlatButton[] buttons)
    {
        var row = new FlowLayoutPanel { BackColor = bg, WrapContents = false };
        foreach (var button in buttons)
        {
            button.BackColor = bg;
            button.Width = Math.Max(92, TextRenderer.MeasureText(button.Text, button.Font).Width + 26);
            button.Margin = new Padding(0, 3, 8, 0);
            row.Controls.Add(button);
        }
        return row;
    }

    private static Label Hint(string text, int height) => new() {
        Text = text, Height = height, Font = Theme.Small, ForeColor = Theme.Muted,
        Padding = new Padding(2, 4, 8, 0)
    };

    private static Panel TuningPage(params Control[] columns)
    {
        var page = new DarkScrollPanel { Dock = DockStyle.Fill, BackColor = Theme.Card, AutoScroll = true };
        var row = SettingsRow(columns);
        row.Dock = DockStyle.Top;
        page.Controls.Add(row);
        bool? stacked = null;
        page.Resize += (_, _) => {
            bool narrow = page.ClientSize.Width < 580;
            if (stacked == narrow) return;
            stacked = narrow;
            row.SuspendLayout();
            row.ColumnStyles.Clear(); row.RowStyles.Clear();
            row.ColumnCount = narrow ? 1 : columns.Length;
            row.RowCount = narrow ? columns.Length : 1;
            for (int i = 0; i < row.ColumnCount; i++) row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / row.ColumnCount));
            for (int i = 0; i < columns.Length; i++) {
                row.SetCellPosition(columns[i], new TableLayoutPanelCellPosition(narrow ? 0 : i, narrow ? i : 0));
                if (narrow) row.RowStyles.Add(new RowStyle(SizeType.Absolute, columns[i].Height + 14));
            }
            row.Height = narrow ? columns.Sum(c => c.Height + 14) : columns.Max(c => c.Height) + 4;
            row.ResumeLayout();
        };
        return page;
    }

    private static TableLayoutPanel SettingsRow(params Control[] controls)
    {
        var row = new TableLayoutPanel { ColumnCount = controls.Length, RowCount = 1,
            BackColor = Theme.Card, Height = controls.Max(c => c.Height) + 4 };
        for (int i = 0; i < controls.Length; i++)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 1f));
            controls[i].Dock = controls[i] is TableLayoutPanel ? DockStyle.Top : DockStyle.Fill;
            controls[i].Margin = new Padding(i == 0 ? 0 : 4, 1, i == controls.Length - 1 ? 0 : 4, 1);
            row.Controls.Add(controls[i], i, 0);
        }
        return row;
    }

    private static TableLayoutPanel SettingsColumn(string title, string hint, params Control[] controls)
    {
        var column = new TableLayoutPanel { ColumnCount = 1, RowCount = 0, BackColor = Theme.Card, Height = 0, Padding = new Padding(0, 0, 8, 0) };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        if (title.Length > 0)
        {
            Add(new Label { Text = title, Font = Theme.H2, ForeColor = Theme.Text, Height = 20 });
            Add(new Label { Text = hint, Font = Theme.Small, ForeColor = Theme.Muted, Height = 30 });
        }
        foreach (var control in controls) Add(control);
        return column;

        void Add(Control control)
        {
            int height = control.Height + 4;
            column.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            int index = column.RowCount++;
            control.Dock = DockStyle.Fill;
            if (control is Label label && label.Font == Control.DefaultFont)
            {
                label.Font = Theme.Body;
                label.ForeColor = Theme.Muted;
            }
            column.Controls.Add(control, 0, index);
            column.Height += height;
        }
    }

    private void BuildRows()
    {
        _rows.Clear();

        foreach (var t in TargetOrder)
        {
            var tt = t;
            _rows.Add(new Row
            {
                Label = tt.ToString(),
                Get = () => GetTargetSrc(tt),
                DescribeText = () => DescribeTarget(tt),
                Set = s => SetTargetSrc(tt, s),
                Clear = () => ClearTarget(tt),
                Note = () => LayerClears(tt) ? "(отключено в слое)" : null,
            });
        }

        AddStick("Левый стик ↑", c => c.LUp, (c, v) => c.LUp = v, l => l.LUp, (l, v) => l.LUp = v, (l, v) => l.LUp = v);
        AddStick("Левый стик ↓", c => c.LDown, (c, v) => c.LDown = v, l => l.LDown, (l, v) => l.LDown = v, (l, v) => l.LDown = v);
        AddStick("Левый стик ←", c => c.LLeft, (c, v) => c.LLeft = v, l => l.LLeft, (l, v) => l.LLeft = v, (l, v) => l.LLeft = v);
        AddStick("Левый стик →", c => c.LRight, (c, v) => c.LRight = v, l => l.LRight, (l, v) => l.LRight = v, (l, v) => l.LRight = v);
        AddStick("Ходьба вполскорости", c => c.WalkKey, (c, v) => c.WalkKey = v, l => l.WalkKey, (l, v) => l.WalkKey = v, (l, v) => l.WalkKey = v);
        AddStick("Правый стик ↑", c => c.RUp, (c, v) => c.RUp = v, l => l.RUp, (l, v) => l.RUp = v, (l, v) => l.RUp = v);
        AddStick("Правый стик ↓", c => c.RDown, (c, v) => c.RDown = v, l => l.RDown, (l, v) => l.RDown = v, (l, v) => l.RDown = v);
        AddStick("Правый стик ←", c => c.RLeft, (c, v) => c.RLeft = v, l => l.RLeft, (l, v) => l.RLeft = v, (l, v) => l.RLeft = v);
        AddStick("Правый стик →", c => c.RRight, (c, v) => c.RRight = v, l => l.RRight, (l, v) => l.RRight = v, (l, v) => l.RRight = v);
        AddStick("Клавиша для наведения", c => c.MouseAimKey, (c, v) => c.MouseAimKey = v, l => l.MouseAimKey, (l, v) => l.MouseAimKey = v, (l, v) => l.MouseAimKey = v);
        AddStick("Пауза и включение", c => c.ToggleKey, (c, v) => c.ToggleKey = v, l => l.ToggleKey, (l, v) => l.ToggleKey = v, (l, v) => l.ToggleKey = v);

        void AddStick(string label, Func<KbConfig, int> get, Action<KbConfig, int> set,
                      Func<KbLayer, int?> lget, Action<KbLayer, int> lset, Action<KbLayer, int?> lclear)
        {
            _rows.Add(new Row
            {
                Label = label,
                Get = () => GetStick(get, lget),
                Set = v => SetStick(set, lset, v),
                Clear = () => ClearStick(set, lclear),
            });
        }
    }

    private void LoadFields()
    {
        _loadingFields = true;
        try
        {
            _overviewMouse.Checked = _c.MouseEnabled;
            _overviewCursor.Checked = _c.LockCursor;
            _rowRadial.Checked = _overviewRadial.Checked = _c.RadialMouseCurve;
            _rowImported.Checked = _c.UseImportedMouse;
            _rowOneEuro.Checked = _overviewOneEuro.Checked = _c.OneEuroFilter;
            _nOneEuroMin.Value = ClampF((decimal)_c.OneEuroMinCutoff, _nOneEuroMin);
            _nOneEuroBeta.Value = ClampF((decimal)_c.OneEuroBeta, _nOneEuroBeta);
            _nWindow.Value = _c.MouseVelocityWindowMs;
            UpdateFilterFields();
            _nTick.Value = (decimal)_c.TickMs;
            _nDead.Value = (decimal)_c.LeftDeadzone;
            _nLayerTransition.Value = Math.Clamp(_c.LayerTransitionMs, 0, 400);
            _nSX.Value = ClampF((decimal)_c.SensX, _nSX);
            _nSY.Value = ClampF((decimal)_c.SensY, _nSY);
            _nCurve.Value = ClampF((decimal)_c.Curve, _nCurve);
            _rowCustomCurve.Checked = _c.CustomMouseCurve;
            _rowSmoothCurve.Checked = _c.SmoothMouseCurve;
            _rowSmartRecoil.Checked = _c.SmartRecoilBlend;
            _nCurve25.Value = _c.MouseCurve25;
            _nCurve50.Value = _c.MouseCurve50;
            _nCurve75.Value = _c.MouseCurve75;
            SyncOptionalCurvePreview();
            UpdateCurveFields();
            _nSmooth.Value = ClampF((decimal)_c.Smooth, _nSmooth);
            _nTransition.Value = _c.MouseTransitionMs;
            _nFlickCarry.Value = _c.MouseFlickCarryMs;
            _nFull.Value = ClampF((decimal)_c.MouseFullPps, _nFull);
            _nGameYRatio.Value = ClampF((decimal)_c.GameYRatio, _nGameYRatio);
            _nNoise.Value = (decimal)_c.MouseNoisePx;
            _nGameDz.Value = (decimal)Math.Round(_c.GameDeadzone * 100f);
            _nGameDzY.Value = (decimal)Math.Round((_c.GameDeadzoneY ?? _c.GameDeadzone) * 100f);
            _nGameDzSoft.Value = ClampF((decimal)Math.Round(_c.GameDeadzoneSoft * 100f), _nGameDzSoft);
            _nMaxDeflection.Value = _c.MouseMaxDeflection;
            _nNeutralMs.Value = _c.MouseNeutralMs;
            UpdateDeadzoneShapeButtons();
            UpdatePreviews();
        }
        finally { _loadingFields = false; }
    }

    private void SyncOptionalCurvePreview()
    {
        bool prev = _loadingFields;
        _loadingFields = true;
        try
        {
            _nCurve10.Value = _c.MouseCurve10 ?? Math.Clamp((int)Math.Round(_c.MouseCurve25 * 0.4f), 0, 100);
            _nCurve40.Value = _c.MouseCurve40 ?? Math.Clamp((int)Math.Round(_c.MouseCurve25 + (_c.MouseCurve50 - _c.MouseCurve25) * 0.6f), 0, 100);
            _nCurve65.Value = _c.MouseCurve65 ?? Math.Clamp((int)Math.Round(_c.MouseCurve50 + (_c.MouseCurve75 - _c.MouseCurve50) * 0.6f), 0, 100);
            _nCurve90.Value = _c.MouseCurve90 ?? Math.Clamp((int)Math.Round(_c.MouseCurve75 + (100 - _c.MouseCurve75) * 0.6f), 0, 100);
        }
        finally { _loadingFields = prev; }
    }

    private void ApplyCurvePreset(int p10, int p25, int p40, int p50, int p65, int p75, int p90)
    {
        _c.CustomMouseCurve = true;
        _c.MouseCurve10 = p10; _c.MouseCurve25 = p25; _c.MouseCurve40 = p40; _c.MouseCurve50 = p50;
        _c.MouseCurve65 = p65; _c.MouseCurve75 = p75; _c.MouseCurve90 = p90;
        _loadingFields = true;
        try
        {
            _rowCustomCurve.Checked = true;
            _nCurve10.Value = p10; _nCurve25.Value = p25; _nCurve40.Value = p40; _nCurve50.Value = p50;
            _nCurve65.Value = p65; _nCurve75.Value = p75; _nCurve90.Value = p90;
        }
        finally { _loadingFields = false; }
        UpdateCurveFields();
        PushToEngine();
    }

    private void UpdateDeadzoneShapeButtons()
    {
        bool imported = _rowImported.Checked && (_c.ImportedMouse is not null || _c.Layers.Any(l => l.ImportedMouse is not null));
        bool enabled = !imported && _rowRadial.Checked;
        _btnDzRadial.Kind = _c.GameDeadzoneShape == DeadzoneShape.Radial ? ButtonKind.Primary : ButtonKind.Secondary;
        _btnDzAxial.Kind = _c.GameDeadzoneShape == DeadzoneShape.Axial ? ButtonKind.Primary : ButtonKind.Secondary;
        _btnDzHybrid.Kind = _c.GameDeadzoneShape == DeadzoneShape.Hybrid ? ButtonKind.Primary : ButtonKind.Secondary;
        _btnDzRadial.Enabled = _btnDzAxial.Enabled = _btnDzHybrid.Enabled = enabled;
        _btnDzRadial.Invalidate(); _btnDzAxial.Invalidate(); _btnDzHybrid.Invalidate();
    }

    private void UpdateCurveFields()
    {
        bool imported = _rowImported.Checked && (_c.ImportedMouse is not null || _c.Layers.Any(l => l.ImportedMouse is not null));
        bool custom = _rowCustomCurve.Checked;
        _rowRadial.Enabled = _overviewRadial.Enabled = _rowCustomCurve.Enabled = !imported;
        _rowSmoothCurve.Enabled = !imported && custom;
        _nCurve.Enabled = !imported && !custom;
        _btnPresetLinear.Enabled = _btnPresetStandard.Enabled = _btnPresetDynamic.Enabled = _btnPresetPrecise.Enabled = !imported;
        _btnQuickLinear.Enabled = _btnQuickStandard.Enabled = _btnQuickDynamic.Enabled = _btnQuickPrecise.Enabled = !imported;
        _nCurve10.Enabled = _nCurve25.Enabled = _nCurve40.Enabled = _nCurve50.Enabled =
            _nCurve65.Enabled = _nCurve75.Enabled = _nCurve90.Enabled = !imported && custom;
        UpdateDeadzoneShapeButtons();
    }

    private void UpdateFilterFields()
    {
        bool oe = _rowOneEuro.Checked;
        _nOneEuroMin.Enabled = _nOneEuroBeta.Enabled = oe;
        _nWindow.Enabled = _dialWindow.Enabled = !oe;
    }

    private static decimal ClampF(decimal v, NumField n) => Math.Min(n.Maximum, Math.Max(n.Minimum, v));

    private void RefreshList()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        for (int i = 0; i < _rows.Count; i++)
        {
            var it = new ListViewItem(_rows[i].Label) { Tag = i };
            string desc = _rows[i].DescribeText?.Invoke() ?? KeyNames.Describe(_rows[i].Get());
            if (_rows[i].Note?.Invoke() is string note) desc += "  " + note;
            it.SubItems.Add(desc);
            _list.Items.Add(it);
        }
        _list.EndUpdate();
    }

    private void BeginCapture(bool append = false)
    {
        if (_list.SelectedItems.Count == 0) { SetStatus("Сначала выберите строку", Theme.Warn); return; }
        int row = (int)_list.SelectedItems[0].Tag!;
        if (append && row >= TargetOrder.Length)
        {
            SetStatus("Доп. клавиша доступна только для кнопок геймпада", Theme.Warn);
            return;
        }
        _captureRow = row;
        _captureAppend = append;
        SetStatus(append ? "Нажмите доп. клавишу или кнопку мыши" : "Нажмите клавишу или кнопку мыши", Theme.Accent);
    }

    // ---- shift layer actions ---------------------------------------------

    private void RebuildLayerBar()
    {
        _layerBar.SuspendLayout();
        _layerBar.Controls.Clear();

        static int FitWidth(string text, int min) => Math.Max(min, TextRenderer.MeasureText(text, Theme.BodyBold).Width + 24);

        var baseBtn = new FlatButton("Основной", _editLayer == -1 ? ButtonKind.Primary : ButtonKind.Secondary)
        { Width = FitWidth("Основной", 92), Margin = new Padding(0, 2, 6, 0) };
        baseBtn.Click += (_, _) => SelectLayer(-1);
        _layerBar.Controls.Add(baseBtn);

        for (int i = 0; i < _c.Layers.Count; i++)
        {
            int idx = i;
            var b = new FlatButton(_c.Layers[i].Name, _editLayer == i ? ButtonKind.Primary : ButtonKind.Secondary)
            { Width = FitWidth(_c.Layers[i].Name, 76), Margin = new Padding(0, 2, 6, 0) };
            b.Click += (_, _) => SelectLayer(idx);
            _layerBar.Controls.Add(b);
        }

        var add = new FlatButton("+ Слой", ButtonKind.Secondary) { Width = 88, Margin = new Padding(8, 2, 6, 0) };
        add.Click += (_, _) => AddLayer();
        _layerBar.Controls.Add(add);

        if (_editLayer >= 0)
        {
            var del = new FlatButton("− Слой", ButtonKind.Danger) { Width = 88, Margin = new Padding(0, 2, 4, 0) };
            del.Click += (_, _) => DeleteLayer();
            _layerBar.Controls.Add(del);
        }

        _layerBar.ResumeLayout();
        RebuildOverviewLayers();
    }

    private void RebuildOverviewLayers()
    {
        _overviewLayers.SuspendLayout();
        _overviewLayers.Controls.Clear();

        void AddChip(string text, int layerIndex, bool highlight)
        {
            var chip = new FlatButton(text, highlight ? ButtonKind.Primary : ButtonKind.Secondary)
            {
                Height = 26,
                Font = Theme.Small,
                Radius = 6,
                Width = Math.Max(64, TextRenderer.MeasureText(text, Theme.Small).Width + 20),
                Margin = new Padding(0, 0, 6, 6),
                BackColor = Theme.Card,
            };
            chip.Click += (_, _) => _openLayerInMappings?.Invoke(layerIndex);
            _overviewLayers.Controls.Add(chip);
        }

        AddChip("Основной", -1, _c.Layers.Count == 0);
        for (int i = 0; i < _c.Layers.Count; i++)
            AddChip(_c.Layers[i].Name, i, false);

        _overviewLayers.ResumeLayout();
    }

    private void SelectLayer(int i)
    {
        _editLayer = i;
        RebuildLayerBar();
        UpdateLayerPanel();
        BuildRows();
        RefreshList();
    }

    private void AddLayer()
    {
        int n = 1; string name;
        do { name = "Layer " + n++; } while (_c.Layers.Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        _c.Layers.Add(new KbLayer { Name = name });
        _editLayer = _c.Layers.Count - 1;
        RebuildLayerBar(); UpdateLayerPanel(); BuildRows(); RefreshList(); PushToEngine();
        SetStatus("Выберите клавишу для слоя", Theme.Success);
    }

    private void DeleteLayer()
    {
        if (CurLayer is not { } layer) return;
        if (layer.ImportId != 0)
            _c.LayerJumps.RemoveAll(j => j.From == layer.ImportId || j.To == layer.ImportId);
        _c.Layers.RemoveAt(_editLayer);
        _editLayer = -1;
        KbConfigLoader.MarkConsumed(_c);
        RebuildLayerBar(); UpdateLayerPanel(); BuildRows(); RefreshList(); PushToEngine();
        SetStatus("Слой удалён", Theme.Faint);
    }

    private void RenameLayer()
    {
        if (CurLayer is null) return;
        if (Prompt.Show(this, "Переименовать слой", "Название", CurLayer.Name, out string name))
        {
            name = name.Replace("[", "").Replace("]", "").Replace("\r", "").Replace("\n", "").Trim();
            if (name.Length == 0) { SetStatus("Некорректное имя слоя", Theme.Warn); return; }
            for (int i = 0; i < _c.Layers.Count; i++)
            {
                if (i != _editLayer && _c.Layers[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    SetStatus("Слой с таким именем уже есть", Theme.Warn);
                    return;
                }
            }
            CurLayer.Name = name;
            RebuildLayerBar(); UpdateLayerPanel();
            PushToEngine();
        }
    }

    private void BeginLayerCapture()
    {
        if (CurLayer is null) return;
        _captureActivation = true; _captureRow = -1;
        SetStatus("Нажмите клавишу для слоя", Theme.Accent);
    }

    private void SetActivation(int src)
    {
        if (CurLayer is not { } L) return;
        if (!L.Activate.Remove(src)) L.Activate.Add(src);
        KbConfigLoader.SyncLayerJumpsForLayer(_c, L);
        KbConfigLoader.MarkConsumed(_c);
        UpdateLayerPanel(); PushToEngine();
        SetStatus("Клавиша слоя обновлена", Theme.Success);
    }

    private void UpdateLayerPanel()
    {
        var L = CurLayer;
        _layerPanel.Visible = L is not null;
        if (L is null) return;
        _rowLatch.Checked = L.Toggle;
        string acts = L.Activate.Count == 0 ? "не задана" : string.Join(", ", L.Activate.Select(KeyNames.Describe));
        _btnAct.Text = "Активация · " + acts;
        _tip.SetToolTip(_btnAct, "Нажмите клавишу или кнопку мыши, чтобы добавить или убрать её");
        bool hasSens = L.SensX is not null || L.SensY is not null || L.Curve is not null
            || L.GameYRatio is not null || L.MaxDeflection is not null || L.TransitionMs is not null;
        string sensPart = hasSens ? $"{(L.SensX ?? _c.SensX):0.##}/{(L.SensY ?? _c.SensY):0.##}" : "база";
        _btnLayerSens.Text = $"Сенса · {sensPart}";
        _btnLayerRecoil.Text = $"Отдача ЛКМ · {RecoilPercent(L):0.##}%";
    }

    private static decimal RecoilPercent(KbLayer layer) =>
        -100m * layer.RightStickOffsets.Where(offset => offset.Source == Src.MouseL).Sum(offset => (long)offset.Y) / 32767m;

    private void EditLayerRecoil()
    {
        if (CurLayer is not { } layer) return;
        using var dlg = new Form
        {
            Text = $"Компенсация отдачи · {layer.Name}",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
            ClientSize = new Size(376, 178),
            BackColor = Theme.Bg, ForeColor = Theme.Text, Font = Theme.Body,
        };
        NativeUi.ApplyWindowChrome(dlg, rounded: true);
        decimal initial = Math.Round(Math.Clamp(RecoilPercent(layer), -100m, 100m), 2);
        var percent = new NumField("Вертикальная компенсация ЛКМ, %", -100, 100, 1, 2)
        {
            Value = initial, Left = 16, Top = 12, Width = 344, BackColor = Theme.Bg,
        };
        dlg.Controls.Add(new Label { Text = "Плюс — вниз, минус — вверх. 0 отключает вертикальную компенсацию.", Left = 16, Top = 84, Width = 344, Height = 36, Font = Theme.Small, ForeColor = Theme.Muted });
        var apply = new FlatButton("Применить", ButtonKind.Primary) { Left = 144, Top = 128, Width = 112, BackColor = Theme.Bg, DialogResult = DialogResult.OK };
        var cancel = new FlatButton("Отмена", ButtonKind.Secondary) { Left = 264, Top = 128, Width = 96, BackColor = Theme.Bg, DialogResult = DialogResult.Cancel };
        dlg.Controls.AddRange(new Control[] { percent, apply, cancel });
        dlg.AcceptButton = apply;
        dlg.CancelButton = cancel;
        if (dlg.ShowDialog(this) != DialogResult.OK || percent.Value == initial) return;

        int y = (int)Math.Round(-percent.Value * 32767m / 100m, MidpointRounding.AwayFromZero);
        var offsets = layer.RightStickOffsets;
        int first = offsets.FindIndex(offset => offset.Source == Src.MouseL);
        for (int index = offsets.Count - 1; index >= 0; index--)
        {
            var offset = offsets[index];
            if (offset.Source != Src.MouseL) continue;
            int updatedY = index == first ? y : 0;
            if (offset.X == 0 && updatedY == 0) offsets.RemoveAt(index);
            else offsets[index] = offset with { Y = updatedY };
        }
        if (first < 0 && y != 0) offsets.Add(new KbStickOffset(Src.MouseL, 0, y));
        KbConfigLoader.MarkConsumed(_c);
        UpdateLayerPanel();
        PushToEngine();
        SetStatus("Компенсация обновлена. Нажмите «Сохранить», чтобы записать профиль.", Theme.Success);
    }

    private void EditLayerSens()
    {
        if (CurLayer is not { } L) return;
        using var dlg = new Form
        {
            Text = $"Сенса слоя «{L.Name}»",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
            ClientSize = new Size(368, 386),
            BackColor = Theme.Bg, ForeColor = Theme.Text, Font = Theme.Body,
        };
        NativeUi.ApplyWindowChrome(dlg, rounded: true);
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        TextBox AddRow(string label, string value, int y)
        {
            dlg.Controls.Add(new Label { Text = label, Left = 16, Top = y + 4, Width = 208, ForeColor = Theme.Muted });
            var tb = new TextBox
            {
                Text = value, Left = 230, Top = y, Width = 118,
                BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
            };
            dlg.Controls.Add(tb);
            return tb;
        }
        var tbX = AddRow($"Скорость X (база {_c.SensX:0.##})", L.SensX?.ToString("0.##", culture) ?? "", 18);
        var tbY = AddRow($"Скорость Y (база {_c.SensY:0.##})", L.SensY?.ToString("0.##", culture) ?? "", 52);
        var tbCurve = AddRow($"Кривая (база {_c.Curve:0.##})", L.Curve?.ToString("0.##", culture) ?? "", 86);
        var tbMax = AddRow($"Предел, % (база {_c.MouseMaxDeflection})", L.MaxDeflection?.ToString(culture) ?? "", 120);
        var tbTrans = AddRow($"Переход, мс (база {_c.LayerTransitionMs})", L.TransitionMs?.ToString(culture) ?? "", 154);
        var tbYRatio = AddRow($"Баланс Y/X (база {_c.GameYRatio:0.##})", L.GameYRatio?.ToString("0.##", culture) ?? "", 188);
        int lmbIdx = L.RightStickOffsets.FindIndex(o => o.Source == Src.MouseL);
        string curRecY = lmbIdx >= 0 ? L.RightStickOffsets[lmbIdx].Y.ToString(culture) : "";
        string curRecX = lmbIdx >= 0 && L.RightStickOffsets[lmbIdx].X != 0 ? L.RightStickOffsets[lmbIdx].X.ToString(culture) : "";
        var tbRecY = AddRow("Отдача Y, LMB (вниз < 0)", curRecY, 222);
        var tbRecX = AddRow("Отдача X, LMB", curRecX, 256);
        dlg.Controls.Add(new Label { Text = "Пустое поле сенсы — база; отдача LMB в ед. стика (±32767, 0 — выкл)", Left = 16, Top = 292, Width = 332, Height = 32, Font = Theme.Small, ForeColor = Theme.Faint });
        var reset = new FlatButton("База", ButtonKind.Secondary) { Left = 16, Top = 334, Width = 84, BackColor = Theme.Bg };
        var ok = new FlatButton("OK", ButtonKind.Primary) { Left = 176, Top = 334, Width = 84, BackColor = Theme.Bg };
        var no = new FlatButton("Отмена", ButtonKind.Secondary) { Left = 268, Top = 334, Width = 84, BackColor = Theme.Bg };
        bool resetAll = false, accepted = false;
        reset.Click += (_, _) => { resetAll = true; accepted = true; dlg.DialogResult = DialogResult.OK; };
        ok.Click += (_, _) => { accepted = true; dlg.DialogResult = DialogResult.OK; };
        no.Click += (_, _) => { dlg.DialogResult = DialogResult.Cancel; };
        dlg.Controls.Add(reset); dlg.Controls.Add(ok); dlg.Controls.Add(no);
        dlg.AcceptButton = ok; dlg.CancelButton = no;
        if (dlg.ShowDialog(this) != DialogResult.OK || !accepted) return;

        static float? ParseOptFloat(string text, float min, float max, System.Globalization.CultureInfo ci)
        {
            string s = text.Trim();
            if (s.Length == 0) return null;
            if (float.TryParse(s, System.Globalization.NumberStyles.Float, ci, out float v) && float.IsFinite(v))
                return Math.Clamp(v, min, max);
            if (float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && float.IsFinite(v))
                return Math.Clamp(v, min, max);
            throw new FormatException($"Некорректное число: {s}");
        }
        static int? ParseOptInt(string text, int min, int max)
        {
            string s = text.Trim();
            if (s.Length == 0) return null;
            if (int.TryParse(s, out int v)) return Math.Clamp(v, min, max);
            throw new FormatException($"Некорректное целое число: {s}");
        }

        try
        {
            if (resetAll)
            {
                L.SensX = L.SensY = L.Curve = L.GameYRatio = null;
                L.MaxDeflection = L.TransitionMs = null;
                L.RightStickOffsets.RemoveAll(o => o.Source == Src.MouseL);
                KbConfigLoader.MarkConsumed(_c);
            }
            else
            {
                L.SensX = ParseOptFloat(tbX.Text, 0.1f, 20f, culture);
                L.SensY = ParseOptFloat(tbY.Text, 0.1f, 20f, culture);
                L.Curve = ParseOptFloat(tbCurve.Text, 0.1f, 4f, culture);
                L.MaxDeflection = ParseOptInt(tbMax.Text, 0, 100);
                L.TransitionMs = ParseOptInt(tbTrans.Text, 0, 400);
                L.GameYRatio = ParseOptFloat(tbYRatio.Text, 0.25f, 4f, culture);
                int recY = ParseOptInt(tbRecY.Text, -32767, 32767) ?? 0;
                int recX = ParseOptInt(tbRecX.Text, -32767, 32767) ?? 0;
                L.RightStickOffsets.RemoveAll(o => o.Source == Src.MouseL);
                if (recX != 0 || recY != 0)
                    L.RightStickOffsets.Add(new KbStickOffset(Src.MouseL, recX, recY));
                KbConfigLoader.MarkConsumed(_c);
            }
            UpdateLayerPanel();
            PushToEngine();
            SetStatus("Сенса слоя обновлена", Theme.Success);
        }
        catch (FormatException ex)
        {
            SetStatus(ex.Message, Theme.Warn);
        }
    }

    private void ClearSel()
    {
        if (_list.SelectedItems.Count == 0) return;
        int i = (int)_list.SelectedItems[0].Tag!;
        if (_rows[i].Clear is { } clr) clr(); else _rows[i].Set(Src.None);
        RefreshList();
        PushToEngine();
    }

    private void UseDefaults()
    {
        // Loading a non-existent file yields the built-in defaults.
        _c = KbConfigLoader.Load(Path.Combine(Path.GetTempPath(), "padsuite_no_such_config.ini"));
        _editLayer = -1;
        BuildRows();
        RefreshList();
        LoadFields();
        RebuildLayerBar();
        UpdateLayerPanel();
        PushToEngine();
        SetStatus("Настройки сброшены", Theme.Success);
    }

    private void ImportRewasd() => (FindForm() as MainForm)?.ImportRewasd();

    /// <summary>Apply the keys→gamepad side of an imported preset. False if it had none.</summary>
    internal bool ApplyRewasd(RewasdImportResult r)
    {
        if (r.Config is null) return false;
        _c = r.Config;
        _editLayer = -1;
        BuildRows();
        RefreshList();
        LoadFields();
        RebuildLayerBar();
        UpdateLayerPanel();
        PushToEngine();
        SetStatus($"Импортировано назначений: {r.ConfigImported}", Theme.Success);
        return true;
    }

    private void PushToEngine()
    {
        _engine.Config = _c;
        UpdatePreviews();
    }

    private void UpdatePreviews()
    {
        _surface.SetConfig(_c);
        _dialX.Value = (decimal)_c.SensX; _dialY.Value = (decimal)_c.SensY;
        _dialWindow.Value = _c.MouseVelocityWindowMs; _dialLimit.Value = _c.MouseMaxDeflection;
        _loadingFields = true;
        try
        {
            _overviewMouse.Checked = _c.MouseEnabled;
            _overviewCursor.Checked = _c.LockCursor;
            _overviewRadial.Checked = _c.RadialMouseCurve;
            _overviewOneEuro.Checked = _c.OneEuroFilter;
        }
        finally { _loadingFields = false; }
        _stick.SetDeadzone(_c.GameDeadzone);
        _overviewChart.SetConfig(_c);
        _response.SetConfig(_c);
        _curveResponse.SetConfig(_c);
    }

    private void Start()
    {
        try
        {
            PushToEngine();
            _engine.Start();
            SetStatus("Геймпад подключён", Theme.Success);
            UpdateLive();
        }
        catch (Exception e)
        {
            SetStatus("Ошибка подключения", Theme.Danger);
            MessageBox.Show(this, e.Message, "Мышь → геймпад", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ToggleInput()
    {
        if (!_engine.Running) return;
        lock (_engine.State.Lock) _engine.State.Emulating = !_engine.State.Emulating;
        UpdateLive();
    }

    private void Stop()
    {
        _engine.Stop();
        SetStatus("Геймпад отключён", Theme.Faint);
        UpdateLive();
    }

    private void SaveConfig()
    {
        try
        {
            KbConfigLoader.Save(_c, _configPath);
            SetStatus("Профиль сохранён", Theme.Success);
        }
        catch (Exception ex)
        {
            SetStatus("Ошибка сохранения: " + ex.Message, Theme.Danger);
        }
    }

    private void LoadConfig()
    {
        try
        {
            _c = KbConfigLoader.Load(_configPath);
            _editLayer = -1;
            BuildRows();
            RefreshList();
            LoadFields();
            RebuildLayerBar();
            UpdateLayerPanel();
            PushToEngine();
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
        bool running = _engine.Running;
        _btnTrace.Enabled = !_engine.TraceBusy;
        string hotkey = KeyNames.Describe(_c.ToggleKey);
        string traceText = _engine.TraceStatus.Length > 0 ? _engine.TraceStatus
            : $"Начало через 5 с. Вернитесь в игру и включите ввод клавишей {hotkey}.";
        if (_traceInfo.Text != traceText) _traceInfo.Text = traceText;

        bool emu;
        lock (_engine.State.Lock) emu = running && _engine.State.Emulating;
        _btnStart.Enabled = !running;
        _btnStop.Enabled = _btnToggle.Enabled = running;
        string toggleText = emu ? "Пауза" : "Включить ввод";
        if (_btnToggle.Text != toggleText) _btnToggle.Text = toggleText;
        var toggleKind = running && !emu ? ButtonKind.Primary : ButtonKind.Secondary;
        if (_btnToggle.Kind != toggleKind) { _btnToggle.Kind = toggleKind; _btnToggle.Invalidate(); }

        float x = emu ? _engine.State.StickRX : 0f;
        float y = emu ? _engine.State.StickRY : 0f;
        float clipRatio = emu ? _engine.State.MouseClipRatio : 0f;
        bool clipping = clipRatio > 1f;
        _stick.SetPosition(x, y, clipping);
        _surface.SetPosition(x, y);
        _overviewChart.PushLiveSample(x, y);
        string axesText = $"X {x,5:P0}   ·   Y {y,5:P0}";
        if (_axes.Text != axesText) _axes.Text = axesText;

        _connection.Set(emu ? "Ввод включён" : running ? "Ввод на паузе" : "Геймпад отключён",
            emu ? Theme.Success : running ? Theme.Warn : Theme.Faint);

        string source = !running ? "—" : _engine.RawMotionActive ? "Raw Input" : "Курсор";
        Color sourceColor = !running ? Theme.Faint : _engine.RawMotionActive ? Theme.Cyan : Theme.Warn;
        string interval = running ? $"{_engine.FeedIntervalMs:F1} мс" : "—";

        if (_engine.InputFailed)
        {
            _connection.Set("Ошибка ввода", Theme.Danger);
            _telemetry.SetRows(
                ("Статус", "Сбой потока", Theme.Danger),
                ("Действие", "Переподключите", Theme.Warn),
                ("Пакеты", $"{_engine.RawFrames:N0}", Theme.Muted),
                ("Клавиша", hotkey, Theme.AccentHi));
        }
        else if (clipping)
        {
            _telemetry.SetRows(
                ("Источник", source, sourceColor),
                ("Отчёт", interval, Theme.Text),
                ("Упор стика", "100%", Theme.Warn),
                ("Пик входа", $"×{clipRatio:F1}", Theme.Warn));
        }
        else
        {
            _telemetry.SetRows(
                ("Источник", source, sourceColor),
                ("Отчёт", interval, running ? Theme.Text : Theme.Faint),
                ("Пакеты", $"{_engine.RawFrames:N0}", running ? Theme.Text : Theme.Faint),
                ("Пауза", hotkey, Theme.AccentHi));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _ui.Dispose(); _tip.Dispose(); _engine.Dispose(); }
        base.Dispose(disposing);
    }
}
