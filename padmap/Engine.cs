using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PadMap;

/// <summary>Polls the gamepad and turns edits into keyboard/mouse input.</summary>
public sealed class Engine : IDisposable
{
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);

    private volatile bool _run;
    private Thread? _thread;
    private volatile Profile _p = new();
    private readonly ManualResetEvent _stop = new(false);
    private readonly object _sync = new();
    private XINPUT_GAMEPAD _last;
    private bool _disposed;

    private readonly Dictionary<Gp, bool> _prev = new();
    private readonly Dictionary<Gp, (Act Action, int Code)> _activeBind = new();
    private readonly Dictionary<int, int> _heldKeys = new();
    private readonly Dictionary<int, int> _heldBtns = new();
    private float _remRX, _remRY, _remLX, _remLY;

    public int Slot { get; private set; } = -1;
    public bool Connected { get; private set; }
    public XINPUT_GAMEPAD Last { get { lock (_sync) return _last; } private set { lock (_sync) _last = value; } }

    public Profile Profile
    {
        get => _p.Snapshot();
        set => _p = value.Snapshot();
    }

    // When true the engine releases everything it is holding and sends nothing.
    public volatile bool Suspended;

    public event Action? Changed;   // fired when Last/Connected updates

    public void Start(Profile p)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thread is not null) return;
        _p = p.Snapshot();
        _prev.Clear();
        _activeBind.Clear();
        _heldKeys.Clear();
        _heldBtns.Clear();
        _remRX = _remRY = _remLX = _remLY = 0;
        _stop.Reset();
        _run = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "PadMapEngine" };
        _thread.Start();
    }

    public void Stop()
    {
        _run = false;
        _stop.Set();
        _thread?.Join();
        _thread = null;
        ReleaseAll();
    }

    private void Loop()
    {
        bool periodRequested = timeBeginPeriod(1) == 0;
        try
        {
            long period = Stopwatch.Frequency / 250;
            long scanInterval = Stopwatch.Frequency / 4;
            long deadline = Stopwatch.GetTimestamp();
            long prev = deadline;
            long nextScanTs = 0;
            int cachedSlot = -1;

            while (_run)
            {
                long nowTs = Stopwatch.GetTimestamp();
                float dtMs = Math.Clamp((nowTs - prev) * 1000f / Stopwatch.Frequency, 0.5f, 32f);
                prev = nowTs;
                var p = _p;
                XINPUT_STATE st = default;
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
                else if (cachedSlot >= 0 && XInput.Get(cachedSlot, out st))
                {
                    ok = true;
                }
                else if (cachedSlot >= 0 || nowTs >= nextScanTs)
                {
                    cachedSlot = XInput.FirstConnected(out st);
                    ok = cachedSlot >= 0;
                    nextScanTs = ok ? 0 : nowTs + scanInterval;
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
                Changed?.Invoke();

                deadline += period;
                long now = Stopwatch.GetTimestamp();
                if (deadline <= now) deadline = now + period;
                int waitMs = Math.Max(1, (int)Math.Ceiling((deadline - now) * 1000.0 / Stopwatch.Frequency));
                if (_stop.WaitOne(waitMs)) break;
            }
        }
        finally
        {
            if (periodRequested) timeEndPeriod(1);
        }
    }

    private static readonly Gp[] All = Enum.GetValues<Gp>();

    private void Apply(XINPUT_GAMEPAD g, Profile p, float dtMs)
    {
        foreach (var gp in All)
        {
            bool pressed = Eval(gp, g, p);
            bool was = _prev.TryGetValue(gp, out var v) && v;
            if (pressed && !was) Press(gp, p);
            else if (!pressed && was) Release(gp);
            _prev[gp] = pressed;
        }

        if (p.RightStickToMouse) Move(g.sThumbRX, g.sThumbRY, p.RightStickSens, p.StickDeadzone, dtMs, ref _remRX, ref _remRY);
        if (p.LeftStickToMouse) Move(g.sThumbLX, g.sThumbLY, p.LeftStickSens, p.StickDeadzone, dtMs, ref _remLX, ref _remLY);
    }

    private static bool Eval(Gp gp, XINPUT_GAMEPAD g, Profile p)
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

    private void Press(Gp gp, Profile p)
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

    private static void Move(short x, short y, float sens, int dz, float dtMs, ref float remX, ref float remY)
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

    private void ReleaseAll() => ReleaseHeld();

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
