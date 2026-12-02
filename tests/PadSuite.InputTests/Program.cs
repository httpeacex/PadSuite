using PadSuite;
using Nefarius.ViGEm.Client;
using System.Diagnostics;
using System.Text.Json;

if (args.Length == 3 && args[0] == "--replay") return InputReplay.Run(args[1], args[2]);

using var client = new ViGEmClient();
var pad = client.CreateXbox360Controller();
pad.Connect();
var config = new KbConfig { Smooth = .95f, MouseFullPps = 1000, MouseNoisePx = 0, MouseNeutralMs = 12 };
int failures = 0;
void Check(string name, Action test)
{
    try { test(); Console.WriteLine("PASS " + name); }
    catch (Exception e) { failures++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
}
void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
void Step(InputState state, long dx, float dt = 4) => KbMapping.Apply(pad, config, state, new MouseDelta(dx, 0, dt));

Check("integer 1000 Hz packets at 200 counts/s", () => {
    var state = new InputState(); double time = 0; long prior = 0;
    float min = float.MaxValue, max = 0;
    for (int i = 0; i < 400; i++) {
        time += 4; long counts = (long)Math.Floor(time / 5);
        Step(state, counts - prior); prior = counts;
        if (i > 100) { min = Math.Min(min, state.VelX); max = Math.Max(max, state.VelX); }
    }
    Console.WriteLine($"  velocity range {min:F2}..{max:F2}");
    Require(min >= 180 && max <= 220, $"expected 180..220, got {min}..{max}");
});
Check("irregular feeder timeline preserves mean", () => {
    var state = new InputState(); double time = 0, sum = 0, elapsed = 0; long prior = 0;
    float[] intervals = { 3.2f, 5.7f, 4.1f, 7.3f, 2.6f };
    for (int i = 0; i < 600; i++) {
        float dt = intervals[i % intervals.Length]; time += dt;
        long counts = (long)Math.Floor(time / 5); Step(state, counts - prior, dt); prior = counts;
        if (i > 100) { sum += state.VelX * dt; elapsed += dt; }
    }
    Require(Math.Abs(sum / elapsed - 200) < 10, $"mean {sum / elapsed}");
});
Check("50 counts/s continues across 20 ms gaps", () => {
    var state = new InputState();
    for (int i = 0; i < 300; i++) {
        Step(state, i % 5 == 0 ? 1 : 0);
        if (i > 100) Require(state.VelX is > 35 and < 65, $"tick {i}: {state.VelX}");
    }
    for (int i = 0; i < 63; i++) Step(state, 0);
    Require(state.VelX == 0 && state.StickRX == 0, "stop did not center");
});
Check("configurable velocity windows balance stop time and slow motion", () => {
    foreach (int window in new[] { 16, 24, 40 })
        InputProbe.Ini($"[stick_right]\nvelocity_window_ms={window}\nneutral_ms=12\nsmooth=1\n", c => {
            var motion = new MouseVelocity();
            float low = float.MaxValue, high = 0;
            for (int i = 1; i <= 100; i++) {
                int counts = i * 4 / 5 - (i - 1) * 4 / 5;
                motion.Update(counts, 0, 4, counts != 0, c);
                if (i > 20) { low = Math.Min(low, motion.X); high = Math.Max(high, motion.X); }
            }
            int stopMs = 0;
            while (motion.X != 0 && stopMs < 100) {
                motion.Update(0, 0, 4, false, c);
                stopMs += 4;
            }
            Console.WriteLine($"  window={window} ms: stop={stopMs} ms, 200 counts/s range={low:F1}..{high:F1}");
            Require(stopMs == window, $"expected center at {window} ms, got {stopMs}");
            motion.Reset();
            for (int i = 0; i < 120; i++) {
                int counts = i % 15 == 0 ? 1 : 0;
                motion.Update(counts, 0, 4, counts != 0, c);
                if (i > 45) Require(motion.X is > 12 and < 20, $"slow motion broke at {i}: {motion.X}");
            }
        });
});
Check("reversal and reset", () => {
    var state = new InputState();
    for (int i = 0; i < 100; i++) Step(state, 1);
    for (int i = 0; i < 20; i++) Step(state, -1);
    Require(state.VelX < -200, $"reversal {state.VelX}");
    KbMapping.ResetMotion(state); Step(state, 0);
    Require(state.VelX == 0 && state.StickRX == 0, "history survived reset");
});
Check("sustained reversal changes stick direction within two reports", () => {
    var state = new InputState();
    for (int i = 0; i < 100; i++) Step(state, 2);
    Step(state, -2);
    Require(state.StickRX > 0, "one opposite packet flipped the stick");
    Step(state, -2);
    Require(state.StickRX < 0, $"stick still points in the old direction: {state.StickRX}");
});
Check("60 ms count gaps remain continuous with instant smoothing", () => {
    var state = new InputState(); float saved = config.Smooth; config.Smooth = 1;
    try {
        for (int i = 0; i < 500; i++) {
            Step(state, i % 15 == 0 ? 1 : 0);
            if (i > 200) Require(state.VelX is > 12 and < 20, $"tick {i}: {state.VelX}");
        }
        for (int i = 0; i < 63; i++) Step(state, 0);
        Require(state.VelX == 0 && state.StickRX == 0, "slow stop did not center");
    } finally { config.Smooth = saved; }
});
Check("reversal survives an empty report between motion samples", () => {
    var state = new InputState();
    for (int i = 0; i < 100; i++) Step(state, i % 2 == 0 ? 2 : 0);
    Step(state, -2);
    Require(state.StickRX > 0, "one opposite sample flipped the stick");
    Step(state, 0);
    Step(state, -2);
    Require(state.StickRX < 0, $"stick still points in the old direction: {state.StickRX}");
});
Check("first movement after 100 ms has the same gain as startup", () => {
    var state = new InputState();
    Step(state, 10);
    float startup = state.StickRX;
    for (int i = 0; i < 24; i++) Step(state, 0);
    Step(state, 10);
    Require(Math.Abs(state.StickRX - startup) < 0.0001f,
        $"same movement produced {startup} at startup and {state.StickRX} after the pause");
});
Check("first movement after a long pause has the same gain as startup", () => {
    var state = new InputState();
    Step(state, 10);
    float startup = state.StickRX;
    for (int i = 0; i < 125; i++) Step(state, 0);
    Require(state.StickRX == 0, "stick failed to center during the pause");
    Step(state, 10);
    Require(Math.Abs(state.StickRX - startup) < 0.0001f,
        $"same movement produced {startup} at startup and {state.StickRX} after the pause");
});
Check("motion packet cancellation and empty raw packets", () => {
    var state = new InputState();
    using var hooks = new KbHooks(config, state, _ => { });
    hooks.Install();
    var accept = typeof(KbHooks).GetMethod("AddRaw", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    accept.Invoke(hooks, new object[] { 1L, 0L });
    accept.Invoke(hooks, new object[] { -1L, 0L });
    var delta = hooks.TakeDelta();
    Require(delta.Dx == 0 && delta.HadMotion == true, "cancelled motion lost");
    long timestamp = delta.Timestamp;
    accept.Invoke(hooks, new object[] { 0L, 0L });
    delta = hooks.TakeDelta();
    Require(delta.HadMotion == false && delta.Timestamp >= timestamp, "empty packet marked as motion");
    for (int i = 0; i < 30; i++) Step(state, 1);
    for (int i = 0; i < 8; i++) Step(state, 0);
    KbMapping.Apply(pad, config, state, new MouseDelta(0, 0, 4, HadMotion: true));
    Require(state.MouseIdleMs == 0, "zero-sum motion failed to refresh activity");
    for (int i = 0; i < 63; i++) Step(state, 0);
    Require(state.VelX == 0, "empty packets held stale velocity");
});
Check("filtered mouse deltas do not refresh motion", () => {
    var state = new InputState();
    var filtered = new KbConfig { MouseNoisePx = 2, Smooth = 1 };
    KbMapping.Apply(pad, filtered, state, new MouseDelta(10, 0));
    for (int i = 0; i < 15; i++)
        KbMapping.Apply(pad, filtered, state, new MouseDelta(1, 0, HadMotion: true));
    Require(state.MouseIdleMs == 60 && state.StickRX == 0, "filtered deltas refreshed motion");
});
Check("publishing configuration isolates live bindings and layers from edits", () => {
    var draft = new KbConfig();
    draft.Binds.Add(new KbBind(Target.A, 'Q'));
    var layer = new KbLayer();
    layer.Activate.Add('E');
    draft.Layers.Add(layer);
    using var engine = new KbEngine { Config = draft };
    draft.Binds.Clear();
    layer.Activate.Clear();
    Require(engine.Config.Binds.Count == 1 && engine.Config.Layers[0].Activate.Count == 1,
        "draft edits leaked into the published configuration");
    Require(engine.Config.Consumed['Q'], "published configuration is missing the consumed key");
});
Check("installed keyboard hook uses the latest profile toggle key", () => {
    using var engine = new KbEngine { Config = new KbConfig { ToggleKey = VK.F12 } };
    engine.Start();
    engine.Config = new KbConfig { ToggleKey = VK.F11 };
    const System.Reflection.BindingFlags privateInstance =
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var hooks = typeof(KbEngine).GetField("_hooks", privateInstance)!.GetValue(engine);
    var callback = typeof(KbHooks).GetMethod("KbProc", privateInstance)!;
    var data = System.Runtime.InteropServices.Marshal.AllocHGlobal(
        System.Runtime.InteropServices.Marshal.SizeOf<KbNative.KBDLLHOOKSTRUCT>());
    try {
        System.Runtime.InteropServices.Marshal.StructureToPtr(
            new KbNative.KBDLLHOOKSTRUCT { vkCode = VK.F11 }, data, false);
        var result = callback.Invoke(hooks, new object[] { 0, (nint)KbNative.WM_KEYDOWN, data });
        lock (engine.State.Lock)
            Require((nint)result! == 1 && engine.State.Emulating, "hook did not use the replacement profile");
    } finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(data); }
});
Check("timer cadence, work budget and missed deadline", () => {
    using var timer = new FeedTimer();
    var intervals = new List<double>();
    long previous = Stopwatch.GetTimestamp(), deadline = previous;
    long period = Stopwatch.Frequency / 250;
    for (int i = 0; i < 500; i++) {
        // A 1 ms work budget must fit inside each 4 ms period.
        Thread.SpinWait(1000);
        deadline += period;
        if (deadline <= Stopwatch.GetTimestamp()) deadline = Stopwatch.GetTimestamp() + period;
        timer.WaitUntil(deadline);
        long now = Stopwatch.GetTimestamp();
        intervals.Add((now - previous) * 1000d / Stopwatch.Frequency); previous = now;
    }
    double mean = intervals.Average();
    Console.WriteLine($"  timer mean={mean:F3}ms, p99={intervals.Order().ElementAt(494):F3}ms, max={intervals.Max():F3}ms");
    Require(mean is > 3.5 and < 6, $"4ms timer averaged {mean}ms");
    long start = Stopwatch.GetTimestamp();
    timer.WaitUntil(start - period); // Late deadline returns immediately.
    Require(Stopwatch.GetElapsedTime(start).TotalMilliseconds < 20, "late deadline blocked");
});
Check("timer stop interrupts pending wait", () => {
    using var timer = new FeedTimer(); using var stop = new ManualResetEvent(false);
    var ready = new ManualResetEventSlim();
    bool completed = true;
    var worker = new Thread(() => { ready.Set(); completed = timer.WaitUntil(Stopwatch.GetTimestamp() + Stopwatch.Frequency, stop); });
    worker.Start(); ready.Wait(); Thread.Sleep(20);
    var elapsed = Stopwatch.StartNew(); stop.Set();
    Require(worker.Join(100), "stop waited more than 100ms");
    Require(!completed && elapsed.ElapsedMilliseconds < 100, "stop reported normal timer expiry");
    ready.Dispose();
});
Check("engine stop and restart preserve timer lifecycle", () => {
    using var engine = new KbEngine { Config = new KbConfig { TickMs = 100 } };
    for (int i = 0; i < 3; i++) {
        engine.Start(); Thread.Sleep(20);
        var elapsed = Stopwatch.StartNew(); engine.Stop();
        Require(elapsed.ElapsedMilliseconds < 100, "engine stop did not wake timer");
        Require(!engine.Running, "engine remained connected");
    }
});
Check("actual background PadSuite reports at 250 Hz", () => {
    using var engine = new KbEngine { Config = new KbConfig { TickMs = 4, LockCursor = false } };
    engine.Start();
    lock (engine.State.Lock) engine.State.Emulating = true;
    Thread.Sleep(2000);
    engine.Stop();
    Console.WriteLine($"  actual reports={engine.FeedReportCount}, mean={engine.FeedMeanIntervalMs:F3}ms, max={engine.FeedMaxIntervalMs:F3}ms");
    Require(engine.FeedReportCount is > 380 and < 600 && engine.FeedMeanIntervalMs is > 3.5 and < 5.2,
        "actual report cadence outside expected range");
});
Check("actual feeder skips catch-up burst after 50 ms lock stall", () => {
    using var engine = new KbEngine { Config = new KbConfig { TickMs = 4, LockCursor = false } };
    using var timer = new FeedTimer();
    engine.Start(); Thread.Sleep(100);
    long before;
    lock (engine.State.Lock) {
        Thread.Sleep(50);
        before = engine.FeedReportCount;
    }
    timer.WaitUntil(Stopwatch.GetTimestamp() + Stopwatch.Frequency / 500);
    long reports = engine.FeedReportCount - before;
    engine.Stop();
    Require(reports <= 2, $"catch-up burst submitted {reports} reports in 2ms");
});
XInput.XINPUT_GAMEPAD ReadPad() {
    int slot = pad.UserIndex;
    Require(slot >= 0 && XInput.Get(slot, out _), "virtual pad not visible");
    XInput.Get(slot, out var report); return report.Gamepad;
}
InputState LayerState(KbConfig c) => new() { LayerToggle = new bool[c.Layers.Count], LayerPrev = new bool[c.Layers.Count] };
void MapLayer(KbConfig c, InputState s, long dx = 0) => KbMapping.Apply(pad, c, s, new MouseDelta(dx, 0, 4));
KbConfig ImportedAds() {
    using var json = JsonDocument.Parse("""
        {
          "schemaVersion": 3,
          "devices": { "hardware": [{"id":23,"name":"mouse"}] },
          "shifts": [{"id":1,"description":"Base","unheritableMasks":[1,2]}, {"id":2,"description":"ADS"}],
          "masks": [
            {"id":1,"set":[{"deviceId":23,"buttonId":1}]},
            {"id":2,"set":[{"deviceId":23,"buttonId":2}]},
            {"id":3,"set":[{"deviceId":23,"buttonId":67}]}
          ],
          "mappings": [
            {"condition":{"mask":{"id":1}},"macros":[{"gamepad":{"buttonId":55}}]},
            {"condition":{"mask":{"id":2}},"jumpToLayer":{"layer":2}},
            {"condition":{"mask":{"id":3}},"macros":[{"gamepad":{"buttonId":50,"absolute":true,"value":32767}}]},
            {"condition":{"shiftId":2,"mask":{"id":1,"activator":{"type":"single","mode":"hold_until_release"}}},
             "macros":[{"gamepad":{"buttonId":55}}, {"gamepad":{"buttonId":48,"absolute":false,"value":983}}]},
            {"condition":{"shiftId":2,"mask":{"id":2}},"macros":[{"gamepad":{"buttonId":51}}]}
          ]
        }
        """);
    return Rewasd.Import(json.RootElement).Config ?? throw new Exception("no keyboard/mouse config imported");
}
void VerifyAdsOffset(KbConfig c) {
    var s = LayerState(c);
    s.Mouse[0] = true; MapLayer(c, s);
    Require(ReadPad().bRightTrigger == 255 && ReadPad().sThumbRY == 0, "base fire unexpectedly applies ADS offset");
    s.Mouse[1] = true;
    for (int i = 0; i < 100; i++) {
        MapLayer(c, s); var report = ReadPad();
        Require(report.bLeftTrigger == 255 && report.bRightTrigger == 255, "ADS lost held triggers");
        Require(report.sThumbRY == -983, $"ADS relative command lost or accumulating: {report.sThumbRY}, expected -983");
    }
    s.Mouse[0] = false; MapLayer(c, s);
    Require(ReadPad().sThumbRY == 0 && ReadPad().bRightTrigger == 0 && ReadPad().bLeftTrigger == 255,
        "releasing fire did not immediately remove relative command");
    s.Mouse[0] = true; s.Mouse[1] = false; MapLayer(c, s);
    Require(ReadPad().sThumbRY == 0 && ReadPad().bLeftTrigger == 0 && ReadPad().bRightTrigger == 255,
        "leaving ADS kept relative command or lost base fire");
}
Check("imported ADS preserves second held relative command without accumulation", () => VerifyAdsOffset(ImportedAds()));
Check("ADS relative command survives INI save/load", () => {
    string path = Path.Combine(Path.GetTempPath(), $"padsuite_ads_{Guid.NewGuid():N}.ini");
    try { KbConfigLoader.Save(ImportedAds(), path); VerifyAdsOffset(KbConfigLoader.Load(path)); }
    finally { File.Delete(path); }
});
Check("ADS offset adds to manual mouse movement and clamps final axis", () => {
    var c = ImportedAds(); c.Smooth = 1; c.MouseFullPps = 1000; c.MouseNoisePx = 0;
    var s = LayerState(c); s.Mouse[0] = s.Mouse[1] = true;
    for (int i = 0; i < 50; i++) MapLayer(c, s, 4);
    Require(ReadPad().sThumbRX == 32767 && ReadPad().sThumbRY == -983, "offset replaced manual horizontal movement");
    for (int i = 0; i < 50; i++) KbMapping.Apply(pad, c, s, new MouseDelta(0, -1, 4));
    Require(ReadPad().sThumbRY == 7209, $"manual up plus offset expected 7209, got {ReadPad().sThumbRY}");
    for (int i = 0; i < 50; i++) KbMapping.Apply(pad, c, s, new MouseDelta(0, 4, 4));
    Require(ReadPad().sThumbRY == -32767, "manual down plus offset exceeded stick range");
});
Check("invalid INI relative commands are rejected", () => {
    string path = Path.Combine(Path.GetTempPath(), $"padsuite_offset_invalid_{Guid.NewGuid():N}.ini");
    try {
        foreach (string value in new[] { "LMB,0,NaN", "LMB,0,-32768", "NONE,0,-983", "LMB,0" }) {
            File.WriteAllText(path, $"[layer.ADS]\nactivate=RMB\nrstick_offset={value}\n");
            bool rejected = false;
            try { KbConfigLoader.Load(path); } catch (FormatException) { rejected = true; }
            Require(rejected, "invalid relative command accepted: " + value);
        }
    } finally { File.Delete(path); }
});
Check("relative command sources are consumed and mapped from keyboard or mouse", () => {
    string path = Path.Combine(Path.GetTempPath(), $"padsuite_offset_source_{Guid.NewGuid():N}.ini");
    try {
        File.WriteAllText(path, "[layer.ADS]\nactivate=RMB\nrstick_offset=F13,16384,0\nrstick_offset=X2,0,-983\n");
        var c = KbConfigLoader.Load(path); var s = LayerState(c);
        Require(c.Consumed[0x7C] && c.MouseConsumed[4], "relative command sources leak to normal OS input");
        s.Mouse[1] = s.Mouse[4] = true; s.Key[0x7C] = true; MapLayer(c, s);
        Require(ReadPad().sThumbRX == 16384 && ReadPad().sThumbRY == -983, "relative command source did not map");
    } finally { File.Delete(path); }
});
foreach (string preset in args)
    Check("supplied preset preserves ADS command: " + Path.GetFileName(preset), () => {
        var c = Rewasd.Import(preset).Config ?? throw new Exception("no keyboard/mouse config imported");
        string path = Path.Combine(Path.GetTempPath(), $"padsuite_vortex_{Guid.NewGuid():N}.ini");
        try { KbConfigLoader.Save(c, path); c = KbConfigLoader.Load(path); }
        finally { File.Delete(path); }
        VerifyAdsOffset(c);
        Require(c.Binds.Any(b => b.Source == 'X' && b.Target == Target.LB)
            && c.Binds.Any(b => b.Source == 'X' && b.Target == Target.RB),
            "X must hold both shoulders");
        Require(c.Layers.Select(l => l.Name).ToHashSet().SetEquals(new[] { "OFF", "ADS", "para" }),
            "preset lost shift layers");
        var state = LayerState(c);
        state.Key[VK.Home] = state.Key['W'] = true;
        MapLayer(c, state, 10);
        Require(ReadPad().sThumbLY == 0 && ReadPad().sThumbRX == 0, "OFF did not disable mapped output");
        state.Key[VK.Home] = false; MapLayer(c, state);
        Require(ReadPad().sThumbLY == 0, "OFF did not persist after key release");
        state.Key[VK.Home] = true; MapLayer(c, state);
        Require(ReadPad().sThumbLY > 30000, "second Home press did not restore base");
        var baseMotion = LayerState(c);
        var paraMotion = LayerState(c); paraMotion.Mouse[4] = true;
        for (int i = 0; i < 40; i++)
        {
            MapLayer(c, baseMotion, 1);
            MapLayer(c, paraMotion, 1);
        }
        Require(paraMotion.StickRX > baseMotion.StickRX, "para lost its horizontal mouse scale");
        paraMotion.Mouse[1] = true; MapLayer(c, paraMotion);
        Require(ReadPad().bLeftTrigger == 255, "RMB from para did not enter ADS");
        paraMotion.Mouse[1] = false; MapLayer(c, paraMotion);
        Require(ReadPad().bLeftTrigger == 0, "RMB release did not leave ADS");
        c.Smooth = 1;
        foreach (int mouseButton in new[] { -1, 1, 4 })
        {
            InputState Sample(float x, float y)
            {
                c.SensX = x;
                c.SensY = y;
                var sample = LayerState(c);
                if (mouseButton >= 0) sample.Mouse[mouseButton] = true;
                KbMapping.Apply(pad, c, sample, new MouseDelta(1, 1, 4));
                Require(Math.Abs(sample.VelX - 25 * x) < .001f
                    && Math.Abs(sample.VelY - 25 * y) < .001f,
                    "instant response still applies extra smoothing");
                return sample;
            }
            var low = Sample(.1f, .1f);
            var highX = Sample(.2f, .1f);
            var highY = Sample(.1f, .2f);
            Require(highX.StickRX > low.StickRX && highX.StickRY == low.StickRY,
                "X sensitivity changed the wrong axes");
            Require(highY.StickRY < low.StickRY && highY.StickRX == low.StickRX,
                "Y sensitivity changed the wrong axes");
        }
    });
Check("current config ADS holds LT and inherits fire, jump, movement, mouse", () => {
    var c = KbConfigLoader.Load(Path.GetFullPath("config.ini"));
    Require(c.Layers.Any(l => l.Name == "ADS" && !l.Toggle && l.Activate.Contains(Src.MouseR)), "ADS hold config missing");
    var s = LayerState(c); s.Mouse[0] = true; s.Key[VK.Space] = s.Key['W'] = true;
    MapLayer(c, s);
    Require(ReadPad().bLeftTrigger == 0, "ADS active before RMB");
    s.Mouse[1] = true;
    for (int i = 0; i < 40; i++) MapLayer(c, s, 1);
    var report = ReadPad();
    Require(report.bLeftTrigger == 255 && report.bRightTrigger == 255, "ADS/fire not simultaneously held");
    Require((report.wButtons & XInput.A) != 0 && report.sThumbLY > 30000 && report.sThumbRX > 0, "ADS lost inherited inputs");
    s.Mouse[1] = false; MapLayer(c, s, 1);
    Require(ReadPad().bLeftTrigger == 0 && ReadPad().bRightTrigger == 255, "RMB release did not restore base");
});
Check("current profile applies linear mouse gain and keeps the ADS offset", () => {
    var c = KbConfigLoader.Load(Path.GetFullPath("config.ini"));
    var state = LayerState(c);
    int dx = c.OneEuroFilter ? 2 : 6;
    for (int i = 0; i < (c.OneEuroFilter ? 40 : 1); i++)
        KbMapping.Apply(pad, c, state, new MouseDelta(dx, -dx, 4));
    var report = ReadPad();
    float transitionGain = c.MouseTransitionMs == 0 ? 1 : Math.Min(1, 4f / c.MouseTransitionMs);
    int expectedX = c.OneEuroFilter
        ? (int)MathF.Round(32767f * (dx * 1000f / 4f) * c.SensX / c.MouseFullPps)
        : (int)MathF.Round(32767f * 6000 * c.SensX / c.MouseVelocityWindowMs / c.MouseFullPps * transitionGain);
    int expectedY = c.OneEuroFilter
        ? (int)MathF.Round(32767f * (dx * 1000f / 4f) * c.SensY / c.MouseFullPps)
        : (int)MathF.Round(32767f * 6000 * c.SensY / c.MouseVelocityWindowMs / c.MouseFullPps * transitionGain);
    Require(Math.Abs(report.sThumbRX - expectedX) <= (c.OneEuroFilter ? 20 : 0)
        && Math.Abs(report.sThumbRY - expectedY) <= (c.OneEuroFilter ? 20 : 0),
        $"expected {expectedX}/{expectedY}, got {report.sThumbRX}/{report.sThumbRY}");
    state = LayerState(c);
    state.Mouse[0] = state.Mouse[1] = true;
    MapLayer(c, state);
    var adsOffset = c.Layers.Single(layer => layer.Name == "ADS").RightStickOffsets
        .Single(offset => offset.Source == Src.MouseL);
    Require(ReadPad().sThumbRY == adsOffset.Y, "linear mouse response changed the ADS offset");
});
Check("hold layer overrides, clears and inherits base bindings", () => {
    var c = new KbConfig { MouseEnabled = false };
    c.Binds.AddRange(new[] { new KbBind(Target.A, 'K'), new KbBind(Target.B, 'B'), new KbBind(Target.X, 'X') });
    var layer = new KbLayer { Name = "hold" }; layer.Activate.Add('L');
    layer.Binds.Add(new KbBind(Target.A, 'M')); layer.Cleared.Add(Target.B); c.Layers.Add(layer);
    var s = LayerState(c); s.Key['K'] = s.Key['B'] = s.Key['X'] = true;
    MapLayer(c, s); Require((ReadPad().wButtons & (XInput.A | XInput.B | XInput.X)) == (XInput.A | XInput.B | XInput.X), "base missing");
    s.Key['L'] = true; MapLayer(c, s);
    Require((ReadPad().wButtons & (XInput.A | XInput.B | XInput.X)) == XInput.X, "override/clear/inheritance failed");
    s.Key['M'] = true; MapLayer(c, s); Require((ReadPad().wButtons & XInput.A) != 0, "layer binding missing");
    s.Key['L'] = false; MapLayer(c, s); Require((ReadPad().wButtons & (XInput.A | XInput.B)) == (XInput.A | XInput.B), "base not restored");
});
Check("toggle layer switches on edges and survives key release", () => {
    var c = new KbConfig { MouseEnabled = false }; c.Binds.Add(new KbBind(Target.A, 'K'));
    var layer = new KbLayer { Name = "toggle", Toggle = true }; layer.Activate.Add('T');
    layer.Binds.Add(new KbBind(Target.A, 'M')); c.Layers.Add(layer);
    var s = LayerState(c); s.Key['K'] = true; s.Key['T'] = true;
    for (int i = 0; i < 10; i++) { MapLayer(c, s); Require((ReadPad().wButtons & XInput.A) == 0, "held toggle flipped repeatedly"); }
    s.Key['T'] = false; s.Key['M'] = true; s.Key['K'] = false; MapLayer(c, s);
    Require((ReadPad().wButtons & XInput.A) != 0, "toggle released layer early");
    s.Key['T'] = true; MapLayer(c, s); Require((ReadPad().wButtons & XInput.A) == 0, "second edge failed to restore base");
});
Check("last active layer takes priority and falls back to earlier layer", () => {
    var c = new KbConfig { MouseEnabled = false };
    var lower = new KbLayer { Name = "lower" }; lower.Activate.Add('L'); lower.Binds.Add(new KbBind(Target.A, 'M'));
    var upper = new KbLayer { Name = "upper" }; upper.Activate.Add('U'); upper.Binds.Add(new KbBind(Target.A, 'N'));
    c.Layers.AddRange(new[] { lower, upper });
    var s = LayerState(c); s.Key['L'] = s.Key['U'] = s.Key['M'] = true;
    MapLayer(c, s); Require((ReadPad().wButtons & XInput.A) == 0, "lower layer overrode upper");
    s.Key['N'] = true; MapLayer(c, s); Require((ReadPad().wButtons & XInput.A) != 0, "upper binding missing");
    s.Key['U'] = false; s.Key['N'] = false; MapLayer(c, s); Require((ReadPad().wButtons & XInput.A) != 0, "lower layer not restored");
});
Check("layer mouse gate clears motion history", () => {
    var c = new KbConfig { MouseNoisePx = 0, MouseNeutralMs = 12 };
    var layer = new KbLayer { Name = "mouse-off", MouseEnabled = false }; layer.Activate.Add('L'); c.Layers.Add(layer);
    var s = LayerState(c);
    for (int i = 0; i < 40; i++) MapLayer(c, s, 2);
    Require(ReadPad().sThumbRX > 0, "base mouse did not move");
    s.Key['L'] = true; MapLayer(c, s, 2); Require(ReadPad().sThumbRX == 0, "layer mouse disable failed");
    s.Key['L'] = false; MapLayer(c, s); Require(ReadPad().sThumbRX == 0 && s.VelX == 0, "old motion returned after leaving layer");
});
Check("one mapping update publishes one complete Xbox report", () => {
    pad.AutoSubmitReport = true; pad.ResetReport(); pad.SubmitReport();
    XInput.Get(pad.UserIndex, out var before);
    var c = new KbConfig { MouseEnabled = false };
    c.Binds.AddRange(new[] { new KbBind(Target.A, 'K'), new KbBind(Target.LT, Src.MouseR), new KbBind(Target.RT, Src.MouseL) });
    var s = LayerState(c); s.Key['W'] = s.Key['D'] = s.Key['K'] = s.Mouse[0] = s.Mouse[1] = true;
    MapLayer(c, s); XInput.Get(pad.UserIndex, out var after);
    uint reports = after.dwPacketNumber - before.dwPacketNumber;
    Console.WriteLine($"  XInput packet increments for one update: {reports}");
    Require(!pad.AutoSubmitReport && reports == 1, $"partial reports were published: {reports}");
    Require(after.Gamepad.bLeftTrigger == 255 && after.Gamepad.bRightTrigger == 255 && (after.Gamepad.wButtons & XInput.A) != 0,
        "completed report lost simultaneous inputs");
});
Check("pause releases every virtual button, trigger and axis", () => {
    var c = new KbConfig { MouseEnabled = false };
    c.Binds.AddRange(new[] { new KbBind(Target.A, 'K'), new KbBind(Target.Up, 'U'), new KbBind(Target.LT, Src.MouseR) });
    var s = LayerState(c); s.Key['K'] = s.Key['U'] = s.Key['W'] = s.Mouse[1] = true; MapLayer(c, s);
    Require(ReadPad().wButtons != 0, "pressed report missing");
    KbMapping.Neutral(pad); var r = ReadPad();
    Require(r.wButtons == 0 && r.bLeftTrigger == 0 && r.bRightTrigger == 0
        && r.sThumbLX == 0 && r.sThumbLY == 0 && r.sThumbRX == 0 && r.sThumbRY == 0, "pause left held inputs");
});
Check("INI empty button section stays intentionally unbound", () => {
    InputProbe.RoundTrip(new KbConfig(), c => Require(c.Binds.Count == 0, "empty bindings restored defaults"));
    InputProbe.Ini("[general]\ntick_ms=4\n", c => Require(c.Binds.Count > 0, "missing buttons section lost defaults"));
});
Check("INI explicit layer NONE remains distinct from inheritance", () => {
    var c = new KbConfig { WalkKey = VK.LShift, MouseAimKey = Src.MouseR };
    c.Layers.Add(new KbLayer { Name = "off", LUp = 0, WalkKey = 0, MouseAimKey = 0, ToggleKey = 0 });
    InputProbe.RoundTrip(c, loaded => {
        var l = loaded.Layers.Single();
        Require(l.LUp == 0 && l.WalkKey == 0 && l.MouseAimKey == 0 && l.ToggleKey == 0 && l.LDown is null,
            "explicit off changed to inherited mapping");
    });
});
Check("INI Unicode layer names preserve activation and bindings", () => {
    var c = new KbConfig(); var layer = new KbLayer { Name = "Прицел" };
    layer.Activate.Add(Src.MouseR); layer.Binds.Add(new KbBind(Target.LT, Src.MouseR)); c.Layers.Add(layer);
    InputProbe.RoundTrip(c, loaded => {
        var l = loaded.Layers.Single();
        Require(l.Name == "Прицел" && l.Activate.SequenceEqual(new[] { Src.MouseR })
            && l.Binds.Contains(new KbBind(Target.LT, Src.MouseR)), "Unicode layer was corrupted");
    });
});
Check("INI nonfinite and excessive settings cannot reach the UI or motion filter", () => {
    foreach (string value in new[] { "NaN", "Infinity", "1e100", "1e30", "-1e30" })
        InputProbe.Ini($"[stick_right]\nsens_x={value}\nsens_y={value}\ncurve={value}\nsmooth={value}\ngame_deadzone={value}\n", c => {
            Require(float.IsFinite(c.SensX) && c.SensX is >= .1f and <= 20
                && float.IsFinite(c.SensY) && c.SensY is >= .1f and <= 20
                && float.IsFinite(c.Curve) && c.Curve is >= .1f and <= 4
                && float.IsFinite(c.Smooth) && c.Smooth is >= .05f and <= 1
                && float.IsFinite(c.GameDeadzone) && c.GameDeadzone is >= 0 and <= .9f, "unsafe setting accepted: " + value);
        });
    InputProbe.Ini("[general]\ntick_ms=-100\n[stick_left]\ndeadzone=2147483647\n[stick_right]\nfull_pps=-1\nnoise_px=-2147483648\n", c =>
        Require(c.TickMs is >= 1 and <= 100 && c.LeftDeadzone is >= 0 and <= 90
            && c.MouseFullPps is >= 100 and <= 8000 && c.MouseNoisePx is >= 0 and <= 20, "unsafe integer setting accepted"));
});
Check("mouse buttons drive stick directions and walk speed", () => {
    var c = new KbConfig { MouseEnabled = false, LUp = Src.MouseX1, WalkKey = Src.MouseR, RRight = Src.MouseX2 };
    KbConfigLoader.MarkConsumed(c);
    Require(c.MouseConsumed[1] && c.MouseConsumed[3] && c.MouseConsumed[4], "mouse stick sources are not consumed");
    var s = LayerState(c); s.Mouse[1] = s.Mouse[3] = s.Mouse[4] = true; MapLayer(c, s); var r = ReadPad();
    Require(r.sThumbLY == 16384 && r.sThumbRX == 32767, "mouse stick/walk mapping ignored");
});
Check("multiple sources of one target are ORed", () => {
    var c = new KbConfig { MouseEnabled = false }; c.Binds.AddRange(new[] { new KbBind(Target.Y, '1'), new KbBind(Target.Y, '2') });
    var s = LayerState(c); s.Key['2'] = true; MapLayer(c, s);
    Require((ReadPad().wButtons & XInput.Y) != 0, "second source of Y ignored");
    s.Key['1'] = true; s.Key['2'] = false; MapLayer(c, s);
    Require((ReadPad().wButtons & XInput.Y) != 0, "source handoff released target");
    s.Key['1'] = false; MapLayer(c, s); Require((ReadPad().wButtons & XInput.Y) == 0, "last source did not release target");
});
Check("captured generic modifiers accept either side and release after both", () => {
    foreach (var (generic, left, right) in new[] { (0x10, VK.LShift, VK.RShift), (0x11, VK.LControl, VK.RControl), (0x12, VK.LMenu, VK.RMenu) }) {
        var c = new KbConfig { MouseEnabled = false }; c.Binds.Add(new KbBind(Target.A, generic)); KbConfigLoader.MarkConsumed(c);
        Require(c.Consumed[left] && c.Consumed[right], "generic modifier does not consume both sides");
        var s = LayerState(c); s.Key[left] = true; MapLayer(c, s); Require((ReadPad().wButtons & XInput.A) != 0, "left modifier ignored");
        s.Key[right] = true; s.Key[left] = false; MapLayer(c, s); Require((ReadPad().wButtons & XInput.A) != 0, "right modifier ignored");
        s.Key[right] = false; MapLayer(c, s); Require((ReadPad().wButtons & XInput.A) == 0, "modifier remained held");
    }
});
Check("left-stick deadzone does not erase full diagonal movement", () => {
    var c = new KbConfig { MouseEnabled = false, LeftDeadzone = 90 }; var s = LayerState(c);
    s.Key['W'] = s.Key['D'] = true; MapLayer(c, s); var r = ReadPad();
    Require(r.sThumbLX == 23170 && r.sThumbLY == 23170, "axis-wise threshold erased a full-length diagonal");
});
Check("radial response preserves direction and equal-speed gain across angles", () => {
    var c = new KbConfig { RadialMouseCurve = true, Curve = 2, GameDeadzone = .15f, MouseMaxDeflection = 80 };
    foreach (float speed in new[] { .01f, .5f, 1f, 3f })
        for (int angle = 0; angle < 360; angle += 15) {
            float a = angle * MathF.PI / 180;
            var v = KbMapping.ShapeMouseVector(speed * MathF.Cos(a), speed * MathF.Sin(a), c, null);
            float expected = .15f + MathF.Pow(Math.Min(speed, 1), 2) * .65f;
            Require(Math.Abs(MathF.Sqrt(v.X * v.X + v.Y * v.Y) - expected) < .00001f, "gain changes with angle");
            Require(Math.Abs(v.X * MathF.Sin(a) - v.Y * MathF.Cos(a)) < .00001f, "angle changed");
        }
    Require(KbMapping.ShapeMouseVector(0, 0, c, null) == (0f, 0f), "neutral has anti-deadzone output");
    c.MouseMaxDeflection = 0;
    Require(KbMapping.ShapeMouseVector(.3f, -.4f, c, null) == (0f, 0f), "zero limit still emits motion");
});
Check("radial custom curve shapes magnitude rather than each component", () => {
    var c = new KbConfig { RadialMouseCurve = true, CustomMouseCurve = true,
        MouseCurve25 = 10, MouseCurve50 = 40, MouseCurve75 = 70 };
    var v = KbMapping.ShapeMouseVector(.3f, -.4f, c, null);
    Require(Math.Abs(v.X - .24f) < .00001f && Math.Abs(v.Y + .32f) < .00001f, "custom curve has wrong magnitude/direction");
});
Check("legacy and imported curves retain per-axis behavior", () => {
    var c = new KbConfig { Curve = 2, GameDeadzone = .1f, MouseMaxDeflection = 70 };
    var v = KbMapping.ShapeMouseVector(.5f, -.25f, c, null);
    Require(Math.Abs(v.X - .25f) < .00001f && Math.Abs(v.Y + .1375f) < .00001f, "legacy curve changed");
    var imported = new RewasdMouseSettings(400, 800, 6, 1, Array.Empty<RewasdCurvePoint>(), Array.Empty<RewasdCurvePoint>());
    v = KbMapping.ShapeMouseVector(.5f, -.25f, c, imported);
    c.RadialMouseCurve = true;
    Require(KbMapping.ShapeMouseVector(.5f, -.25f, c, imported) == v, "radial setting changed imported axes");
});
Check("radial mode runs through the real mapping and stops at center", () => {
    var c = new KbConfig { RadialMouseCurve = true, Smooth = 1, MouseNoisePx = 0, MouseFullPps = 1000 };
    var s = new InputState();
    for (int i = 0; i < 20; i++) KbMapping.Apply(pad, c, s, new MouseDelta(4, 4, 4));
    Require(Math.Abs(s.StickRX - .7071068f) < .0001f && Math.Abs(s.StickRY + .7071068f) < .0001f,
        "diagonal saturation was not circular");
    for (int i = 0; i < 63; i++) KbMapping.Apply(pad, c, s, new MouseDelta(0, 0, 4));
    Require(s.StickRX == 0 && s.StickRY == 0, "radial mapping did not center");
});
Check("mouse tuning options round-trip and legacy profiles keep their mode", () => {
    InputProbe.Ini("[stick_right]\nradial_curve=1\nvelocity_window_ms=24\nuse_imported_mouse=0\n", c => {
        InputProbe.RoundTrip(c, loaded => Require(loaded.RadialMouseCurve && loaded.MouseVelocityWindowMs == 24
            && !loaded.UseImportedMouse, "mouse tuning changed during save/load"));
    });
    InputProbe.Ini("[stick_right]\nmouse=1\n", c => Require(!c.RadialMouseCurve, "legacy profile opted into radial mode"));
});
Check("fast profile improves start, reversal and stop without changing steady gain", () => {
    var current = new KbConfig { TickMs = 2, MouseVelocityWindowMs = 8, MouseNeutralMs = 8, Smooth = 1, MouseFullPps = 1000 };
    var before = new KbConfig { TickMs = 4, MouseVelocityWindowMs = 24, MouseNeutralMs = 12, Smooth = 1, MouseFullPps = 1000 };
    (int Start, int Reverse, int Stop, float Gain) Measure(KbConfig c) {
        var motion = new MouseVelocity();
        int startMs = 0;
        while (motion.X < 900 * c.SensX && startMs < 100) {
            motion.Update(c.TickMs, 0, c.TickMs, true, c);
            startMs += c.TickMs;
        }
        for (int i = 0; i < 50; i++) motion.Update(c.TickMs, 0, c.TickMs, true, c);
        float gain = motion.X;
        int reverseMs = 0;
        while (motion.X >= 0 && reverseMs < 100) {
            motion.Update(-c.TickMs, 0, c.TickMs, true, c);
            reverseMs += c.TickMs;
        }
        for (int i = 0; i < 50; i++) motion.Update(-c.TickMs, 0, c.TickMs, true, c);
        int stopMs = 0;
        while (motion.X != 0 && stopMs < 100) {
            motion.Update(0, 0, c.TickMs, false, c);
            stopMs += c.TickMs;
        }
        return (startMs, reverseMs, stopMs, gain);
    }
    var baseline = Measure(before); var fast = Measure(current);
    Console.WriteLine($"  baseline: 90% start={baseline.Start}ms, reverse={baseline.Reverse}ms, stop={baseline.Stop}ms, velocity={baseline.Gain:F1}");
    Console.WriteLine($"  fast:     90% start={fast.Start}ms, reverse={fast.Reverse}ms, stop={fast.Stop}ms, velocity={fast.Gain:F1}");
    Require(fast.Start <= 8 && fast.Reverse <= 4 && fast.Stop <= 8, "fast profile missed its synthetic response targets");
    Require(fast.Start < baseline.Start && fast.Reverse < baseline.Reverse && fast.Stop < baseline.Stop, "response did not improve");
    Require(Math.Abs(fast.Gain - baseline.Gain) < .001f, "steady motion changed gain");
    // A short baseline must still bridge genuinely sparse sensor counts.
    var sparse = new MouseVelocity();
    for (int i = 0; i < 500; i++) {
        sparse.Update(i % 30 == 0 ? 1 : 0, 0, 2, i % 30 == 0, current);
        if (i > 200) Require(sparse.X is > 12 and < 20, "fast profile interrupted sparse slow motion");
    }
    // Sparse movement has a longer learned stop timeout; do not report the 8 ms target for it.
    int sparseStop = 0;
    while (sparse.X != 0 && sparseStop <= 250) { sparse.Update(0, 0, 2, false, current); sparseStop += 2; }
    Console.WriteLine($"  sparse counts every 60ms: center after {sparseStop}ms from final observation");
    Require(sparse.X == 0 && sparseStop <= 250, "sparse motion did not return to neutral");
});
Check("actual fast-profile feeder reports at 500 Hz", () => {
    var current = new KbConfig { TickMs = 2, LockCursor = false };
    using var engine = new KbEngine { Config = current };
    engine.Start();
    lock (engine.State.Lock) engine.State.Emulating = true;
    Thread.Sleep(2000); engine.Stop();
    Console.WriteLine($"  fast actual reports={engine.FeedReportCount}, mean={engine.FeedMeanIntervalMs:F3}ms, max={engine.FeedMaxIntervalMs:F3}ms");
    Require(engine.FeedReportCount is > 700 and < 1200 && engine.FeedMeanIntervalMs is > 1.7 and < 2.8,
        "500Hz reporting was not sustained on this machine");
});
Check("large raw packets are preserved before mapping", () => {
    var c = new KbConfig(); var state = new InputState();
    using var hooks = new KbHooks(c, state, _ => { });
    var add = typeof(KbHooks).GetMethod("AddRaw", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    add.Invoke(hooks, new object[] { 16000L, -12000L });
    add.Invoke(hooks, new object[] { 24000L, -18000L });
    var delta = hooks.TakeDelta();
    Require(delta.Dx == 40000 && delta.Dy == -30000 && delta.HadMotion == true,
        "large raw displacement was clipped before the velocity mapper");
});
Check("short fast flick saturates rather than dropping mouse input", () => {
    var c = new KbConfig { TickMs = 2, MouseVelocityWindowMs = 8, MouseNeutralMs = 8,
        Smooth = 1, MouseFullPps = 1000, MouseNoisePx = 1 };
    (float Area, float Peak, InputState State) Trace(bool fast) {
        var state = new InputState(); float area = 0, peak = 0;
        for (int i = 0; i < 100; i++) {
            int dx = fast ? (i == 0 ? 100 : 0) : (i < 50 ? 2 : 0);
            KbMapping.Apply(pad, c, state, new MouseDelta(dx, 0, 2));
            area += state.StickRX * 2; peak = Math.Max(peak, state.StickRX);
        }
        return (area, peak, state);
    }
    var fast = Trace(true); var slow = Trace(false);
    Console.WriteLine($"  same 100 counts: fast area={fast.Area:F1} stick-ms, slow area={slow.Area:F1} stick-ms, fast peak={fast.Peak:F1}");
    Require(fast.Peak == 1 && fast.Area < slow.Area * .2f, "expected saturated short flick");
    Require(fast.State.MouseClipRatio > 1 && slow.State.MouseClipRatio == 0, "clip detector confused full output with excess input");
    Require(fast.State.StickRX == 0, "clip warning changed the neutral output");
    for (int i = 0; i < 400; i++) KbMapping.Apply(pad, c, fast.State, new MouseDelta(0, 0, 2));
    Require(fast.State.MouseClipRatio == 0, "clip warning did not expire");
    KbMapping.Apply(pad, c, fast.State, new MouseDelta(100, 0, 2));
    KbMapping.ResetMotion(fast.State);
    Require(fast.State.MouseClipRatio == 0, "pause/gate reset left a clip warning");
});
Check("clip diagnostic follows imported scales and radial geometry", () => {
    var c = new KbConfig();
    Require(KbMapping.MouseInputRatio(.8f, .8f, c, null) < 1, "per-axis input was treated as radial");
    c.RadialMouseCurve = true;
    Require(KbMapping.MouseInputRatio(.8f, .8f, c, null) > 1, "radial diagonal clipping was missed");
    var imported = new RewasdMouseSettings(800, 400, 0, 0, Array.Empty<RewasdCurvePoint>(), Array.Empty<RewasdCurvePoint>());
    Require(Math.Abs(KbMapping.MouseInputRatio(.6f, .2f, c, imported) - 1.2f) < .0001f,
        "imported axis scale was ignored by the clip diagnostic");
});
Check("input message loop remains responsive while the caller is not pumping UI", () => {
    var c = new KbConfig { TickMs = 2, Smooth = 1, MouseVelocityWindowMs = 16, MouseNeutralMs = 16, LockCursor = false };
    using var engine = new KbEngine { Config = c };
    engine.Start();
    lock (engine.State.Lock) engine.State.Emulating = true;
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var hooks = (KbHooks)typeof(KbEngine).GetField("_hooks", flags)!.GetValue(engine)!;
    var dispatcher = (System.Windows.Forms.Control)typeof(KbHooks).GetField("_dispatcher", flags)!.GetValue(hooks)!;
    var inputThread = (Thread)typeof(KbHooks).GetField("_inputThread", flags)!.GetValue(hooks)!;
    var add = typeof(KbHooks).GetMethod("AddRaw", flags)!;
    int caller = Environment.CurrentManagedThreadId, worker = 0;
    using var delivered = new ManualResetEventSlim();
    dispatcher.BeginInvoke(new Action(() => {
        worker = Environment.CurrentManagedThreadId;
        add.Invoke(hooks, new object[] { 80L, 0L });
        delivered.Set();
    }));
    Require(delivered.Wait(1000), "input dispatch waited for the caller UI loop");
    Require(worker != caller && worker == inputThread.ManagedThreadId, "input was processed on the caller thread");
    long before = engine.FeedReportCount;
    Thread.Sleep(100); // Deliberately no Application.DoEvents on the UI/calling thread.
    Require(engine.FeedReportCount > before + 20 && hooks.RawFrames >= 1, "input/feed stopped with the caller UI");
    engine.Stop();
    Require(!inputThread.IsAlive && !hooks.RawRegistered, "input thread or raw registration survived Stop");
    engine.Stop(); // Disposal is idempotent after a clean stop.
});
Check("16ms window bridges a burst-delivery gap that starves an 8ms window", () => {
    int Dropouts(int window) {
        var c = new KbConfig { Smooth = 1, MouseVelocityWindowMs = window, MouseNeutralMs = window };
        var motion = new MouseVelocity(); int drops = 0;
        // One initial 12ms delivery gap, followed by regular 2ms observations.
        for (int tick = 0; tick < 40; tick++) {
            bool arrived = tick == 0 || tick >= 6;
            motion.Update(arrived ? 12 : 0, 0, 2, arrived, c);
            if (tick is > 0 and < 6 && motion.X == 0) drops++;
        }
        return drops;
    }
    int fast = Dropouts(8), balanced = Dropouts(16);
    Console.WriteLine($"  12ms input-delivery gap: 8ms zero reports={fast}, 16ms zero reports={balanced}");
    Require(fast > 0 && balanced == 0, "delivery-gap resilience did not improve");
});
Check("trace summary counts instantaneous clipping rather than the UI warning hold", () => {
    var directory = Directory.CreateTempSubdirectory("PadSuite_trace_");
    try {
        var trace = new InputTrace(directory.FullName, new KbConfig(), 0, 1000);
        long now = Stopwatch.GetTimestamp();
        trace.Observe(now, 2, true, true, true, 10, 80, 0, 1, 0, 10, .25f);
        trace.Observe(now + Stopwatch.Frequency / 500, 2, true, true, false, 11, 0, 0, 0, 0, 0);
        trace.Finish(); trace.WaitForSave();
        Require(!trace.Busy && trace.Error is null && File.Exists(trace.SummaryPath), "trace files were not saved");
        using var summary = JsonDocument.Parse(File.ReadAllText(trace.SummaryPath!));
        Require(summary.RootElement.GetProperty("max_work_ms").GetSingle()==.25f
            && summary.RootElement.GetProperty("process_cpu_ms").GetDouble()>=0
            && summary.RootElement.GetProperty("process_gc_collections").GetArrayLength()==3,
            "trace lost processing cost or process telemetry");
        var root = summary.RootElement;
        Require(root.GetProperty("samples").GetInt32() == 2 && root.GetProperty("clipped_reports").GetInt32() == 1,
            "trace counted a held UI warning as fresh clipping");
        string csv = File.ReadAllText(root.GetProperty("csv_path").GetString()!);
        Require(csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 3 && !csv.Contains("key_code"),
            "trace rows were lost or keyboard data was included");
    } finally { foreach (var file in directory.GetFiles()) file.Delete(); directory.Delete(); }
});
Check("real engine saves a bounded background trace without a UI message pump", () => {
    var directory = Directory.CreateTempSubdirectory("PadSuite_engine_trace_");
    try {
        using var engine = new KbEngine { Config = new KbConfig { TickMs = 2, Smooth = 1, LockCursor = false } };
        engine.Start(); lock (engine.State.Lock) engine.State.Emulating = true;
        engine.StartInputTrace(directory.FullName, 0, 100);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var hooks = (KbHooks)typeof(KbEngine).GetField("_hooks", flags)!.GetValue(engine)!;
        var add = typeof(KbHooks).GetMethod("AddRaw", flags)!;
        for (int i = 0; i < 5; i++) { add.Invoke(hooks, new object[] { 100L, 0L }); Thread.Sleep(10); }
        Thread.Sleep(100); engine.Stop();
        using var summary = JsonDocument.Parse(File.ReadAllText(engine.TraceSummaryPath!));
        var root = summary.RootElement;
        Require(root.GetProperty("samples").GetInt32() >= 20 && root.GetProperty("emulating_samples").GetInt32() >= 20,
            "background trace did not receive real feed reports");
        Require(root.GetProperty("raw_motion_reports").GetInt32() > 0 && root.GetProperty("clipped_reports").GetInt32() > 0,
            "trace lost raw movement or saturation");
    } finally { foreach (var file in directory.GetFiles()) file.Delete(); directory.Delete(); }
});
Check("fast mostly-horizontal mouse movement retains its angle after saturation", () => {
    var c = new KbConfig { Smooth = 1, MouseFullPps = 1000, MouseVelocityWindowMs = 16,
        MouseNeutralMs = 16, RadialMouseCurve = true };
    foreach (int multiplier in new[] { 1, 10, 40 }) {
        var state = new InputState();
        for (int i = 0; i < 50; i++)
            KbMapping.Apply(pad, c, state, new MouseDelta(10 * multiplier, multiplier, 2));
        float angle = MathF.Atan2(-state.StickRY, state.StickRX) * 180 / MathF.PI;
        Require(Math.Abs(angle - 5.710593f) < .001f, $"fast diagonal changed to {angle} degrees");
        Require(Math.Abs(state.StickRX - .9950372f) < .0001f && Math.Abs(state.StickRY + .0995037f) < .0001f,
            "saturated mouse output changed with flick speed");
    }
    var legacy = new KbConfig { Curve = 1 };
    var square = KbMapping.ShapeMouseVector(10, 1, legacy, null);
    var radial = KbMapping.ShapeMouseVector(10, 1, c, null);
    Console.WriteLine($"  10:1 input: per-axis angle={MathF.Atan2(square.Y,square.X)*180/MathF.PI:F2} deg; radial={MathF.Atan2(radial.Y,radial.X)*180/MathF.PI:F2} deg");
    var slow = KbMapping.ShapeMouseVector(.25f, .025f, c, null);
    Require(Math.Abs(slow.X - .25f) < .00001f && Math.Abs(slow.Y - .025f) < .00001f,
        "radial limit changed slow linear mouse gain");
});
Check("main packets plus tiny corrections do not collapse the velocity window", () => {
    var c = new KbConfig { Smooth = 1, MouseVelocityWindowMs = 16, MouseNeutralMs = 16 };
    var motion = new MouseVelocity(); int zeros = 0; float low = float.MaxValue, high = 0;
    for(int i=0;i<400;i++) {
        int dx = i%10==0 ? 40 : i%10==1 ? 1 : 0;
        motion.Update(dx,0,2,dx!=0,c);
        if(i>80) { if(motion.X==0)zeros++;low=Math.Min(low,motion.X);high=Math.Max(high,motion.X); }
    }
    Console.WriteLine($"  20ms main + 2ms correction cadence: zeros={zeros}, velocity={low:F1}..{high:F1}");
    Require(zeros==0 && low>1900 && high<2200,"correction packets caused repeated stalls or large gain jumps");
    // A genuinely faster stream must still return to the configured low-latency window.
    for(int i=0;i<150;i++)motion.Update(4,0,2,true,c);
    Require(Math.Abs(motion.X-2000)<1,"faster sustained stream kept a stale velocity gain");
    int stop=0;while(motion.X!=0 && stop<100){motion.Update(0,0,2,false,c);stop+=2;}
    Require(stop==16,$"faster sustained stream retained a {stop}ms window");
    // A new high-rate stream made entirely of tiny counts is not dismissed as correction noise.
    motion.Reset();
    for(int i=0;i<100;i++)motion.Update(i%10==0?40:i%10==1?1:0,0,2,i%10<=1,c);
    for(int i=0;i<150;i++)motion.Update(1,0,2,true,c);
    Require(Math.Abs(motion.X-500)<1,"sustained one-count packets lost their gain");
    stop=0;while(motion.X!=0 && stop<100){motion.Update(0,0,2,false,c);stop+=2;}
    Require(stop==16,"one-count stream did not recover the configured stop time");
});
Check("separate bursts 200ms apart keep startup gain despite tiny correction packets", () => {
    var c = new KbConfig { Smooth = 1, MouseVelocityWindowMs = 16, MouseNeutralMs = 16 };
    var motion = new MouseVelocity();float first=0;
    for(int cycle=0;cycle<5;cycle++) {
        motion.Update(20,0,2,true,c);
        if(cycle==0)first=motion.X;
        else Require(Math.Abs(motion.X-first)<.001f,"separate gestures were mistaken for packet cadence");
        motion.Update(1,0,2,true,c);
        for(int i=0;i<98;i++)motion.Update(0,0,2,false,c);
    }
});
Check("finite transitions preserve short gesture area, steady gain and exact stop", () => {
    var filter = new StickTransitionFilter();
    double area = 0; float last = 0;
    for (int i = 0; i < 15; i++) {
        float target = i < 5 ? .83f : 0;
        var v = filter.Update(target, 0, 2, 6);
        area += v.X * 2;
        Require(v.X >= 0 && v.X <= .830001f && Math.Abs(v.X-last) <= .277f, "transition overshot or stepped abruptly");
        if (i == 2) Require(Math.Abs(v.X-.83f)<1e-6, "target not reached within 6ms");
        if (i >= 7) Require(v.X==0, "transition left a drifting tail after 6ms");
        last=v.X;
    }
    Require(Math.Abs(area-8.3)<.0001, $"short gesture lost integrated gain: {area}");
});
Check("finite vector transitions reverse within 6ms without overshoot", () => {
    var filter = new StickTransitionFilter();
    for (int i=0;i<20;i++)filter.Update(.6f,.8f,2,6);
    var v = filter.Update(-.6f,-.8f,2,6);
    Require(v.X>0 && v.X<.6f, "reversal was instantaneous");
    v=filter.Update(-.6f,-.8f,2,6);
    Require(v.X<0 && v.Y<0, "reversal delayed past 4ms");
    v=filter.Update(-.6f,-.8f,2,6);
    Require(Math.Abs(v.X+.6f)<1e-6 && Math.Abs(v.Y+.8f)<1e-6, "reversal not settled within 6ms");
});
Check("finite transitions handle irregular intervals, reset, bypass and long stalls", () => {
    var filter = new StickTransitionFilter();
    foreach(float dt in new[]{.7f,1.3f,3.2f,2.1f,.9f,4.4f}) {
        var v=filter.Update(.3f,-.4f,dt,6);
        Require(v.X>=0 && v.X<=.300001f && v.Y<=0 && v.Y>=-.400001f,"irregular timeline overshot");
    }
    filter.Reset();
    Require(filter.Update(0,0,2,6)==(0,0),"reset kept a mouse tail");
    Require(filter.Update(.7f,-.2f,2,0)==(.7f,-.2f),"disabled filter changed legacy output");
    Require(filter.Update(.7f,-.2f,20,6)==(.7f,-.2f),"long interval kept stale output");
    Require(filter.Update(0,0,20,6)==(0,0),"long idle did not center");
});
Check("real mapping interpolates only mouse and immediately clears a disabled gate", () => {
    var c = new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16,
        MouseFullPps=1000, MouseTransitionMs=6, SensX=.83f, SensY=.83f, RRight='D' };
    var s = new InputState();
    KbMapping.Apply(pad,c,s,new MouseDelta(6,0,2));
    float first=s.StickRX;
    Require(Math.Abs(first-.10375f)<1e-6,"mouse did not ramp on first report");
    KbMapping.Apply(pad,c,s,new MouseDelta(0,0,2));
    KbMapping.Apply(pad,c,s,new MouseDelta(0,0,2));
    Require(Math.Abs(s.StickRX-.31125f)<1e-6,"steady mouse gain changed");
    c.MouseEnabled=false;s.Key['D']=true;
    KbMapping.Apply(pad,c,s,new MouseDelta(0,0,2));
    Require(s.StickRX==1,"mouse interpolation delayed keyboard stick direction");
    s.Key['D']=false;c.MouseEnabled=true;
    KbMapping.Apply(pad,c,s,new MouseDelta(6,0,2));
    Require(Math.Abs(s.StickRX-first)<1e-6,"disabled mouse gate retained interpolation history");
    KbMapping.ResetMotion(s);
    KbMapping.Apply(pad,c,s,new MouseDelta(0,0,2));
    Require(s.StickRX==0,"pause reset retained interpolation history");
});
Check("interpolation leaves ADS relative commands immediate and nonaccumulating", () => {
    var c=ImportedAds();c.MouseTransitionMs=6;VerifyAdsOffset(c);
});
Check("transition option round-trips, clamps and preserves legacy defaults", () => {
    InputProbe.Ini("[stick_right]\ntransition_ms=6\n",c=>InputProbe.RoundTrip(c,loaded=>
        Require(loaded.MouseTransitionMs==6,"transition option lost on save")));
    InputProbe.Ini("[stick_right]\ntransition_ms=900\n",c=>Require(c.MouseTransitionMs==16,"upper bound not clamped"));
    InputProbe.Ini("[stick_right]\ntransition_ms=-4\n",c=>Require(c.MouseTransitionMs==0,"lower bound not clamped"));
    InputProbe.Ini("[stick_right]\n",c=>Require(c.MouseTransitionMs==0,"legacy profile enabled a new filter"));
});
Check("steady transition processing allocates no per-report memory", () => {
    var filter = new StickTransitionFilter();
    for(int i=0;i<100;i++)filter.Update(i%2==0?.2f:.8f,0,2,6);
    long before=GC.GetAllocatedBytesForCurrentThread();
    for(int i=0;i<10000;i++)filter.Update(i%2==0?.2f:.8f,0,2,6);
    Require(GC.GetAllocatedBytesForCurrentThread()==before,"transition allocated in the feed loop");
});
Check("second 20ms packet learns cadence without losing the first displacement", () => {
    var c = new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16 };
    var motion = new MouseVelocity();
    motion.Update(8,0,2,true,c);
    for(int i=0;i<9;i++)motion.Update(0,0,2,false,c);
    motion.Update(8,0,2,true,c);
    Require(Math.Abs(motion.X-400)<.001f,$"learning cadence lost displacement or kept startup gain: {motion.X}");
    for(int i=0;i<100;i++) {
        bool packet=i%10==9;
        motion.Update(packet?8:0,0,2,packet,c);
        Require(Math.Abs(motion.X-400)<.001f,$"continuous small movement dropped at {i}: {motion.X}");
    }
});
Check("expanding a velocity window preserves already received displacement", () => {
    var c = new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16 };
    var motion=new MouseVelocity();
    for(int i=0;i<40;i++)motion.Update(2,0,2,true,c);
    c.MouseVelocityWindowMs=40;
    motion.Update(2,0,2,true,c);
    Require(Math.Abs(motion.X-1000)<.001f,$"larger window caused an artificial speed dip: {motion.X}");
});
Check("retained adaptive history does not extend a high-rate stream stop time", () => {
    var c = new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16 };
    var motion=new MouseVelocity();
    for(int i=0;i<100;i++)motion.Update(2,0,2,true,c);
    for(int i=0;i<8;i++)motion.Update(0,0,2,false,c);
    Require(motion.X==0,"retained history delayed the configured 16ms stop");
    for(int i=0;i<200;i++)motion.Update(0,0,2,false,c);
    motion.Update(8,0,2,true,c);
    Require(Math.Abs(motion.X-500)<.001f,"retained samples leaked into a separate gesture");
});
Check("batched constant speed stays stable across alternating 18ms and 22ms delivery", () => {
    var c=new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16 };
    var motion=new MouseVelocity();
    for(int i=0;i<100;i++)motion.Update(i%10==0?20:0,0,2,i%10==0,c);
    int elapsed=0,cycle=0;float low=float.MaxValue, high=0;
    for(int i=0;i<500;i++) {
        elapsed+=2;
        int period=cycle%2==0?18:22;
        bool packet=elapsed>=period;
        motion.Update(packet?elapsed:0,0,2,packet,c);
        if(packet){elapsed=0;cycle++;}
        if(i>50){low=Math.Min(low,motion.X);high=Math.Max(high,motion.X);}
    }
    Console.WriteLine($"  jittered batch delivery: velocity={low:F1}..{high:F1} counts/s");
    Require(low>=960 && high<=1040,"delivery jitter changed constant mouse speed");
});
Check("batched stream stops smoothly at its existing 40ms deadline", () => {
    var c=new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16 };
    var motion=new MouseVelocity();
    for(int i=0;i<=200;i++)motion.Update(i%10==0?20:0,0,2,i%10==0,c);
    float previous=motion.X,maxStep=0;
    for(int i=1;i<=20;i++) {
        motion.Update(0,0,2,false,c);
        Require(motion.X>=0 && motion.X<=previous+.001f,"stop reversed or accelerated the camera");
        maxStep=Math.Max(maxStep,previous-motion.X);previous=motion.X;
    }
    Require(motion.X==0 && maxStep<=101,$"stop tail survived or had a large edge: {motion.X}/{maxStep}");
    for(int i=0;i<150;i++){motion.Update(0,0,2,false,c);Require(motion.X==0,"prediction revived stopped motion");}
});
Check("batched velocity prediction resets and applies axis sensitivity once", () => {
    var c=new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16, SensX=.83f, SensY=.83f };
    var motion=new MouseVelocity();
    for(int i=0;i<200;i++)motion.Update(i%10==0?20:0,i%10==0?10:0,2,i%10==0,c);
    Require(Math.Abs(motion.X-830)<.001f && Math.Abs(motion.Y-415)<.001f,"packet prediction changed steady axis gains");
    motion.Reset();motion.Update(0,0,2,false,c);
    Require(motion.X==0 && motion.Y==0,"reset left a prediction tail");
    motion.Update(8,0,2,true,c);
    Require(Math.Abs(motion.X-415)<.001f,"reset changed first packet response");
});
Check("remembered delivery cadence bridges the first gap after a gesture pause", () => {
    var c=new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16, SensX=.83f };
    var motion=new MouseVelocity();
    for(int i=0;i<=200;i++)motion.Update(i%10==0?20:0,0,2,i%10==0,c);
    for(int i=0;i<150;i++)motion.Update(0,0,2,false,c);
    Require(motion.X==0,"camera drifted during gesture pause");
    motion.Update(20,0,2,true,c);
    Require(Math.Abs(motion.X-830)<.001f,"first remembered-cadence packet lost steady velocity");
    for(int i=0;i<19;i++) {
        bool packet=i==9;
        motion.Update(packet?20:0,0,2,packet,c);
        Require(Math.Abs(motion.X-830)<.001f,$"resumed movement stalled or changed gain at {i}: {motion.X}");
    }
});
Check("one resumed batched packet stops by the learned 40ms deadline", () => {
    var c=new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16 };
    var motion=new MouseVelocity();
    for(int i=0;i<=200;i++)motion.Update(i%10==0?20:0,0,2,i%10==0,c);
    for(int i=0;i<150;i++)motion.Update(0,0,2,false,c);
    motion.Update(20,0,2,true,c);
    float previous=motion.X;
    for(int i=0;i<20;i++) {
        motion.Update(0,0,2,false,c);
        Require(motion.X>=0 && motion.X<=previous+.001f,"bootstrap stop accelerated or reversed");
        previous=motion.X;
    }
    Require(motion.X==0,"bootstrap extended the learned 40ms stop deadline");
});
Check("a sustained fast stream discards stale slow-delivery memory", () => {
    var c=new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16 };
    var motion=new MouseVelocity();
    for(int i=0;i<=200;i++)motion.Update(i%10==0?20:0,0,2,i%10==0,c);
    for(int i=0;i<150;i++)motion.Update(2,0,2,true,c);
    for(int i=0;i<8;i++)motion.Update(0,0,2,false,c);
    Require(motion.X==0,"fast stream kept a slow delivery stop deadline");
    for(int i=0;i<150;i++)motion.Update(0,0,2,false,c);
    motion.Update(8,0,2,true,c);
    Require(Math.Abs(motion.X-500)<.001f,"fast stream kept stale bootstrap normalization");
});
Check("sparse one-count motion does not train device delivery memory and reset clears it", () => {
    var c=new KbConfig { Smooth=1, MouseVelocityWindowMs=16, MouseNeutralMs=16 };
    var motion=new MouseVelocity();
    for(int i=0;i<300;i++)motion.Update(i%30==0?1:0,0,2,i%30==0,c);
    for(int i=0;i<200;i++)motion.Update(0,0,2,false,c);
    motion.Update(8,0,2,true,c);
    Require(Math.Abs(motion.X-500)<.001f,"count quantization was mistaken for slow device delivery");
    for(int i=0;i<=200;i++)motion.Update(i%10==0?20:0,0,2,i%10==0,c);
    motion.Reset();motion.Update(8,0,2,true,c);
    Require(Math.Abs(motion.X-500)<.001f,"reset retained timing from the previous input session");
});
Check("per-layer mouse sens overrides work without imported mouse and survive INI round-trip", () => {
    var c = KbConfigLoader.Load(Path.GetFullPath("config.ini"));
    Require(!c.Consumed['0'], "physical 0 key leaked into Consumed");
    var baseState = LayerState(c);
    var paraState = LayerState(c);
    paraState.Mouse[4] = true; // X2 -> layer.para
    for (int i = 0; i < 16; i++)
    {
        KbMapping.Apply(pad, c, baseState, new MouseDelta(1, 0, 2));
        KbMapping.Apply(pad, c, paraState, new MouseDelta(1, 0, 2));
    }
    Require(paraState.VelX > baseState.VelX * 10f && paraState.StickRX > baseState.StickRX * 2f,
        $"para layer sens_x override did not boost X: base={baseState.StickRX}/{baseState.VelX}, para={paraState.StickRX}/{paraState.VelX}");
    paraState.Key[VK.OemPlus] = true; // EQUAL -> OFF
    KbMapping.Apply(pad, c, paraState, new MouseDelta(0, 0, 2));
    Require(paraState.Passthrough && paraState.ShiftId == 1, "EQUAL in para did not enter OFF");

    var custom = new KbConfig { UseImportedMouse = false, MouseVelocityWindowMs = 16, MouseNeutralMs = 16, Smooth = 1, MouseFullPps = 1000 };
    var lay = new KbLayer { Name = "Sniper", SensX = 0.5f, SensY = 0.4f, Curve = 2.0f, MaxDeflection = 60 };
    lay.Activate.Add(Src.MouseR);
    custom.Layers.Add(lay);
    InputProbe.RoundTrip(custom, loaded => {
        var l = loaded.Layers.Single();
        Require(l.SensX == 0.5f && l.SensY == 0.4f && l.Curve == 2.0f && l.MaxDeflection == 60,
            "layer mouse overrides lost in INI round-trip");
        var st = LayerState(loaded);
        st.Mouse[1] = true;
        for (int i = 0; i < 20; i++) KbMapping.Apply(pad, loaded, st, new MouseDelta(20, 0, 2));
        Require(Math.Abs(st.StickRX - 0.6f) < 0.001f, $"layer max_deflection ignored: {st.StickRX}");
    });
});
Check("releasing RMB while X2 is held returns from ADS to para instead of base", () => {
    var c = KbConfigLoader.Load(Path.GetFullPath("config.ini"));
    var s = LayerState(c);
    s.Mouse[4] = true; // press X2 -> para (3)
    MapLayer(c, s);
    Require(s.ShiftId == 3, $"expected ShiftId=3 (para), got {s.ShiftId}");
    s.Mouse[1] = true; // press RMB -> ADS (2)
    MapLayer(c, s);
    Require(s.ShiftId == 2 && ReadPad().bLeftTrigger == 255, $"expected ShiftId=2 (ADS), got {s.ShiftId}");
    s.Mouse[1] = false; // release RMB while X2 still held -> para (3)
    MapLayer(c, s);
    Require(s.ShiftId == 3 && ReadPad().bLeftTrigger == 0, $"expected return to para (3), got {s.ShiftId}");
    s.Mouse[4] = false; // release X2 -> base (0)
    MapLayer(c, s);
    Require(s.ShiftId == 0, $"expected return to base (0), got {s.ShiftId}");
});
Check("hooks prevent toggle auto-repeat, passthrough leaks, and stuck keys on state transitions", () => {
    var c = KbConfigLoader.Load(Path.GetFullPath("config.ini"));
    var s = new InputState();
    using var hooks = new KbHooks(c, s, _ => { });
    // ToggleKey auto-repeat: two WM_KEYDOWNs toggle only once; WM_KEYUP is consumed.
    Require(InputProbe.Key(hooks, KbNative.WM_KEYDOWN, VK.F12) == 1 && s.Emulating, "F12 down did not enable");
    Require(InputProbe.Key(hooks, KbNative.WM_KEYDOWN, VK.F12) == 1 && s.Emulating, "F12 auto-repeat flipped Emulating");
    Require(InputProbe.Key(hooks, KbNative.WM_KEYUP, VK.F12) == 1 && s.Emulating, "F12 up was not consumed");

    // In OFF (Passthrough, ShiftId=1), RMB/X2 pass through, while HOME/EQUAL are consumed.
    s.Passthrough = true; s.ShiftId = 1;
    Require(InputProbe.Mouse(hooks, KbNative.WM_RBUTTONDOWN) == 0, "RMB was swallowed in OFF passthrough");
    Require(InputProbe.Mouse(hooks, KbNative.WM_RBUTTONUP) == 0, "RMB up was swallowed in OFF passthrough");
    Require(InputProbe.Mouse(hooks, KbNative.WM_XBUTTONDOWN, data: 2u << 16) == 0, "X2 was swallowed in OFF passthrough");
    Require(InputProbe.Mouse(hooks, KbNative.WM_XBUTTONUP, data: 2u << 16) == 0, "X2 up was swallowed in OFF passthrough");
    Require(InputProbe.Key(hooks, KbNative.WM_KEYDOWN, VK.Home) == 1, "HOME was not consumed in OFF");
    Require(InputProbe.Key(hooks, KbNative.WM_KEYUP, VK.Home) == 1, "HOME up was not consumed");

    // Paired suppression: W pressed in OFF must pass WM_KEYUP even after returning to Base.
    Require(InputProbe.Key(hooks, KbNative.WM_KEYDOWN, 'W') == 0, "W down in OFF was swallowed");
    s.Passthrough = false; s.ShiftId = 0;
    Require(InputProbe.Key(hooks, KbNative.WM_KEYUP, 'W') == 0, "W up got swallowed after leaving OFF (stuck key)");

    // Conversely, W pressed while Emulating must consume WM_KEYUP even after F12 pause.
    Require(InputProbe.Key(hooks, KbNative.WM_KEYDOWN, 'W') == 1, "W down in base was not consumed");
    s.Emulating = false;
    Require(InputProbe.Key(hooks, KbNative.WM_KEYUP, 'W') == 1, "W up leaked after pause");
});
Check("per-axis reversal flips X without wiping steady vertical recoil pull", () => {
    var c = new KbConfig { Smooth = 1, MouseVelocityWindowMs = 16, MouseNeutralMs = 16, MouseNoisePx = 0 };
    var m = new MouseVelocity();
    for (int i = 0; i < 10; i++) m.Update(10, 4, 2, true, c);
    float steadyY = m.Y;
    Require(m.X > 4000 && steadyY > 1500, $"unexpected initial velocity: {m.X}, {steadyY}");
    m.Update(-10, 4, 2, true, c);
    m.Update(-10, 4, 2, true, c);
    Require(m.X < 0, $"X did not reverse promptly: {m.X}");
    Require(Math.Abs(m.Y - steadyY) < 1f, $"horizontal strafe reversal wiped vertical velocity: {m.Y} vs {steadyY}");
});
Check("flick carry preserves bounded overflow and cancels immediately on reversal", () => {
    var c = new KbConfig { Smooth = 1, MouseVelocityWindowMs = 16, MouseNeutralMs = 16, MouseFullPps = 1000,
        MouseNoisePx = 0, MouseFlickCarryMs = 16, RadialMouseCurve = true };
    var unsat = new InputState();
    for (int i = 0; i < 20; i++) KbMapping.Apply(pad, c, unsat, new MouseDelta(1, 0, 2));
    Require(Math.Abs(unsat.StickRX - 0.5f) < 0.001f, $"carry altered unsaturated motion: {unsat.StickRX}");

    var s = new InputState();
    for (int i = 0; i < 8; i++) KbMapping.Apply(pad, c, s, new MouseDelta(8, 0, 2)); // 4000 px/s -> excess!
    double area = 0;
    for (int i = 0; i < 30; i++) { KbMapping.Apply(pad, c, s, new MouseDelta(0, 0, 2)); area += s.StickRX * 2; }
    Require(area > 16 && s.StickRX == 0, $"carry did not drain extra area or did not stop: area={area}, rx={s.StickRX}");

    var rev = new InputState();
    for (int i = 0; i < 8; i++) KbMapping.Apply(pad, c, rev, new MouseDelta(8, 0, 2));
    KbMapping.Apply(pad, c, rev, new MouseDelta(-4, 0, 2));
    KbMapping.Apply(pad, c, rev, new MouseDelta(-4, 0, 2));
    Require(rev.StickRX < 0, $"reversal did not cancel remaining flick carry: {rev.StickRX}");

    KbMapping.ResetMotion(rev);
    KbMapping.Apply(pad, c, rev, new MouseDelta(0, 0, 2));
    Require(rev.StickRX == 0, "ResetMotion retained flick carry");

    InputProbe.Ini("[stick_right]\nflick_carry_ms=20\n", loaded =>
        InputProbe.RoundTrip(loaded, rt => Require(rt.MouseFlickCarryMs == 20, "flick_carry_ms lost in round-trip")));
});
Check("PadEngine accumulates sub-pixel stick motion and ref-counts dual key bindings", () => {
    var prof = new PadProfile { StickDeadzone = 0, RightStickSens = 1.5f };
    prof.Set(Gp.A, Act.Key, 0x7E); // F15
    prof.Set(Gp.B, Act.Key, 0x7E); // F15
    using var pe = new PadEngine();
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
    var press = typeof(PadEngine).GetMethod("Press", flags)!;
    var release = typeof(PadEngine).GetMethod("Release", flags)!;
    var heldKeys = (Dictionary<int, int>)typeof(PadEngine).GetField("_heldKeys", flags)!.GetValue(pe)!;
    press.Invoke(pe, new object[] { Gp.A, prof });
    press.Invoke(pe, new object[] { Gp.B, prof });
    Require(heldKeys.TryGetValue(0x7E, out int cnt) && cnt == 2, "dual binding ref-count did not reach 2");
    release.Invoke(pe, new object[] { Gp.A });
    Require(heldKeys.TryGetValue(0x7E, out cnt) && cnt == 1, "releasing A dropped B's held key early");
    release.Invoke(pe, new object[] { Gp.B });
    Require(!heldKeys.ContainsKey(0x7E), "releasing last button did not clear held key");

    var move = typeof(PadEngine).GetMethod("Move", flags)!;
    object[] args = new object[] { (short)10923, (short)0, 1.5f, 0, 0f, 0f }; // ~0.50003 px per tick
    move.Invoke(pe, args);
    float remAfter1 = (float)args[4];
    Require(remAfter1 is > 0.49f and < 0.51f, $"sub-pixel remainder lost on tick 1: {remAfter1}");
    move.Invoke(pe, args);
    float remAfter2 = (float)args[4];
    Require(remAfter2 < 0.02f, $"sub-pixel remainder did not carry into tick 2: {remAfter2}");
});
Check("raw input stays latched across stillness and ignores injected cursor warps", () => {
    var c = new KbConfig { AllowInjected = false };
    var s = new InputState();
    using var hooks = new KbHooks(c, s, _ => { });
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var addRaw = typeof(KbHooks).GetMethod("AddRaw", flags)!;
    addRaw.Invoke(hooks, new object[] { 5L, 0L });
    var takeDelta = typeof(KbHooks).GetMethod("TakeDelta", flags, new[] { typeof(bool).MakeByRefType() })!;
    object[] args = new object[] { false };
    takeDelta.Invoke(hooks, args);
    Require((bool)args[0], "raw input did not latch");
    // Within 500ms of a raw packet, lock-free MsProc fast path ignores WM_MOUSEMOVE.
    InputProbe.Mouse(hooks, KbNative.WM_MOUSEMOVE, 100, 100, 0);
    InputProbe.Mouse(hooks, KbNative.WM_MOUSEMOVE, 300, 200, 0);
    var fast = (MouseDelta)takeDelta.Invoke(hooks, args)!;
    Require((bool)args[0] && fast.Dx == 0 && fast.Dy == 0, "lock-free MsProc did not skip WM_MOUSEMOVE while raw is fresh");
    var lastRawTick = typeof(KbHooks).GetField("_lastRawTickMs", flags)!;
    lastRawTick.SetValue(hooks, (long)lastRawTick.GetValue(hooks)! - 600);
    InputProbe.Mouse(hooks, KbNative.WM_MOUSEMOVE, 100, 100, KbNative.LLMHF_INJECTED);
    InputProbe.Mouse(hooks, KbNative.WM_MOUSEMOVE, 600, 400, KbNative.LLMHF_INJECTED);
    var d = (MouseDelta)takeDelta.Invoke(hooks, args)!;
    Require((bool)args[0] && d.Dx == 0 && d.Dy == 0, "injected cursor warp leaked into fallback or broke raw latch");
    InputProbe.Mouse(hooks, KbNative.WM_MOUSEMOVE, 600, 400, 0);
    InputProbe.Mouse(hooks, KbNative.WM_MOUSEMOVE, 610, 400, 0);
    var fbField = typeof(KbHooks).GetField("_fallbackMotionStartMs", flags)!;
    long started = (long)fbField.GetValue(hooks)!;
    Require(started != 0, "non-injected cursor motion without raw input did not start fallback timer");
    fbField.SetValue(hooks, started - 2100);
    takeDelta.Invoke(hooks, args);
    Require(!(bool)args[0], "sustained cursor motion without raw input did not fall back after 2s");
});
Check("per-axis reversal clears old history even after instant sign flip and ignores 1-count blips", () => {
    var c = new KbConfig { Smooth = 1, MouseVelocityWindowMs = 16, MouseNeutralMs = 16, MouseNoisePx = 0 };
    var m = new MouseVelocity();
    for (int i = 0; i < 8; i++) m.Update(10, 0, 2, true, c);
    m.Update(-80, 0, 2, true, c);
    Require(m.X < 0, "first large opposite packet did not flip velocity");
    m.Update(-4, 0, 2, true, c);
    Require(Math.Abs(m.X - (-21000f)) < 1f, $"post-reversal velocity was diluted or un-cleared: {m.X}");

    m.Reset();
    for (int i = 0; i < 6; i++) m.Update(10, 0, 2, true, c);
    m.Update(-1, 0, 2, true, c);
    m.Update(2, 0, 2, true, c);
    m.Update(2, 0, 2, true, c);
    Require(m.X > 2000f, $"single 1-count opposite blip cleared valid history: {m.X}");
});
Check("remembered 20ms cadence single packet trims overshoot and stops at 40ms", () => {
    var c = new KbConfig { Smooth = 1, MouseVelocityWindowMs = 16, MouseNeutralMs = 16, MouseNoisePx = 0 };
    var m = new MouseVelocity();
    for (int i = 0; i < 100; i++) m.Update(i % 10 == 0 ? 20 : 0, 0, 2, i % 10 == 0, c);
    for (int i = 0; i < 150; i++) m.Update(0, 0, 2, false, c);
    double area = 0;
    m.Update(10, 0, 2, true, c);
    area += m.X * 0.002;
    float at30ms = 0;
    for (int i = 1; i <= 25; i++)
    {
        m.Update(0, 0, 2, false, c);
        area += m.X * 0.002;
        if (i == 15) at30ms = m.X;
    }
    Require(Math.Abs(at30ms - 125f) < 1f && area < 15.0 && m.X == 0,
        $"unexpected bootstrap overshoot: at30ms={at30ms}, area={area:F2}, X={m.X}");
});
Check("FlickCarryFilter radial mode cancels orthogonal cross-talk after flick", () => {
    var carry = new FlickCarryFilter();
    for (int i = 0; i < 10; i++) carry.Update(3f, 0f, 2f, 16, true);
    var res = carry.Update(0f, 0.5f, 2f, 16, true);
    Require(Math.Abs(res.X) < 1e-6f && Math.Abs(res.Y - 0.5f) < 1e-6f,
        $"orthogonal move leaked horizontal carry: ({res.X}, {res.Y})");
});
Check("PadEngine MoveStep uses radial deadzone and dt scaling", () => {
    var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
    var move = typeof(PadEngine).GetMethod("MoveStep", flags)!;
    // Diagonal (6000, 6000) has magnitude ~8485 > 7849 deadzone, so radial deadzone produces motion.
    object[] args = new object[] { (short)6000, (short)6000, 10f, 7849, 4f, 0f, 0f };
    move.Invoke(null, args);
    float rx4 = (float)args[5];
    object[] args8 = new object[] { (short)6000, (short)6000, 10f, 7849, 8f, 0f, 0f };
    move.Invoke(null, args8);
    float rx8 = (float)args8[5];
    Require(rx4 > 0.1f && Math.Abs(rx8 - 2f * rx4) < 0.01f,
        $"radial deadzone or dt scaling failed: rx4={rx4}, rx8={rx8}");
});
Check("event-driven wakeup delivers raw delta before a long 50ms timer deadline and measures QPC gap", () => {
    var c = new KbConfig { TickMs = 50, LockCursor = false, Smooth = 1, MouseNoisePx = 0 };
    using var engine = new KbEngine { Config = c };
    engine.Start();
    lock (engine.State.Lock) engine.State.Emulating = true;
    Thread.Sleep(70); // allow first 50ms cycle to enter WaitUntil
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var hooks = (KbHooks)typeof(KbEngine).GetField("_hooks", flags)!.GetValue(engine)!;
    var addRaw = typeof(KbHooks).GetMethod("AddRaw", flags)!;
    long before = engine.FeedReportCount;
    var sw = Stopwatch.StartNew();
    addRaw.Invoke(hooks, new object[] { 10L, 0L });
    Thread.Sleep(2);
    addRaw.Invoke(hooks, new object[] { 10L, 0L });
    bool woke = SpinWait.SpinUntil(() => engine.FeedReportCount > before && engine.State.StickRX > 0, 20);
    long elapsedMs = sw.ElapsedMilliseconds;
    engine.Stop();
    Require(woke && elapsedMs < 20, $"feeder did not wake early on raw input: woke={woke}, elapsed={elapsedMs}ms");

    // Direct QPC RawGapMs check on KbHooks.
    var st = new InputState();
    using var h2 = new KbHooks(c, st, _ => { });
    addRaw.Invoke(h2, new object[] { 5L, 0L });
    Thread.Sleep(3);
    addRaw.Invoke(h2, new object[] { 5L, 0L });
    var takeDelta = typeof(KbHooks).GetMethod("TakeDelta", flags, new[] { typeof(bool).MakeByRefType() })!;
    object[] args = new object[] { false };
    var delta = (MouseDelta)takeDelta.Invoke(h2, args)!;
    Require(delta.RawGapMs is > 1f and < 25f, $"unexpected QPC RawGapMs: {delta.RawGapMs}");
});
Check("One Euro mode preserves 800 DPI gain, conserves flicks, reverses fast, prevents micro-twitch spikes, and keeps diagonal/axis independence", () => {
    var oe = new KbConfig {
        OneEuroFilter = true, OneEuroMinCutoff = 10f, OneEuroBeta = 0.025f,
        Smooth = 1, MouseFullPps = 1000, MouseNoisePx = 0, MouseNeutralMs = 16, RadialMouseCurve = true
    };
    var m = new MouseVelocity();
    // Steady gain across 80..4000 px/s at 1000 Hz (dt=1ms) and 500 Hz (dt=2ms)
    foreach (float dt in new[] { 1f, 2f })
    {
        foreach (int trueV in new[] { 80, 200, 500, 1000, 4000 })
        {
            m.Reset();
            double acc = 0, sum = 0; int count = 0;
            int steps = (int)(600 / dt), skip = (int)(200 / dt);
            for (int i = 0; i < steps; i++)
            {
                acc += trueV * (dt / 1000.0);
                long dx = (long)acc;
                acc -= dx;
                m.Update(dx, 0, dt, dx != 0, oe);
                if (i >= skip) { sum += m.X; count++; }
            }
            double mean = sum / count;
            Require(Math.Abs(mean - trueV) / trueV < 0.015,
                $"One Euro steady gain drifted at dt={dt}, v={trueV}: mean={mean:F2}");
        }
    }
    // Single 10px impulse conserves displacement
    m.Reset();
    double area = 0;
    for (int t = 0; t < 50; t++) { m.Update(t == 0 ? 10 : 0, 0, 1f, t == 0, oe); area += m.X * 0.001; }
    Require(area is >= 9.5 and <= 10.2, $"One Euro impulse lost/gained displacement: {area:F3}");

    // Micro-twitch [3, 0, 0, -3, 0, 0] must not inject rawVx spike at dt=1ms or dt=0.1ms
    foreach (float dt in new[] { 1f, 0.1f })
    {
        m.Reset();
        float peak = 0f, revVal = 0f;
        long[] seq = { 3, 0, 0, -3, 0, 0 };
        for (int i = 0; i < seq.Length; i++)
        {
            m.Update(seq[i], 0, dt, seq[i] != 0, oe);
            peak = Math.Max(peak, Math.Abs(m.X));
            if (i == 3) revVal = m.X;
        }
        Require(peak < 500f && Math.Abs(revVal) < 150f,
            $"One Euro micro-twitch spiked at dt={dt}: peak={peak:F1}, rev={revVal:F1}");
    }
    // Sharp micro-twitch [3, 3, -3, -3] stays below full-stick spike
    m.Reset();
    float peakSharp = 0f;
    foreach (long dx in new long[] { 3, 3, -3, -3, 0, 0 })
    {
        m.Update(dx, 0, 1f, dx != 0, oe);
        peakSharp = Math.Max(peakSharp, Math.Abs(m.X));
    }
    Require(peakSharp < 1000f, $"One Euro sharp micro-twitch saturated: {peakSharp:F1}");

    // Fast flick (4000 px/s): fast reversal (<2ms) and quick decay + exact neutral stop
    m.Reset();
    for (int i = 0; i < 20; i++) m.Update(4, 0, 1f, true, oe);
    m.Update(-4, 0, 1f, true, oe);
    m.Update(-4, 0, 1f, true, oe);
    Require(m.X < -1200f, $"One Euro reversal too slow: {m.X}");
    for (int i = 0; i < 10; i++) m.Update(-4, 0, 1f, true, oe);
    for (int i = 0; i < 4; i++) m.Update(0, 0, 1f, false, oe);
    Require(Math.Abs(m.X) < 550f, $"One Euro stop tail too long at 4ms: {m.X}");
    for (int i = 0; i < 12; i++) m.Update(0, 0, 1f, false, oe);
    Require(m.X == 0f, $"One Euro did not stop cleanly by 16ms: {m.X}");

    // Diagonal 3:4 preserves exact angle
    m.Reset();
    for (int i = 0; i < 30; i++) m.Update(3, 4, 1f, true, oe);
    float ang = MathF.Atan2(m.Y, m.X) * 180f / MathF.PI;
    float expAng = MathF.Atan2(4f, 3f) * 180f / MathF.PI;
    Require(Math.Abs(ang - expAng) < 0.05f, $"One Euro distorted diagonal angle: {ang:F3} vs {expAng:F3}");

    // Per-axis reversal on X preserves steady vertical pull on Y by tick 2
    m.Reset();
    for (int i = 0; i < 20; i++) m.Update(10, 4, 2f, true, oe);
    float steadyY = m.Y;
    m.Update(-10, 4, 2f, true, oe);
    m.Update(-10, 4, 2f, true, oe);
    Require(m.X < -2000f && Math.Abs(m.Y - steadyY) < 60f, $"One Euro X reversal disturbed Y: X={m.X}, Y={m.Y} vs {steadyY}");

    // INI round-trip & legacy default check
    InputProbe.Ini("[stick_right]\none_euro=1\none_euro_min_cutoff=12.5\none_euro_beta=0.07\n", cfg =>
        InputProbe.RoundTrip(cfg, rt => Require(rt.OneEuroFilter && Math.Abs(rt.OneEuroMinCutoff - 12.5f) < 0.01f
            && Math.Abs(rt.OneEuroBeta - 0.07f) < 0.001f, "One Euro INI round-trip failed")));
    InputProbe.Ini("[stick_right]\nmouse=1\n", cfg => Require(!cfg.OneEuroFilter && Math.Abs(cfg.OneEuroBeta - 0.025f) < 0.001f,
        "legacy INI One Euro defaults unexpected"));
});
Check("anti-deadzone shapes (Radial, Axial, Hybrid) and separate X/Y deadzones behave and serialize cleanly", () => {
    var rad = new KbConfig { RadialMouseCurve = true, UseImportedMouse = false, GameDeadzone = 0.10f, GameDeadzoneY = 0.25f, GameDeadzoneShape = DeadzoneShape.Radial };
    var cx = KbMapping.ShapeMouseVector(0.01f, 0f, rad, null);
    var cy = KbMapping.ShapeMouseVector(0f, 0.01f, rad, null);
    Require(Math.Abs(cx.X - 0.109f) < 0.005f && Math.Abs(cx.Y) < 1e-5f, $"Radial X failed: {cx}");
    Require(Math.Abs(cy.Y - 0.2575f) < 0.005f && Math.Abs(cy.X) < 1e-5f, $"Radial Y failed: {cy}");

    var axCfg = new KbConfig { RadialMouseCurve = true, UseImportedMouse = false, GameDeadzone = 0.15f, GameDeadzoneShape = DeadzoneShape.Axial };
    var rCfg = new KbConfig { RadialMouseCurve = true, UseImportedMouse = false, GameDeadzone = 0.15f, GameDeadzoneShape = DeadzoneShape.Radial };
    var hyCfg = new KbConfig { RadialMouseCurve = true, UseImportedMouse = false, GameDeadzone = 0.15f, GameDeadzoneShape = DeadzoneShape.Hybrid };
    var axCard = KbMapping.ShapeMouseVector(0.5f, 0f, axCfg, null);
    Require(Math.Abs(axCard.Y) < 1e-6f && axCard.X > 0.5f, $"Axial cardinal leaked Y: {axCard}");

    // Shallow diagonal (0.99 * 0.5, 0.14 * 0.5): Radial leaves Y inside 0.15 cross deadzone; Axial clears it; Hybrid sits in between.
    float dx = 0.99f * 0.5f, dy = 0.14f * 0.5f;
    var rDiag = KbMapping.ShapeMouseVector(dx, dy, rCfg, null);
    var axDiag = KbMapping.ShapeMouseVector(dx, dy, axCfg, null);
    var hyDiag = KbMapping.ShapeMouseVector(dx, dy, hyCfg, null);
    Require(rDiag.Y < 0.15f && axDiag.Y > 0.15f && hyDiag.Y > rDiag.Y && hyDiag.Y < axDiag.Y,
        $"Deadzone shape ordering failed: rad={rDiag.Y:F3}, hyb={hyDiag.Y:F3}, ax={axDiag.Y:F3}");

    var maxCap = new KbConfig { RadialMouseCurve = true, UseImportedMouse = false, GameDeadzone = 0.20f, MouseMaxDeflection = 75, GameDeadzoneShape = DeadzoneShape.Axial };
    var capped = KbMapping.ShapeMouseVector(0.8f, 0.8f, maxCap, null);
    Require(Math.Sqrt(capped.X * capped.X + capped.Y * capped.Y) <= 0.7501, $"Axial exceeded max deflection: {capped}");

    InputProbe.Ini("[stick_right]\ngame_deadzone=0.12\ngame_deadzone_y=0.22\ndeadzone_shape=hybrid\n", cfg =>
        InputProbe.RoundTrip(cfg, rt => Require(
            Math.Abs(rt.GameDeadzone - 0.12f) < 0.001f && rt.GameDeadzoneY is float dyRt && Math.Abs(dyRt - 0.22f) < 0.001f
            && rt.GameDeadzoneShape == DeadzoneShape.Hybrid, "Deadzone shape INI round-trip failed")));
});
Check("7-point custom curve preserves 3-point compatibility and inverse presets", () => {
    var legacy3 = new KbConfig { CustomMouseCurve = true, RadialMouseCurve = true, UseImportedMouse = false, MouseCurve25 = 40, MouseCurve50 = 60, MouseCurve75 = 85 };
    Require(legacy3.MouseCurve10 is null && legacy3.MouseCurve40 is null && legacy3.MouseCurve65 is null && legacy3.MouseCurve90 is null, "nullable curve points defaulted non-null");
    Require(Math.Abs(KbMapping.ShapeMouseVector(0.10f, 0f, legacy3, null).X - 0.16f) < 1e-4f, "3-point curve 10% interpolation mismatch");
    Require(Math.Abs(KbMapping.ShapeMouseVector(0.40f, 0f, legacy3, null).X - 0.52f) < 1e-4f, "3-point curve 40% interpolation mismatch");

    var stdInv = new KbConfig {
        CustomMouseCurve = true, RadialMouseCurve = true, UseImportedMouse = false,
        MouseCurve10 = 28, MouseCurve25 = 47, MouseCurve40 = 60, MouseCurve50 = 68,
        MouseCurve65 = 79, MouseCurve75 = 85, MouseCurve90 = 94,
    };
    (float x, float expected)[] anchors = { (0.10f, 0.28f), (0.25f, 0.47f), (0.40f, 0.60f), (0.50f, 0.68f), (0.65f, 0.79f), (0.75f, 0.85f), (0.90f, 0.94f) };
    foreach (var (ax, exp) in anchors)
    {
        float got = KbMapping.ShapeMouseVector(ax, 0f, stdInv, null).X;
        Require(Math.Abs(got - exp) < 1e-4f, $"7-point anchor {ax:F2} mismatch: {got:F4} vs {exp:F4}");
    }
    Require(Math.Abs(KbMapping.ShapeMouseVector(0.175f, 0f, stdInv, null).X - 0.375f) < 1e-4f, "7-point midpoint interpolation failed");

    InputProbe.Ini("[stick_right]\ncustom_curve=1\ncurve_at_10=28\ncurve_at_25=47\ncurve_at_40=60\ncurve_at_50=68\ncurve_at_65=79\ncurve_at_75=85\ncurve_at_90=94\n", cfg =>
        InputProbe.RoundTrip(cfg, rt => Require(rt.MouseCurve10 == 28 && rt.MouseCurve40 == 60 && rt.MouseCurve65 == 79 && rt.MouseCurve90 == 94,
            "7-point INI round-trip failed")));
});
Check("layer transition smoothly ramps sensitivity/curve on enter/exit and respects instant layers", () => {
    var c = new KbConfig {
        MouseEnabled = true, MouseAimKey = Src.None, ToggleKey = 0, UseImportedMouse = false,
        OneEuroFilter = false, Smooth = 1f, MouseVelocityWindowMs = 8, MouseNeutralMs = 32,
        MouseNoisePx = 0, SensX = 1.0f, SensY = 1.0f, Curve = 1.0f, MouseFullPps = 2000,
        RadialMouseCurve = true, LayerTransitionMs = 0,
    };
    var ads = new KbLayer { Name = "ADS", SensX = 0.4f, Curve = 1.5f, TransitionMs = 100 };
    ads.Activate.Add(Src.MouseR);
    var instant = new KbLayer { Name = "Instant", SensX = 2.0f, TransitionMs = 0 };
    instant.Activate.Add('P');
    c.Layers.Add(ads);
    c.Layers.Add(instant);

    var st = new InputState {
        Emulating = true,
        LayerToggle = new bool[c.Layers.Count],
        LayerPrev = new bool[c.Layers.Count],
    };
    // Warm up at steady 1000 px/s -> base input = 0.5 -> StickRX = 0.5
    for (int i = 0; i < 10; i++) KbMapping.Apply(pad, c, st, new MouseDelta(2, 0, 2f, HadMotion: true));
    float baseRx = st.StickRX;
    Require(Math.Abs(baseRx - 0.50f) < 0.02f, $"base warm-up mismatch: {baseRx}");

    // Enter ADS (100ms smoothstep): after 50ms halfway between 0.5 and (0.2)^1.25; must NOT snap immediately to ADS value
    st.Mouse[Src.MouseIndex(Src.MouseR)] = true;
    for (int i = 0; i < 25; i++) KbMapping.Apply(pad, c, st, new MouseDelta(2, 0, 2f, HadMotion: true));
    float midEnter = st.StickRX;
    float finalAds = MathF.Pow(0.2f, 1.5f); // ~0.0894
    Require(midEnter > finalAds + 0.05f && midEnter < baseRx - 0.05f, $"ADS entry did not blend smoothly at 50ms: {midEnter:F3}");
    for (int i = 0; i < 30; i++) KbMapping.Apply(pad, c, st, new MouseDelta(2, 0, 2f, HadMotion: true));
    Require(Math.Abs(st.StickRX - finalAds) < 0.015f, $"ADS entry did not settle to target: {st.StickRX:F3} vs {finalAds:F3}");

    // Release ADS -> ramps back over 100ms
    st.Mouse[Src.MouseIndex(Src.MouseR)] = false;
    KbMapping.Apply(pad, c, st, new MouseDelta(2, 0, 2f, HadMotion: true));
    Require(st.StickRX < 0.25f, $"ADS release snapped instead of blending: {st.StickRX:F3}");
    for (int i = 0; i < 24; i++) KbMapping.Apply(pad, c, st, new MouseDelta(2, 0, 2f, HadMotion: true));
    Require(st.StickRX > finalAds + 0.05f && st.StickRX < baseRx - 0.05f, $"ADS release midpoint mismatch: {st.StickRX:F3}");
    for (int i = 0; i < 30; i++) KbMapping.Apply(pad, c, st, new MouseDelta(2, 0, 2f, HadMotion: true));
    Require(Math.Abs(st.StickRX - baseRx) < 0.015f, $"ADS release did not settle back to base: {st.StickRX:F3}");

    // Instant layer (TransitionMs = 0) switches on first tick
    st.Key['P'] = true;
    KbMapping.Apply(pad, c, st, new MouseDelta(2, 0, 2f, HadMotion: true));
    Require(Math.Abs(st.StickRX - 1.0f) < 0.02f, $"instant layer did not switch immediately: {st.StickRX:F3}");
    st.Key['P'] = false;

    KbMapping.ResetMotion(st);
    KbMapping.Apply(pad, c, st, new MouseDelta(2, 0, 2f, HadMotion: true));
    Require(Math.Abs(st.LayerBlend.SensX - 1.0f) < 1e-4f, "ResetMotion did not reset LayerBlend");

    InputProbe.Ini("[stick_right]\nlayer_transition_ms=45\n[layer.ADS]\nactivate=RMB\ntoggle=0\ntransition_ms=120\n", cfg =>
        InputProbe.RoundTrip(cfg, rt => Require(rt.LayerTransitionMs == 45 && rt.Layers[0].TransitionMs == 120,
            "layer transition INI round-trip failed")));
});
Check("extended InputTrace records raw_gap_ms and window_ms in CSV and summary JSON", () => {
    var directory = Directory.CreateTempSubdirectory("PadSuite_ext_trace_");
    try {
        var cfg = new KbConfig { OneEuroFilter = true };
        var trace = new InputTrace(directory.FullName, cfg, 0, 1000);
        long now = Stopwatch.GetTimestamp();
        trace.Observe(now, 1.0f, true, true, true, 1, 4, 0, 0.4f, 0, 0.4f, 0.1f, 1.02f, 6.4f);
        trace.Observe(now + Stopwatch.Frequency / 1000, 1.0f, true, true, true, 2, 4, 0, 0.5f, 0, 0.5f, 0.1f, 0.98f, 4.2f);
        trace.Finish(); trace.WaitForSave();
        using var summary = JsonDocument.Parse(File.ReadAllText(trace.SummaryPath!));
        var root = summary.RootElement;
        Require(root.GetProperty("median_raw_gap_ms").GetSingle() > 0.9f
            && root.GetProperty("p99_raw_gap_ms").GetSingle() >= 1.0f
            && root.GetProperty("mean_window_ms").GetDouble() > 5.0
            && root.GetProperty("max_window_ms").GetDouble() >= 6.4,
            "extended trace summary metrics missing");
        string header = File.ReadLines(root.GetProperty("csv_path").GetString()!).First();
        Require(header.EndsWith(",raw_gap_ms,window_ms"), $"unexpected trace CSV header: {header}");
    } finally { foreach (var file in directory.GetFiles()) file.Delete(); directory.Delete(); }
});
Check("One Euro ignores single pause before slow 1-count stream and resets gap on stop", () => {
    var oe = new KbConfig {
        OneEuroFilter = true, OneEuroMinCutoff = 10f, OneEuroBeta = 0.025f,
        Smooth = 1f, MouseFullPps = 1000, MouseNoisePx = 0, MouseNeutralMs = 16
    };
    var m = new MouseVelocity();
    m.Update(4, 0, 2f, true, oe, rawGapMs: 2f);
    // Simulate a 45ms pause followed by dx=2, then slow 800 DPI micro-aim (1 count every 6ms = 166.7 px/s).
    for (int i = 0; i < 22; i++) m.Update(0, 0, 2f, false, oe);
    m.Update(2, 0, 2f, true, oe, rawGapMs: 45f);
    double cycleSum = 0;
    for (int step = 0; step < 30; step++)
    {
        bool pkt = step % 3 == 2;
        m.Update(pkt ? 1 : 0, 0, 2f, pkt, oe, rawGapMs: pkt ? 6f : 0f);
        if (step >= 27) cycleSum += m.X;
    }
    double cycleMean = cycleSum / 3.0;
    Require(cycleMean is > 140.0 and < 195.0 && m.X < 225f,
        $"One Euro sluggish after single pause: mean={cycleMean:F1}, peak={m.X:F1}");
    int stopMs = 0;
    while (m.X != 0 && stopMs < 60) { m.Update(0, 0, 2f, false, oe); stopMs += 2; }
    Require(stopMs <= 28, $"One Euro stop timeout remained inflated after single pause: {stopMs}ms");

    // Genuine repeating 20ms multi-count packets still learn _oeGapMs.
    m.Reset();
    double oe20Sum = 0;
    for (int i = 0; i < 60; i++)
    {
        bool pkt = i % 10 == 0;
        m.Update(pkt ? 10 : 0, 0, 2f, pkt, oe, rawGapMs: pkt ? 20f : 0f);
        if (i >= 50) oe20Sum += m.X;
    }
    double oe20Mean = oe20Sum / 10.0;
    Require(oe20Mean is > 440.0 and < 560.0 && m.X > 250f,
        $"One Euro failed to smooth repeating 20ms multi-count stream: mean={oe20Mean:F1}, end={m.X:F1}");
});
Check("MouseVelocity cadence mode allocates no per-report memory", () => {
    var c = new KbConfig { OneEuroFilter = false, Smooth = 1f, MouseVelocityWindowMs = 16, MouseNeutralMs = 16 };
    var m = new MouseVelocity();
    for (int i = 0; i < 200; i++) m.Update(i % 2 == 0 ? 2 : 0, 1, 2f, i % 2 == 0 || i % 3 == 0, c);
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 5000; i++) m.Update(i % 2 == 0 ? 2 : 0, -1, 2f, true, c);
    Require(GC.GetAllocatedBytesForCurrentThread() == before, "MouseVelocity allocated in hot loop");
});
Check("high-rate 1000Hz noise coalescing passes steady 1-count motion while rejecting jitter", () => {
    var c = new KbConfig { Smooth = 1f, MouseVelocityWindowMs = 16, MouseNeutralMs = 16, MouseNoisePx = 2, MouseFullPps = 1000 };
    var steady = new InputState();
    for (int i = 0; i < 20; i++) KbMapping.Apply(pad, c, steady, new MouseDelta(1, 0, 1f, HadMotion: true));
    Require(steady.StickRX > 0.5f, $"1000Hz steady 1-count motion was starved by noise_px=2: {steady.StickRX}");

    var jitter = new InputState();
    for (int i = 0; i < 20; i++) KbMapping.Apply(pad, c, jitter, new MouseDelta(i % 2 == 0 ? 1 : -1, 0, 1f, HadMotion: true));
    Require(jitter.StickRX == 0f, $"oscillating 1-count jitter leaked through noise_px=2: {jitter.StickRX}");
});
Check("KbHooks ToggleKey supports mouse button, generic modifier, and layer ToggleKey", () => {
    var c = new KbConfig { ToggleKey = Src.MouseX2 };
    var lay = new KbLayer { Name = "Override", ToggleKey = VK.F11 };
    lay.Activate.Add('L');
    c.Layers.Add(lay);
    var s = new InputState();
    using var hooks = new KbHooks(c, s, _ => { });
    Require(InputProbe.Mouse(hooks, KbNative.WM_XBUTTONDOWN, data: 2u << 16) == 1 && s.Emulating, "MouseX2 toggle down failed");
    Require(InputProbe.Mouse(hooks, KbNative.WM_XBUTTONUP, data: 2u << 16) == 1 && s.Emulating, "MouseX2 toggle up failed");

    // Layer ToggleKey (F11) overrides base ToggleKey while that layer is active.
    s.ActiveLayerIndex = 0;
    Require(InputProbe.Key(hooks, KbNative.WM_KEYDOWN, VK.F11) == 1 && !s.Emulating, "layer ToggleKey did not disable");
    Require(InputProbe.Key(hooks, KbNative.WM_KEYUP, VK.F11) == 1 && !s.Emulating, "layer ToggleKey up not consumed");

    // Generic modifier (0x10 Shift) matches VK_LSHIFT (0xA0) without auto-repeat flip.
    c.ToggleKey = 0x10;
    s.ActiveLayerIndex = -1;
    Require(InputProbe.Key(hooks, KbNative.WM_KEYDOWN, VK.LShift) == 1 && s.Emulating, "generic Shift toggle failed");
    Require(InputProbe.Key(hooks, KbNative.WM_KEYDOWN, VK.LShift) == 1 && s.Emulating, "generic Shift auto-repeat flipped");
    Require(InputProbe.Key(hooks, KbNative.WM_KEYUP, VK.LShift) == 1 && s.Emulating, "generic Shift up not consumed");
});
Check("LayerJumps coexist with manual UI layers, handle OFF->ADS while RMB held, and preserve cross-layer jumps", () => {
    var c = KbConfigLoader.Load(Path.GetFullPath("config.ini"));
    var manual = new KbLayer { Name = "Manual" };
    manual.Activate.Add('P');
    manual.Binds.Add(new KbBind(Target.A, 'J'));
    c.Layers.Add(manual);
    var s = LayerState(c);
    s.Key['P'] = true; s.Key['J'] = true;
    MapLayer(c, s);
    Require((ReadPad().wButtons & XInput.A) != 0, "manual layer failed alongside LayerJumps");
    s.Key[VK.Home] = true;
    MapLayer(c, s);
    Require(s.Passthrough && (ReadPad().wButtons & XInput.A) == 0, "OFF passthrough did not override manual layer");
    s.Key[VK.Home] = false; s.Key['P'] = false; s.Key['J'] = false;
    MapLayer(c, s);
    s.Key[VK.Home] = true;
    MapLayer(c, s);
    Require(!s.Passthrough && s.ShiftId == 0, "second Home press did not exit OFF");

    // Holding RMB while exiting OFF via HOME press must immediately enter ADS.
    s.Key[VK.Home] = false; MapLayer(c, s);
    s.Key[VK.Home] = true; MapLayer(c, s);
    Require(s.ShiftId == 1 && s.Passthrough, "did not enter OFF");
    s.Key[VK.Home] = false; s.Mouse[1] = true; MapLayer(c, s);
    s.Key[VK.Home] = true; MapLayer(c, s);
    Require(s.ShiftId == 2 && ReadPad().bLeftTrigger == 255, $"exiting OFF while RMB held did not enter ADS: ShiftId={s.ShiftId}");

    // SyncLayerJumpsForLayer on ADS must preserve para(3) -> ADS(2) jump.
    var ads = c.Layers.Single(l => l.ImportId == 2);
    KbConfigLoader.SyncLayerJumpsForLayer(c, ads);
    Require(c.LayerJumps.Any(j => j.From == 3 && j.To == 2 && j.Source == Src.MouseR),
        "SyncLayerJumpsForLayer dropped cross-layer para -> ADS jump");
});
Check("RewasdMouseSettings preserves Value=0 anti-deadzone, Value=32767 cap, and clamps 32768", () => {
    var ms = new RewasdMouseSettings(400, 400, 0, 0,
        new[] { new RewasdCurvePoint(0, 3277), new RewasdCurvePoint(32767, 26214) },
        Array.Empty<RewasdCurvePoint>());
    var ini = RewasdMouseSettings.ReadIni(JsonSerializer.Serialize(ms));
    float low = ini.Shape(0.001f, true);
    float high = ini.Shape(1.5f, true);
    Require(low is > 0.099f and < 0.11f, $"Value=0 anti-deadzone lost: {low}");
    Require(Math.Abs(high - 26214f / 32767f) < 0.001f, $"Value=32767 travel cap lost: {high}");

    using var json = JsonDocument.Parse("""
        {
          "schemaVersion": 3,
          "devices": { "hardware": [{"id":23,"name":"mouse","default":{"stick":{"scaleFactorX":400,"scaleFactorY":400,"curves":{"points":{"horizontal":[{"value":0,"travel":1638},{"value":32768,"travel":32768}]}}}}}] },
          "masks": [{"id":1,"set":[{"deviceId":23,"buttonId":67}]}],
          "mappings": [{"condition":{"mask":{"id":1}},"macros":[{"gamepad":{"buttonId":50,"absolute":true,"value":32767}}]}]
        }
        """);
    var imp = Rewasd.Import(json.RootElement).Config!;
    Require(imp.ImportedMouse is not null && imp.ImportedMouse.Horizontal.Length == 2
        && imp.ImportedMouse.Horizontal[0].Value == 0 && imp.ImportedMouse.Horizontal[1].Value == 32767,
        "Rewasd.Import dropped endpoint curve points");
});
Check("InputTrace and InputReplay preserve custom curve, game deadzone, and max deflection", () => {
    var directory = Directory.CreateTempSubdirectory("PadSuite_replay_full_");
    try {
        var cfg = new KbConfig {
            TickMs = 2, Smooth = 1f, MouseVelocityWindowMs = 16, MouseNeutralMs = 16,
            MouseFullPps = 1000, MouseNoisePx = 0, RadialMouseCurve = true, UseImportedMouse = false,
            CustomMouseCurve = true, MouseCurve50 = 80, GameDeadzone = 0.1f, MouseMaxDeflection = 70
        };
        var trace = new InputTrace(directory.FullName, cfg, 0, 1000);
        long now = Stopwatch.GetTimestamp();
        for (int i = 0; i < 300; i++)
            trace.Observe(now + i * (Stopwatch.Frequency / 500), 2f, true, true, true, i + 1, 1, 0, 0.58f, 0f, 0.5f, 0.05f, 2f, 16f);
        trace.Finish(); trace.WaitForSave();
        string outCsv = Path.Combine(directory.FullName, "replayed.csv");
        Require(InputReplay.Run(trace.SummaryPath!, outCsv) == 0, "InputReplay failed");
        var lastLine = File.ReadLines(outCsv).Last().Split(',');
        float rx = float.Parse(lastLine[2], System.Globalization.CultureInfo.InvariantCulture);
        Require(Math.Abs(rx - 0.58f) < 0.02f, $"replay lost custom curve/deadzone/cap: got {rx}");
    } finally { foreach (var file in directory.GetFiles()) file.Delete(); directory.Delete(); }
});
Check("monotone PCHIP spline curve passes through knots smoothly without overshoot", () => {
    var c = new KbConfig {
        CustomMouseCurve = true, SmoothMouseCurve = true, RadialMouseCurve = true, UseImportedMouse = false,
        MouseCurve10 = 28, MouseCurve25 = 47, MouseCurve40 = 60, MouseCurve50 = 68,
        MouseCurve65 = 79, MouseCurve75 = 85, MouseCurve90 = 94
    };
    float prev = 0f;
    for (int i = 1; i <= 100; i++)
    {
        float y = KbMapping.ShapeMouseVector(i / 100f, 0f, c, null).X;
        Require(y >= prev && y <= 1f, $"PCHIP spline non-monotonic at {i}%: {y} vs {prev}");
        prev = y;
    }
    Require(Math.Abs(KbMapping.ShapeMouseVector(0.25f, 0f, c, null).X - 0.47f) < 1e-4f, "PCHIP missed 25% knot");
    Require(Math.Abs(KbMapping.ShapeMouseVector(0.50f, 0f, c, null).X - 0.68f) < 1e-4f, "PCHIP missed 50% knot");
    InputProbe.RoundTrip(c, rt => Require(rt.SmoothMouseCurve, "smooth_curve lost in INI round-trip"));
});
Check("soft anti-deadzone ramps smoothly into game_deadzone and round-trips", () => {
    var hard = new KbConfig { RadialMouseCurve = true, UseImportedMouse = false, GameDeadzone = 0.15f, GameDeadzoneSoft = 0f };
    var soft = new KbConfig { RadialMouseCurve = true, UseImportedMouse = false, GameDeadzone = 0.15f, GameDeadzoneSoft = 0.05f };
    float hSmall = KbMapping.ShapeMouseVector(0.01f, 0f, hard, null).X;
    float sSmall = KbMapping.ShapeMouseVector(0.01f, 0f, soft, null).X;
    float sFull = KbMapping.ShapeMouseVector(0.06f, 0f, soft, null).X;
    float hFull = KbMapping.ShapeMouseVector(0.06f, 0f, hard, null).X;
    Require(hSmall > 0.15f && sSmall > 0.01f && sSmall < 0.06f, $"soft anti-deadzone did not soften micro-input: hard={hSmall:F4}, soft={sSmall:F4}");
    Require(Math.Abs(sFull - hFull) < 1e-4f, $"soft anti-deadzone altered output past threshold: {sFull} vs {hFull}");
    InputProbe.RoundTrip(soft, rt => Require(Math.Abs(rt.GameDeadzoneSoft - 0.05f) < 1e-4f, "game_deadzone_soft lost in INI"));
});
Check("post-curve game_y_ratio scales vertical output, clamps circle, blends across layers, and round-trips", () => {
    var c = new KbConfig { RadialMouseCurve = true, UseImportedMouse = false, GameYRatio = 1.5f, MouseMaxDeflection = 80,
        MouseEnabled = true, Smooth = 1f, MouseVelocityWindowMs = 8, MouseNeutralMs = 16, MouseFullPps = 1000, MouseNoisePx = 0 };
    var hx = KbMapping.ShapeMouseVector(0.4f, 0f, c, null);
    var vy = KbMapping.ShapeMouseVector(0f, 0.4f, c, null);
    Require(Math.Abs(hx.X - 0.32f) < 1e-4f && Math.Abs(vy.Y - 0.48f) < 1e-4f, $"game_y_ratio distorted X or missed Y: hx={hx}, vy={vy}");
    var capped = KbMapping.ShapeMouseVector(0.5f, 0.7f, c, null);
    Require(Math.Sqrt(capped.X * capped.X + capped.Y * capped.Y) <= 0.8001, $"game_y_ratio exceeded max_deflection: {capped}");

    var layer = new KbLayer { Name = "ADS", GameYRatio = 1.0f, TransitionMs = 60 };
    layer.Activate.Add(Src.MouseR);
    c.Layers.Add(layer);
    InputProbe.RoundTrip(c, rt => Require(Math.Abs(rt.GameYRatio - 1.5f) < 1e-4f && rt.Layers[0].GameYRatio == 1.0f,
        "game_y_ratio lost in INI round-trip"));
});
Check("smart recoil blend max-blends downward aim with offset while adding upward aim", () => {
    var c = new KbConfig { MouseEnabled = true, SmartRecoilBlend = true, Smooth = 1f,
        MouseVelocityWindowMs = 8, MouseNeutralMs = 16, MouseFullPps = 1000, MouseNoisePx = 0, RadialMouseCurve = true };
    var ads = new KbLayer { Name = "ADS" };
    ads.Activate.Add(Src.MouseR);
    ads.RightStickOffsets.Add(new KbStickOffset(Src.MouseL, 0, -6553)); // ~ -0.20
    c.Layers.Add(ads);

    var st = LayerState(c);
    st.Mouse[0] = st.Mouse[1] = true;
    // Manual downward move (+dy = +2 px -> -0.50 stick Y): smart blend takes max(-0.50, -0.20) = -0.50 instead of -0.70.
    for (int i = 0; i < 8; i++) KbMapping.Apply(pad, c, st, new MouseDelta(0, 2, 4f, HadMotion: true));
    Require(Math.Abs(st.StickRY - (-0.50f)) < 0.02f, $"smart recoil doubled downward manual pull: {st.StickRY}");

    // Manual upward move (-dy = -2 px -> +0.50 stick Y): opposing directions add -> +0.30.
    var stUp = LayerState(c);
    stUp.Mouse[0] = stUp.Mouse[1] = true;
    for (int i = 0; i < 8; i++) KbMapping.Apply(pad, c, stUp, new MouseDelta(0, -2, 4f, HadMotion: true));
    Require(Math.Abs(stUp.StickRY - 0.30f) < 0.02f, $"smart recoil broke opposing upward pull: {stUp.StickRY}");
});
Check("high-DPI MouseFullPps up to 32000 round-trips and One Euro recovers fast on 1000Hz stream", () => {
    var high = new KbConfig { MouseFullPps = 24000 };
    InputProbe.RoundTrip(high, rt => Require(rt.MouseFullPps == 24000, $"high full_pps clipped: {rt.MouseFullPps}"));

    var oe = new KbConfig { OneEuroFilter = true, OneEuroMinCutoff = 10f, OneEuroBeta = 0.025f, Smooth = 1f };
    var m = new MouseVelocity();
    // Learn 20ms cadence first, then verify an isolated 2ms 1-count correction keeps 20ms smoothing,
    // while a sustained 1000Hz multi-count stream snaps immediately out of 20ms cap.
    for (int i = 0; i < 60; i++) m.Update(i % 10 == 0 ? 10 : 0, 0, 2f, i % 10 == 0, oe, rawGapMs: i % 10 == 0 ? 20f : 0f);
    m.Update(1, 0, 2f, true, oe, rawGapMs: 2f);
    Require(m.EffectiveWindowMs > 15f, $"isolated 1-count correction collapsed 20ms smoothing: {m.EffectiveWindowMs}");
    for (int i = 0; i < 10; i++) m.Update(4, 0, 1f, true, oe, rawGapMs: 1f);
    Require(m.EffectiveWindowMs < 6f, $"1000Hz multi-count stream stayed stuck in 20ms cap: {m.EffectiveWindowMs}");
});
Check("cadence mode collapses stale slow window on fast flick and resists single 2.4GHz RF stall", () => {
    var c = new KbConfig { Smooth = 1f, MouseVelocityWindowMs = 16, MouseNeutralMs = 16, MouseNoisePx = 0 };
    var m = new MouseVelocity();
    for (int t = 0; t < 300; t++)
        m.Update(t % 30 == 0 ? 1 : 0, 0, 1f, t % 30 == 0, c);
    Require(m.EffectiveWindowMs >= 50f, $"slow cadence did not expand window: {m.EffectiveWindowMs}");

    // Two-packet button-click flush (<= 4ms) must not prematurely collapse a 20ms cadence window.
    var click = new MouseVelocity();
    for (int i = 0; i < 6; i++)
    {
        click.Update(12, 32, 2f, true, c);
        for (int j = 0; j < 9; j++) click.Update(0, 0, 2f, false, c);
    }
    click.Update(1, 2, 1f, true, c);
    click.Update(0, 2, 1f, true, c);
    Require(click.EffectiveWindowMs >= 30f, $"button-click flush collapsed window: {click.EffectiveWindowMs}");

    for (int i = 0; i < 4; i++) m.Update(6, 0, 1f, true, c);
    Require(m.EffectiveWindowMs <= 16.5f, $"stale slow window did not collapse on fast flick: {m.EffectiveWindowMs}");

    m.Reset();
    for (int i = 0; i < 20; i++) m.Update(6, 0, 1f, true, c);
    for (int i = 0; i < 18; i++) m.Update(0, 0, 1f, false, c);
    m.Update(108, 0, 1f, true, c);
    Require(m.EffectiveWindowMs <= 16.5f, $"single 2.4GHz RF stall blew up fast window: {m.EffectiveWindowMs}");
});
Check("One Euro suppresses 2.4GHz jitter ripple during sharp flicks without slowing clean 1000Hz", () => {
    var oe = new KbConfig { OneEuroFilter = true, OneEuroMinCutoff = 10f, OneEuroBeta = 0.025f, Smooth = 1f };
    var m = new MouseVelocity();
    double[] gaps = { 1.0, 1.0, 1.0, 4.0, 1.0, 1.0, 5.0 };
    double t = 0, nextPkt = gaps[0], deadline = 2.0, prevT = 0, acc = 0;
    int pktIdx = 0;
    float minV = float.MaxValue, maxV = 0f;
    while (t < 200.0)
    {
        float dt;
        long dx = 0;
        bool motion = false;
        float rawGap = 0f;
        if (nextPkt <= deadline)
        {
            double evT = Math.Max(nextPkt, prevT + 0.8);
            dt = (float)Math.Max(0.001, evT - prevT);
            prevT = t = evT; deadline = t + 2.0;
            double g = gaps[pktIdx % gaps.Length];
            acc += 3000.0 * (g / 1000.0);
            dx = (long)acc; acc -= dx;
            pktIdx++; nextPkt = t + gaps[pktIdx % gaps.Length];
            motion = dx != 0; rawGap = (float)g;
        }
        else
        {
            dt = (float)Math.Max(0.001, deadline - prevT);
            prevT = t = deadline; deadline = t + 2.0;
        }
        m.Update(dx, 0, dt, motion, oe, rawGapMs: rawGap);
        if (t >= 60.0) { minV = Math.Min(minV, m.X); maxV = Math.Max(maxV, m.X); }
    }
    Require(minV > 1200f && maxV / minV < 3.5f, $"2.4GHz jitter ripple too high: min={minV:F0}, max={maxV:F0}");

    m.Reset();
    for (int i = 0; i < 30; i++) m.Update(4, 0, 1f, true, oe, rawGapMs: 1f);
    Require(m.EffectiveWindowMs < 3f, $"clean 1000Hz flick was capped: {m.EffectiveWindowMs}");
});
Check("FlickCarryFilter tapers end-of-flick drain smoothly without vertical cliff", () => {
    var carry = new FlickCarryFilter();
    for (int i = 0; i < 10; i++) carry.Update(3f, 0f, 2f, 16, true);
    double area = 0;
    float prev = 1f, maxDrop = 0f, last = 1f;
    for (int i = 0; i < 30; i++)
    {
        var r = carry.Update(0f, 0f, 2f, 16, true);
        area += r.X * 2.0;
        maxDrop = Math.Max(maxDrop, prev - r.X);
        prev = r.X;
        last = r.X;
    }
    Require(area is >= 15.5 and <= 16.5 && last == 0f && maxDrop <= 0.35f,
        $"tapered flick carry failed: area={area:F2}, last={last:F3}, maxDrop={maxDrop:F3}");

    // Post-stop decay (allowAccumulate=false) must not refill carry.
    carry.Reset();
    carry.Update(3f, 0f, 2f, 16, true, allowAccumulate: false);
    var afterNoAccum = carry.Update(0f, 0f, 2f, 16, true, allowAccumulate: false);
    Require(afterNoAccum.X == 0f, $"carry refilled when allowAccumulate=false: {afterNoAccum.X}");
});
Check("current config ADS recoil adds manual downward pull without deadzone", () => {
    var c = KbConfigLoader.Load(Path.GetFullPath("config.ini"));
    Require(!c.SmartRecoilBlend, "config.ini unexpectedly left SmartRecoilBlend enabled");
    var s = LayerState(c);
    s.Mouse[1] = s.Mouse[0] = true; // ADS + fire
    for (int i = 0; i < 10; i++) KbMapping.Apply(pad, c, s, new MouseDelta(0, 0, 4f));
    float idleAdsY = s.StickRY;
    Require(idleAdsY < -0.13f, $"expected ADS LMB downward offset, got {idleAdsY:F4}");
    for (int i = 0; i < 10; i++) KbMapping.Apply(pad, c, s, new MouseDelta(0, 2, 4f, HadMotion: true));
    Require(s.StickRY < idleAdsY - 0.15f,
        $"manual downward pull was swallowed by anti-recoil blend: idle={idleAdsY:F4}, pulled={s.StickRY:F4}");
});
pad.Disconnect();
return failures == 0 ? 0 : 1;
