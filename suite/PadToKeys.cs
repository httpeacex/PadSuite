using System.Text.Json;
using System.Text.Json.Serialization;

namespace PadSuite;

/// <summary>One gamepad control bound to a keyboard key or mouse button.</summary>
public sealed class PadBind
{
    public Gp Input { get; set; }
    public Act Action { get; set; } = Act.None;
    public int Code { get; set; }   // VK for Key, button id (0..4) for MouseBtn

    public string Describe() => Action switch
    {
        Act.Key => KeyNames.DescribeVk(Code),
        Act.MouseBtn => Code switch { 0 => "ЛКМ", 1 => "ПКМ", 2 => "Колесо (клик)", 3 => "Мышь X1", 4 => "Мышь X2", _ => "?" },
        _ => "-"
    };
}

/// <summary>Gamepad -> keyboard/mouse profile.</summary>
public sealed class PadProfile
{
    public int Slot { get; set; } = -1;              // -1 = first connected
    public int TriggerThreshold { get; set; } = 30;
    public int StickDeadzone { get; set; } = 7849;

    public bool RightStickToMouse { get; set; } = true;
    public float RightStickSens { get; set; } = 12f;
    public bool LeftStickToMouse { get; set; } = false;
    public float LeftStickSens { get; set; } = 12f;

    public List<PadBind> Binds { get; set; } = new();

    public PadBind? For(Gp g) => Binds.FirstOrDefault(b => b.Input == g);

    public void Set(Gp g, Act act, int code)
    {
        var b = For(g);
        if (b is null) { b = new PadBind { Input = g }; Binds.Add(b); }
        b.Action = act;
        b.Code = code;
    }

    public void Clear(Gp g) => Binds.RemoveAll(b => b.Input == g);

    internal PadProfile Snapshot()
    {
        var copy = (PadProfile)MemberwiseClone();
        copy.Binds = Binds.Select(b => new PadBind { Input = b.Input, Action = b.Action, Code = b.Code }).ToList();
        return copy;
    }

    private static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ToJson() => JsonSerializer.Serialize(this, Opts);
    public static PadProfile FromJson(string json) => JsonSerializer.Deserialize<PadProfile>(json, Opts) ?? Default();

    public void Save(string path) => File.WriteAllText(path, ToJson());
    public static PadProfile Load(string path) => File.Exists(path) ? FromJson(File.ReadAllText(path)) : Default();

    public static PadProfile Default()
    {
        var p = new PadProfile();
        p.Set(Gp.A, Act.Key, 0x20);
        p.Set(Gp.B, Act.Key, 0xA0);
        p.Set(Gp.X, Act.Key, 0x52);
        p.Set(Gp.Y, Act.Key, 0x46);
        p.Set(Gp.LB, Act.Key, 0x51);
        p.Set(Gp.RB, Act.Key, 0x45);
        p.Set(Gp.LT, Act.MouseBtn, 1);
        p.Set(Gp.RT, Act.MouseBtn, 0);
        p.Set(Gp.Start, Act.Key, 0x0D);
        p.Set(Gp.Back, Act.Key, 0x1B);
        p.Set(Gp.LUp, Act.Key, 0x57);
        p.Set(Gp.LDown, Act.Key, 0x53);
        p.Set(Gp.LLeft, Act.Key, 0x41);
        p.Set(Gp.LRight, Act.Key, 0x44);
        return p;
    }
}

/// <summary>Polls the gamepad and turns edits into keyboard/mouse input.</summary>
public sealed class PadEngine : IDisposable
{
    private volatile bool _run;
    private Thread? _thread;
    private volatile PadProfile _p = new();
    private readonly ManualResetEvent _stop = new(false);
    private FeedTimer? _timer;
    private bool _disposed;

    private readonly Dictionary<Gp, bool> _prev = new();
    private readonly Dictionary<Gp, (Act Action, int Code)> _activeBind = new();
    private readonly Dictionary<int, int> _heldKeys = new();
    private readonly Dictionary<int, int> _heldBtns = new();
    private float _remRX, _remRY, _remLX, _remLY;
    private readonly object _sync = new();
    private XInput.XINPUT_GAMEPAD _last;

    public int Slot { get; private set; } = -1;
    public bool Connected { get; private set; }
    public XInput.XINPUT_GAMEPAD Last { get { lock (_sync) return _last; } private set { lock (_sync) _last = value; } }

    public PadProfile Profile
    {
        get => _p.Snapshot();
        set => _p = value.Snapshot();
    }

    // While true the engine releases everything it holds and sends nothing.
    public volatile bool Suspended;

    public void Start(PadProfile p)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thread is not null) return;
        _p = p.Snapshot();
        _prev.Clear();
        _activeBind.Clear();
        _heldKeys.Clear();
        _heldBtns.Clear();
        _remRX = _remRY = _remLX = _remLY = 0;
        Suspended = false;
        _stop.Reset();
        _timer = new FeedTimer();
        _run = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "PadEngine" };
        _thread.Start();
    }

    public void Stop()
    {
        _run = false;
        _stop.Set();
        _thread?.Join();
        _thread = null;
        _timer?.Dispose();
        _timer = null;
        ReleaseHeld();
    }

    private void Loop()
    {
        long period = System.Diagnostics.Stopwatch.Frequency / 250;
        long scanInterval = System.Diagnostics.Stopwatch.Frequency / 4;
        long deadline = System.Diagnostics.Stopwatch.GetTimestamp();
        long prev = deadline;
        long nextScanTs = 0;
        int cachedSlot = -1;
        while (_run)
        {
            long nowTs = System.Diagnostics.Stopwatch.GetTimestamp();
            float dtMs = Math.Clamp((nowTs - prev) * 1000f / System.Diagnostics.Stopwatch.Frequency, 0.5f, 32f);
            prev = nowTs;
            var p = _p;
            int skip = p.Slot < 0 ? KbEngine.ActiveVirtualSlot : -1;
            XInput.XINPUT_STATE st = default;
            bool ok = false;

            if (p.Slot >= 0)
            {
                if (cachedSlot == p.Slot || nowTs >= nextScanTs)
                {
                    ok = XInput.Get(p.Slot, out st);
                    cachedSlot = ok ? p.Slot : -1;
                    nextScanTs = ok ? 0 : nowTs + scanInterval;
                }
            }
            else
            {
                if (cachedSlot >= 0 && cachedSlot != skip && XInput.Get(cachedSlot, out st))
                {
                    ok = true;
                }
                else
                {
                    if (cachedSlot >= 0 || nowTs >= nextScanTs)
                    {
                        cachedSlot = XInput.FirstConnected(out st, skip);
                        ok = cachedSlot >= 0;
                        nextScanTs = ok ? 0 : nowTs + scanInterval;
                    }
                }
            }

            Slot = ok ? cachedSlot : -1;
            if (ok)
            {
                Last = st.Gamepad;
                if (Suspended) ReleaseHeld();
                else Apply(st.Gamepad, p, dtMs);
            }
            else
            {
                ReleaseHeld();   // controller unplugged: do not leave keys stuck down
            }
            Connected = ok;

            deadline += period;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (deadline <= now) deadline = now + period;
            if (!_timer!.WaitUntil(deadline, _stop)) break;
        }
    }

    private static readonly Gp[] All = Enum.GetValues<Gp>();

    private void Apply(XInput.XINPUT_GAMEPAD g, PadProfile p, float dtMs)
    {
        foreach (var gp in All)
        {
            bool pressed = Eval(gp, g, p);
            bool was = _prev.TryGetValue(gp, out var v) && v;
            if (pressed && !was) Press(gp, p);
            else if (!pressed && was) Release(gp);
            _prev[gp] = pressed;
        }

        if (p.RightStickToMouse) MoveStep(g.sThumbRX, g.sThumbRY, p.RightStickSens, p.StickDeadzone, dtMs, ref _remRX, ref _remRY);
        if (p.LeftStickToMouse) MoveStep(g.sThumbLX, g.sThumbLY, p.LeftStickSens, p.StickDeadzone, dtMs, ref _remLX, ref _remLY);
    }

    private static bool Eval(Gp gp, XInput.XINPUT_GAMEPAD g, PadProfile p)
    {
        int dz = p.StickDeadzone, tt = p.TriggerThreshold;
        return gp switch
        {
            Gp.A => (g.wButtons & XInput.A) != 0,
            Gp.B => (g.wButtons & XInput.B) != 0,
            Gp.X => (g.wButtons & XInput.X) != 0,
            Gp.Y => (g.wButtons & XInput.Y) != 0,
            Gp.LB => (g.wButtons & XInput.LEFT_SHOULDER) != 0,
            Gp.RB => (g.wButtons & XInput.RIGHT_SHOULDER) != 0,
            Gp.LS => (g.wButtons & XInput.LEFT_THUMB) != 0,
            Gp.RS => (g.wButtons & XInput.RIGHT_THUMB) != 0,
            Gp.Start => (g.wButtons & XInput.START) != 0,
            Gp.Back => (g.wButtons & XInput.BACK) != 0,
            Gp.Guide => (g.wButtons & XInput.GUIDE) != 0,
            Gp.DpadUp => (g.wButtons & XInput.DPAD_UP) != 0,
            Gp.DpadDown => (g.wButtons & XInput.DPAD_DOWN) != 0,
            Gp.DpadLeft => (g.wButtons & XInput.DPAD_LEFT) != 0,
            Gp.DpadRight => (g.wButtons & XInput.DPAD_RIGHT) != 0,
            Gp.LT => g.bLeftTrigger > tt,
            Gp.RT => g.bRightTrigger > tt,
            Gp.LUp => g.sThumbLY > dz,
            Gp.LDown => g.sThumbLY < -dz,
            Gp.LLeft => g.sThumbLX < -dz,
            Gp.LRight => g.sThumbLX > dz,
            Gp.RUp => g.sThumbRY > dz,
            Gp.RDown => g.sThumbRY < -dz,
            Gp.RLeft => g.sThumbRX < -dz,
            Gp.RRight => g.sThumbRX > dz,
            _ => false
        };
    }

    private void Press(Gp gp, PadProfile p)
    {
        var b = p.For(gp);
        if (b is null || b.Action == Act.None) return;
        _activeBind[gp] = (b.Action, b.Code);
        var held = b.Action == Act.Key ? _heldKeys : _heldBtns;
        int count = held.TryGetValue(b.Code, out int c) ? c : 0;
        if (count == 0)
        {
            if (b.Action == Act.Key) InputSender.Key(b.Code, up: false);
            else InputSender.MouseButton(b.Code, up: false);
        }
        held[b.Code] = count + 1;
    }

    private void Release(Gp gp)
    {
        if (!_activeBind.Remove(gp, out var active)) return;
        var held = active.Action == Act.Key ? _heldKeys : _heldBtns;
        if (!held.TryGetValue(active.Code, out int count)) return;
        if (count <= 1)
        {
            held.Remove(active.Code);
            if (active.Action == Act.Key) InputSender.Key(active.Code, up: true);
            else InputSender.MouseButton(active.Code, up: true);
        }
        else held[active.Code] = count - 1;
    }

    private static void Move(short x, short y, float sens, int dz, ref float remX, ref float remY)
        => MoveStep(x, y, sens, dz, 4f, ref remX, ref remY);

    private static void MoveStep(short x, short y, float sens, int dz, float dtMs, ref float remX, ref float remY)
    {
        double mag = Math.Sqrt((double)x * x + (double)y * y);
        if (mag <= dz || dz >= 32767) { remX = remY = 0; return; }
        double scale = ((mag - dz) / (32767.0 - dz)) / mag;
        float step = sens * (dtMs / 4f);
        float fx = (float)(x * scale) * step + remX;
        float fy = (float)(-y * scale) * step + remY;   // stick up -> mouse up
        int dx = (int)MathF.Truncate(fx);
        int dy = (int)MathF.Truncate(fy);
        remX = fx - dx;
        remY = fy - dy;
        InputSender.MouseMove(dx, dy);
    }

    private void ReleaseHeld()
    {
        if (_heldKeys.Count == 0 && _heldBtns.Count == 0 && _activeBind.Count == 0 && _prev.Count == 0) return;
        foreach (var k in _heldKeys.Keys) InputSender.Key(k, up: true);
        foreach (var b in _heldBtns.Keys) InputSender.MouseButton(b, up: true);
        _heldKeys.Clear();
        _heldBtns.Clear();
        _activeBind.Clear();
        _prev.Clear();
        _remRX = _remRY = _remLX = _remLY = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _stop.Dispose();
        _disposed = true;
    }
}
