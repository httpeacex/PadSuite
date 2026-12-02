using System.Runtime.InteropServices;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace PadSuite;

internal static class Program
{
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int dwProcessId);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--selftest"))
            return SelfTest(Arg(args, "--log"));

        if (args.Contains("--ui-test"))
            return UiTest(Arg(args, "--log"), Arg(args, "--shot"));

        if (args.Contains("--rewasd"))
            return RewasdTest(Arg(args, "--log"), Arg(args, "--file"));

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
        return 0;
    }

    private static string? Arg(string[] a, string name)
    {
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    // Feeds an in-process virtual pad (A held + left stick right), runs the pad->keys
    // engine with A->F13 and LRight->F14, and confirms the real OS key state flips.
    private static int SelfTest(string? logPath)
    {
        AttachConsole(-1);
        var log = logPath is null ? Console.Out : new StreamWriter(logPath, false) { AutoFlush = true };
        void L(string s) { log.WriteLine(s); Console.WriteLine(s); }

        const int VK_F13 = 0x7C, VK_F14 = 0x7D;
        int rc = 0;

        try
        {
            using var client = new ViGEmClient();
            var feed = client.CreateXbox360Controller();
            feed.Connect();
            feed.SubmitReport();

            var profile = new PadProfile { Slot = WaitForTestController(() => feed.UserIndex), RightStickToMouse = false, LeftStickToMouse = false };
            profile.Set(Gp.A, Act.Key, VK_F13);
            profile.Set(Gp.LRight, Act.Key, VK_F14);

            using var engine = new PadEngine();
            engine.Start(profile);

            var end = DateTime.UtcNow.AddMilliseconds(700);
            while (DateTime.UtcNow < end)
            {
                feed.SetButtonState(Xbox360Button.A, true);
                feed.SetAxisValue(Xbox360Axis.LeftThumbX, 30000);
                feed.SubmitReport();
                Thread.Sleep(8);
            }

            bool f13 = Down(VK_F13), f14 = Down(VK_F14);
            L($"A -> F13 down while A held      : {f13}");
            L($"LRight -> F14 down while held   : {f14}");
            if (!f13 || !f14)
            {
                L($"key-test source slot={engine.Slot}, connected={engine.Connected}, buttons={engine.Last.wButtons:X4}, LX={engine.Last.sThumbLX}");
                InputSender.Key(VK_F13, false);
                Thread.Sleep(20);
                L($"direct SendInput F13 observable: {Down(VK_F13)}");
                InputSender.Key(VK_F13, true);
            }

            feed.SetButtonState(Xbox360Button.A, false);
            feed.SetAxisValue(Xbox360Axis.LeftThumbX, 0);
            feed.SubmitReport();
            Thread.Sleep(400);

            bool r13 = Down(VK_F13), r14 = Down(VK_F14);
            L($"after release, F13 down : {r13}");
            L($"after release, F14 down : {r14}");

            if (!(f13 && f14 && !r13 && !r14)) rc = 1;

            engine.Stop();
            feed.Disconnect();
            Thread.Sleep(200);

            // kb -> pad: the KbEngine's virtual pad must be readable by XInput.
            bool padSeen = false, rawMouse = false, feederTiming = false;
            try
            {
                using var kb = new KbEngine();
                kb.Start();
                Thread.Sleep(300);
                padSeen = WaitForTestController(() => kb.ControllerSlot) >= 0;
                rawMouse = kb.RawMouse;
                feederTiming = kb.GetType().GetProperty("FeedIntervalMs")?.GetValue(kb)
                    is float interval && interval > 0 && interval < 12;
                kb.Stop();
            }
            catch (Exception e) { L("kb->pad start failed: " + e.Message); }
            L($"kb->pad virtual pad visible via XInput : {padSeen}");
            L($"kb->pad raw mouse input registered      : {rawMouse}");
            L($"kb->pad measured feeder under 12ms      : {feederTiming}");
            if (!padSeen || !feederTiming) rc = 1;

            // kb -> pad: a shift layer must change what the virtual pad emits.
            // base: A <- K.   layer "L" (activated by L): A <- M.
            bool layerOk = false;
            try
            {
                const int K = 0x4B, Ll = 0x4C, M = 0x4D;
                var cfg = new KbConfig { MouseEnabled = false, ToggleKey = 0, MouseAimKey = Src.None };
                cfg.LUp = cfg.LDown = cfg.LLeft = cfg.LRight = 0;
                cfg.RUp = cfg.RDown = cfg.RLeft = cfg.RRight = 0;
                cfg.Binds.Add(new KbBind(Target.A, K));
                var lay = new KbLayer { Name = "L" };
                lay.Activate.Add(Ll);
                lay.Binds.Add(new KbBind(Target.A, M));
                cfg.Layers.Add(lay);

                using var kb = new KbEngine { Config = cfg };
                kb.Start();
                lock (kb.State.Lock) { kb.State.Emulating = true; kb.State.Key[K] = true; }
                Thread.Sleep(200);

                int slot = WaitForTestController(() => kb.ControllerSlot);
                bool A() => slot >= 0 && XInput.Get(slot, out var s) && (s.Gamepad.wButtons & XInput.A) != 0;
                bool aBase = A();

                lock (kb.State.Lock) kb.State.Key[Ll] = true;      // activate the layer
                Thread.Sleep(200);
                bool aInLayer = A();

                lock (kb.State.Lock) kb.State.Key[M] = true;       // layer's own source
                Thread.Sleep(200);
                bool aLayerSrc = A();

                kb.Stop();
                L($"layer: base A from K          : {aBase}");
                L($"layer: A released while in layer : {!aInLayer}");
                L($"layer: A from M while in layer  : {aLayerSrc}");
                layerOk = aBase && !aInLayer && aLayerSrc;
            }
            catch (Exception e) { L("layer test failed: " + e.Message); }
            L($"shift layer changes pad output : {layerOk}");
            if (!layerOk) rc = 1;

            // Layer config must survive a save/load round-trip through the ini.
            bool rt = false;
            try
            {
                var cfg = new KbConfig { ToggleKey = VK.F12 };
                cfg.LUp = 'W'; cfg.LDown = 'S'; cfg.LLeft = 'A'; cfg.LRight = 'D';
                cfg.Binds.Add(new KbBind(Target.A, VK.Space));
                var lay = new KbLayer { Name = "ADS", Toggle = true };
                lay.Activate.Add(Src.MouseR);
                lay.LUp = 'I';                                  // stick override
                lay.Binds.Add(new KbBind(Target.LT, Src.MouseR));
                lay.Cleared.Add(Target.B);
                cfg.Layers.Add(lay);

                string p = Path.Combine(Path.GetTempPath(), "padsuite_layer_rt.ini");
                KbConfigLoader.Save(cfg, p);
                var back = KbConfigLoader.Load(p);
                File.Delete(p);

                var ly = back.Layers.FirstOrDefault();
                rt = ly is { Toggle: true } && ly.Name == "ADS"
                     && ly.Activate.Contains(Src.MouseR)
                     && ly.LUp == 'I'
                     && ly.Binds.Any(b => b.Target == Target.LT && b.Source == Src.MouseR)
                     && ly.Cleared.Contains(Target.B);
            }
            catch (Exception e) { L("layer round-trip failed: " + e.Message); }
            L($"layer ini round-trip           : {rt}");
            if (!rt) rc = 1;

            // Leave the physical B key available for Discord push-to-talk, including after reset/save.
            bool pttFree = false;
            string pttPath = Path.Combine(Path.GetTempPath(), $"padsuite_ptt_{Guid.NewGuid():N}.ini");
            try
            {
                var defaults = KbConfigLoader.Load(pttPath);
                bool freeAtReset = !defaults.Consumed['B'];
                KbConfigLoader.Save(defaults, pttPath);
                var saved = KbConfigLoader.Load(pttPath);
                pttFree = freeAtReset && !saved.Consumed['B']
                    && saved.Consumed['W'] && saved.Consumed[VK.LShift] && saved.MouseConsumed[0];
            }
            catch (Exception e) { L("push-to-talk config test failed: " + e.Message); }
            finally { if (File.Exists(pttPath)) File.Delete(pttPath); }
            L($"B stays free after reset/save  : {pttFree}");
            if (!pttFree) rc = 1;

            // kb->pad: mouse velocity must deflect the virtual pad's right stick.
            bool msStick = false;
            bool slowStick = false, stickCentered = false;
            bool packetCadence = false;
            bool quantizedGain = false, startupBounded = false, independentAxes = false;
            bool zeroObservation = false, motionReset = false;
            bool customCurve = false, maxDeflection = false, customStop = false;
            try
            {
                var mc = new KbConfig { MouseEnabled = true, MouseAimKey = Src.None, ToggleKey = 0 };
                mc.LUp = mc.LDown = mc.LLeft = mc.LRight = 0;
                mc.RUp = mc.RDown = mc.RLeft = mc.RRight = 0;

                using var client2 = new ViGEmClient();
                var vpad = client2.CreateXbox360Controller();
                vpad.Connect();
                Thread.Sleep(150);

                var mst = new InputState();
                // 6 px every 4 ms = 1500 px/s, above the 1200 px/s full-deflection default
                for (int i = 0; i < 24; i++)
                {
                    KbMapping.Apply(vpad, mc, mst, new MouseDelta(6, 0, 4f));
                    Thread.Sleep(8);
                }
                int slot2 = WaitForTestController(() => vpad.UserIndex);
                msStick = slot2 >= 0 && XInput.Get(slot2, out var ss) && ss.Gamepad.sThumbRX > 20000;

                // stopping the mouse must decay the stick back toward centre (no hard snap needed)
                for (int i = 0; i < 12; i++) { KbMapping.Apply(vpad, mc, mst, new MouseDelta(0, 0, 4f)); Thread.Sleep(4); }
                bool decayed = slot2 >= 0 && XInput.Get(slot2, out var s2) && Math.Abs(s2.Gamepad.sThumbRX) < 8000;
                L($"mouse stopped -> stick decays  : {decayed}");

                // One count per 12 ms should produce a steady low axis value even between packets.
                var slow = new InputState();
                slowStick = slot2 >= 0;
                for (int i = 0; i < 36; i++)
                {
                    KbMapping.Apply(vpad, mc, slow, new MouseDelta(i % 3 == 0 ? 1 : 0, 0, 4f));
                    if (i >= 24)
                        slowStick &= XInput.Get(slot2, out var s) && s.Gamepad.sThumbRX is >= 1600 and <= 3300;
                }

                // 500 counts/s must stay at 83.3% even when packets arrive between feeder ticks.
                var cadenceConfig = new KbConfig
                {
                    Smooth = 0.95f, MouseFullPps = 600, MouseNoisePx = 0, MouseNeutralMs = 12
                };
                packetCadence = slot2 >= 0;
                for (int period = 1; period <= 3; period++)
                {
                    var cadenceState = new InputState();
                    for (int i = 0; i < 120; i++)
                    {
                        KbMapping.Apply(vpad, cadenceConfig, cadenceState,
                            new MouseDelta(i % period == 0 ? 2 * period : 0, 0, 4f));
                        if (i >= 90)
                            packetCadence &= XInput.Get(slot2, out var s)
                                && s.Gamepad.sThumbRX is >= 24575 and <= 30037;
                    }
                }

                var observed = new KbConfig
                {
                    Smooth = 0.95f, MouseFullPps = 1000, MouseNoisePx = 0, MouseNeutralMs = 32
                };
                quantizedGain = true;
                foreach (var trace in new[]
                {
                    (Counts: new long[] { 1, 1, 0 }, Speed: 166.6667f),
                    (Counts: new long[] { 1, 1, 1, 1, 0 }, Speed: 200f),
                    (Counts: new long[] { 1, 0, 0, 0 }, Speed: 62.5f)
                })
                {
                    var sampled = new InputState();
                    double total = 0;
                    for (int i = 0; i < 240; i++)
                    {
                        KbMapping.Apply(vpad, observed, sampled,
                            new MouseDelta(trace.Counts[i % trace.Counts.Length], 0, 4));
                        if (i >= 180) total += sampled.VelX;
                    }
                    quantizedGain &= Math.Abs(total / 60 - trace.Speed) < 0.5;
                }
                var starting = new InputState();
                KbMapping.Apply(vpad, observed, starting, new MouseDelta(8, 0, 4));
                startupBounded = starting.VelX is > 0 and <= 340;
                var horizontal = new InputState();
                var diagonal = new InputState();
                independentAxes = true;
                for (int i = 0; i < 90; i++)
                {
                    long x = i % 3 == 0 ? 1 : 0;
                    KbMapping.Apply(vpad, observed, horizontal, new MouseDelta(x, 0, 4));
                    KbMapping.Apply(vpad, observed, diagonal, new MouseDelta(x, 1, 4));
                    independentAxes &= Math.Abs(horizontal.VelX - diagonal.VelX) < 0.0001f;
                }
                var cancelling = new InputState();
                for (int i = 0; i < 40; i++)
                    KbMapping.Apply(vpad, observed, cancelling, new MouseDelta(8, 0, 4));
                float beforeZero = cancelling.VelX;
                KbMapping.Apply(vpad, observed, cancelling, new MouseDelta(0, 0, 4));
                zeroObservation = cancelling.VelX < beforeZero;
                KbMapping.ResetMotion(cancelling);
                KbMapping.Apply(vpad, observed, cancelling, new MouseDelta(0, 0, 4));
                motionReset = cancelling.VelX == 0 && cancelling.StickRX == 0;

                // Anti-deadzone must stop applying once the mouse has stopped.
                mc.GameDeadzone = 0.15f;
                KbMapping.Apply(vpad, mc, slow, new MouseDelta(1, 0, 4f));
                for (int i = 0; i < 12; i++) KbMapping.Apply(vpad, mc, slow, new MouseDelta(0, 0, 4f));
                stickCentered = XInput.Get(slot2, out var centered) && centered.Gamepad.sThumbRX == 0;

                string source = Path.GetTempFileName();
                string saved = Path.GetTempFileName();
                try
                {
                    File.WriteAllText(source, """
                        [stick_right]
                        smooth = 1
                        full_pps = 1000
                        game_deadzone = 0.1
                        max_deflection = 70
                        custom_curve = 1
                        curve_at_25 = 50
                        curve_at_50 = 60
                        curve_at_75 = 80
                        neutral_ms = 8
                        """);
                    KbConfigLoader.Save(KbConfigLoader.Load(source), saved);
                    var tuning = KbConfigLoader.Load(saved);

                    // At 25% input, the curve outputs 50% of the configured 10–70% range.
                    var tuned = new InputState();
                    for (int i = 0; i < 50; i++) KbMapping.Apply(vpad, tuning, tuned, new MouseDelta(1, 0, 4f));
                    customCurve = XInput.Get(slot2, out var curved) && curved.Gamepad.sThumbRX is >= 13106 and <= 13108;
                    for (int i = 0; i < 50; i++) KbMapping.Apply(vpad, tuning, tuned, new MouseDelta(3, 0, 8f));
                    customCurve &= XInput.Get(slot2, out var between) && between.Gamepad.sThumbRX is >= 14089 and <= 14091;

                    for (int i = 0; i < 50; i++) KbMapping.Apply(vpad, tuning, tuned, new MouseDelta(0, 8, 4f));
                    maxDeflection = XInput.Get(slot2, out var capped) && capped.Gamepad.sThumbRY is >= -22938 and <= -22936;

                    tuning.Smooth = 0.6f;
                    KbMapping.Apply(vpad, tuning, tuned, new MouseDelta(0, 0, 4f));
                    for (int i = 0; i < 8; i++) KbMapping.Apply(vpad, tuning, tuned, new MouseDelta(0, 0, 4f));
                    bool beforeTimeout = XInput.Get(slot2, out var active) && active.Gamepad.sThumbRY < 0;
                    KbMapping.Apply(vpad, tuning, tuned, new MouseDelta(0, 0, 4f));
                    customStop = beforeTimeout && XInput.Get(slot2, out var stopped) && stopped.Gamepad.sThumbRY == 0;
                }
                finally
                {
                    File.Delete(source);
                    File.Delete(saved);
                }
                vpad.Disconnect();
            }
            catch (Exception e) { L("mouse->stick test failed: " + e.Message); }
            L($"mouse velocity -> right stick  : {msStick}");
            L($"sparse motion -> steady stick  : {slowStick}");
            L($"packet cadence -> same velocity : {packetCadence}");
            L($"quantized counts -> correct gain : {quantizedGain}");
            L($"first motion -> bounded velocity : {startupBounded}");
            L($"X velocity independent of Y      : {independentAxes}");
            L($"zero observation ages velocity   : {zeroObservation}");
            L($"motion reset clears history      : {motionReset}");
            L($"mouse stopped -> exact center  : {stickCentered}");
            L($"saved curve -> tuned stick     : {customCurve}");
            L($"max deflection -> capped stick : {maxDeflection}");
            L($"neutral delay -> exact center  : {customStop}");
            if (!msStick || !slowStick || !packetCadence || !stickCentered || !customCurve || !maxDeflection || !customStop) rc = 1;
            if (!quantizedGain || !startupBounded || !independentAxes || !zeroObservation || !motionReset) rc = 1;

            // If raw input registers but never delivers (some hosts), cursor deltas must still flow.
            bool fallback = false, timestamped = false, cancelledMotion = false;
            try
            {
                var hs = new InputState();
                using var hooks = new KbHooks(new KbConfig(), hs, _ => { });
                hooks.Install();
                lock (hs.Lock) { hs.Dx = 1234; hs.Dy = -7; }
                var d = hooks.TakeDelta();
                fallback = d.Dx == 1234 && d.Dy == -7;
                long t1 = (long?)typeof(MouseDelta).GetProperty("Timestamp")?.GetValue(d) ?? 0;
                Thread.Sleep(1);
                var later = hooks.TakeDelta();
                long t2 = (long?)typeof(MouseDelta).GetProperty("Timestamp")?.GetValue(later) ?? 0;
                timestamped = t1 > 0 && t2 > t1;
                var accept = typeof(KbHooks).GetMethod("AddRaw",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                accept.Invoke(hooks, new object[] { 1L, 0L });
                accept.Invoke(hooks, new object[] { -1L, 0L });
                var cancelled = hooks.TakeDelta();
                cancelledMotion = cancelled.Dx == 0 && cancelled.Dy == 0
                    && typeof(MouseDelta).GetProperty("HadMotion")?.GetValue(cancelled) is true;
            }
            catch (Exception e) { L("raw fallback test failed: " + e.Message); }
            L($"silent raw -> cursor fallback  : {fallback}");
            L($"mouse drain -> QPC timestamp   : {timestamped}");
            L($"cancelled raw retains motion   : {cancelledMotion}");
            if (!fallback || !timestamped || !cancelledMotion) rc = 1;

            // This self-test does not pump WM_INPUT, so the engine must leave the fallback usable.
            bool fallbackUnclipped = false;
            try
            {
                var cfg = new KbConfig { MouseEnabled = true, LockCursor = true };
                cfg.Binds.Add(new KbBind(Target.RT, Src.MouseL));
                using var kb = new KbEngine { Config = cfg };
                var originalClip = Cursor.Clip;
                kb.Start();
                int slot = WaitForTestController(() => kb.ControllerSlot);
                lock (kb.State.Lock) { kb.State.Emulating = true; kb.State.Mouse[0] = true; }
                bool pressed = SpinWait.SpinUntil(() => XInput.Get(slot, out var s) && s.Gamepad.bRightTrigger == 255, 500);
                lock (kb.State.Lock) kb.State.Mouse[0] = false;
                bool released = SpinWait.SpinUntil(() => XInput.Get(slot, out var s) && s.Gamepad.bRightTrigger == 0, 500);
                fallbackUnclipped = pressed && released && Cursor.Clip == originalClip;
            }
            catch (Exception e) { L("cursor fallback engine test failed: " + e.Message); }
            L($"silent raw -> cursor stays free : {fallbackUnclipped}");
            if (!fallbackUnclipped) rc = 1;

            L(rc == 0 ? "selftest OK" : "selftest FAILED");
        }
        catch (Exception e)
        {
            L("selftest exception: " + e);
            rc = 2;
        }

        if (logPath is not null) log.Dispose();
        return rc;
    }

    private static int WaitForTestController(Func<int> getSlot)
    {
        int slot = -1;
        bool ready = SpinWait.SpinUntil(() =>
        {
            try
            {
                slot = getSlot();
                return slot >= 0 && XInput.Get(slot, out _);
            }
            catch (Nefarius.ViGEm.Client.Targets.Xbox360.Exceptions.Xbox360UserIndexNotReportedException)
            {
                return false;
            }
        }, 2000);
        return ready ? slot : throw new TimeoutException("Test controller did not become visible through XInput");
    }

    // Constructs the window, paints both tabs, optionally saves PNGs; catches any UI exception.
    private static int UiTest(string? logPath, string? shot)
    {
        AttachConsole(-1);
        var log = logPath is null ? Console.Out : new StreamWriter(logPath, false) { AutoFlush = true };
        void L(string s) { log.WriteLine(s); Console.WriteLine(s); }

        int rc = 0;
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            using (var slider = new NumField("Sensitivity", .1m, 20m, .1m, 2) { Size = new Size(220, 80) })
            {
                var drag = typeof(NumField).GetMethod("DragValue", System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance)!;
                drag.Invoke(slider, new object[] { -100 });
                if (slider.Value != .1m) throw new Exception("Slider minimum is not clamped");
                drag.Invoke(slider, new object[] { 1000 });
                if (slider.Value != 20m) throw new Exception("Slider maximum is not clamped");
                drag.Invoke(slider, new object[] { 110 });
                if (slider.Value <= .1m || slider.Value >= 20m || slider.Value * 10 != decimal.Truncate(slider.Value * 10))
                    throw new Exception("Slider step quantization failed");
                L("ui-test OK: numeric slider bounds and increments passed.");
            }

            using (var dial = new DialField("Sensitivity", .1m, 20m, .1m, 2) { Size = new Size(100, 115) })
            {
                var edit = dial.Controls.OfType<TextBox>().Single();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                void Commit() => typeof(Control).GetMethod("OnLeave", flags)!.Invoke(edit, new object[] { EventArgs.Empty });
                edit.Text = 2.5m.ToString(System.Globalization.CultureInfo.CurrentCulture); Commit();
                if (dial.Value != 2.5m) throw new Exception("Dial exact input was not committed");
                edit.Text = "999"; Commit();
                if (dial.Value != 20m) throw new Exception("Dial input exceeded the limit");
                edit.Text = "invalid"; Commit();
                if (dial.Value != 20m || edit.Text != 20m.ToString("F2", System.Globalization.CultureInfo.CurrentCulture))
                    throw new Exception("Invalid dial input did not restore the displayed value");
                edit.Text = "7";
                typeof(Control).GetMethod("OnKeyDown", flags)!.Invoke(edit, new object[] { new KeyEventArgs(Keys.Escape) });
                if (dial.Value != 20m || edit.Text != 20m.ToString("F2", System.Globalization.CultureInfo.CurrentCulture))
                    throw new Exception("Dial Escape did not cancel the edit");
                L("ui-test OK: dial exact input, bounds, invalid text and cancellation passed.");
            }

            using var f = new MainForm();
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(60, 60);
            f.Show();
            f.Activate();
            f.ShowTabForTest(true);
            Application.DoEvents();
            Thread.Sleep(500);
            Application.DoEvents();

            if (shot is not null) Snap(f, shot + "_pad.png");

            f.ShowTabForTest(false);
            Application.DoEvents();
            Thread.Sleep(400);
            Application.DoEvents();

            if (shot is not null) Snap(f, shot + "_kb.png");

            if (shot is not null) Snap(f, shot + "_overview.png");
            static IEnumerable<Control> Descendants(Control control)
            {
                yield return control;
                foreach (Control child in control.Controls)
                    foreach (var nested in Descendants(child)) yield return nested;
            }
            var kbTab = f.Controls.OfType<Control>().SelectMany(Descendants).OfType<KeysToGamepadTab>().Single();
            var padTab = f.Controls.OfType<Control>().SelectMany(Descendants).OfType<GamepadToKeysTab>().Single();
            f.WindowState = FormWindowState.Minimized;
            Application.DoEvents();
            if (kbTab.LiveUpdatesEnabled || padTab.LiveUpdatesEnabled) throw new Exception("Minimized window kept UI timers active");
            f.ShowTabForTest(true);
            if (kbTab.LiveUpdatesEnabled || padTab.LiveUpdatesEnabled) throw new Exception("Tab change restarted minimized UI timers");
            f.WindowState = FormWindowState.Normal;
            Application.DoEvents();
            if (!padTab.LiveUpdatesEnabled || kbTab.LiveUpdatesEnabled) throw new Exception("Restored window did not resume only the visible tab");
            f.ShowTabForTest(false);
            L("ui-test OK: minimized window suspends live UI timers and restore resumes visible tab.");
            var mouseButton = f.Controls.Find("MouseTuning", true).OfType<Button>().SingleOrDefault();
            var mappingsButton = f.Controls.Find("MappingsView", true).OfType<Button>().SingleOrDefault();
            var mouseSettings = f.Controls.Find("MouseSettings", true).SingleOrDefault();
            var mappings = f.Controls.Find("MappingsPanel", true).SingleOrDefault();
            if (mouseButton is null || mappingsButton is null || mouseSettings is null || mappings is null)
            {
                L("ui-test FAILED: missing mouse settings navigation");
                rc = 1;
            }
            else
            {
                mouseButton.PerformClick();
                Application.DoEvents();
                if (!mouseSettings.Visible || mappings.Visible)
                {
                    L("ui-test FAILED: mouse settings view did not open");
                    rc = 1;
                }
                if (shot is not null) Snap(f, shot + "_mouse.png");
                var normalSize = f.Size;
                f.Size = f.MinimumSize;
                Application.DoEvents();
                if (shot is not null) Snap(f, shot + "_compact.png");
                foreach (string section in new[] { "CurveSection", "FilterSection", "MouseTuning" })
                {
                    var sectionButton = f.Controls.Find(section, true).OfType<Button>().Single();
                    sectionButton.PerformClick();
                    Application.DoEvents();
                    if (shot is not null) Snap(f, shot + "_compact_" + section + ".png");
                }
                f.Controls.Find("OverviewSection", true).OfType<Button>().Single().PerformClick();
                Application.DoEvents();
                if (shot is not null) Snap(f, shot + "_compact_overview.png");
                var compactController = (ControllerSurface)f.Controls.Find("ControllerOverview", true).Single();
                var compactImage = compactController.RenderedControllerBounds;
                var anchorA = ControllerSurface.GetAnchor(Target.A);
                typeof(ControllerSurface).GetMethod("OnMouseMove", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(compactController, new object[] { new MouseEventArgs(MouseButtons.None, 0,
                        (int)(compactImage.Left + compactImage.Width * anchorA.X), (int)(compactImage.Top + compactImage.Height * anchorA.Y), 0) });
                Application.DoEvents();
                if (shot is not null) Snap(f, shot + "_compact_arrow_A.png");
                typeof(ControllerSurface).GetMethod("OnMouseLeave", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(compactController, new object[] { EventArgs.Empty });
                f.Size = normalSize;
                foreach (string section in new[] { "CurveSection", "FilterSection", "MouseTuning" })
                {
                    f.Controls.Find(section, true).OfType<Button>().Single().PerformClick();
                    Application.DoEvents();
                    if (shot is not null) Snap(f, shot + "_" + section + ".png");
                }
                f.Controls.Find("OverviewSection", true).OfType<Button>().Single().PerformClick();
                Application.DoEvents();
                var controller = (ControllerSurface)f.Controls.Find("ControllerOverview", true).Single();
                using (var bitmap = new Bitmap(controller.Width, controller.Height))
                    controller.DrawToBitmap(bitmap, controller.ClientRectangle);
                var imageBounds = controller.RenderedControllerBounds;
                int hitX = (int)(imageBounds.Left + imageBounds.Width * anchorA.X);
                int hitY = (int)(imageBounds.Top + imageBounds.Height * anchorA.Y);
                typeof(ControllerSurface).GetMethod("OnMouseMove", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(controller, new object[] { new MouseEventArgs(MouseButtons.None, 0, hitX, hitY, 0) });
                Application.DoEvents();
                if (shot is not null) Snap(f, shot + "_arrow_A.png");
                typeof(ControllerSurface).GetMethod("OnMouseDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(controller, new object[] { new MouseEventArgs(MouseButtons.Left, 1, hitX, hitY, 0) });
                Control? owner = controller;
                while (owner is not null && owner is not ICaptureTab) owner = owner.Parent;
                if (owner is not ICaptureTab capture || !capture.Capturing) throw new Exception("Controller click did not start binding capture");
                capture.CaptureKey(0, true);
                if (capture.Capturing) throw new Exception("Controller binding cancellation failed");

                // Test mouse capture via IMessageFilter on a child control and Tab key via ProcessCmdKey.
                typeof(ControllerSurface).GetMethod("OnMouseDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(controller, new object[] { new MouseEventArgs(MouseButtons.Left, 1, hitX, hitY, 0) });
                var rDown = Message.Create(mappingsButton.Handle, 0x0204, 0, 0);
                if (!((IMessageFilter)f).PreFilterMessage(ref rDown) || capture.Capturing)
                    throw new Exception("IMessageFilter failed to capture mouse button on child control");
                var rUp = Message.Create(mappingsButton.Handle, 0x0205, 0, 0);
                if (!((IMessageFilter)f).PreFilterMessage(ref rUp))
                    throw new Exception("IMessageFilter failed to swallow paired mouse up");

                typeof(ControllerSurface).GetMethod("OnMouseDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(controller, new object[] { new MouseEventArgs(MouseButtons.Left, 1, hitX, hitY, 0) });
                mappingsButton.Focus();
                var tabMsg = Message.Create(mappingsButton.Handle, 0x0100, (nint)Keys.Tab, 0);
                var procCmd = typeof(Control).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                if (!(bool)procCmd.Invoke(f, new object[] { tabMsg, Keys.Tab })! || capture.Capturing)
                    throw new Exception("ProcessCmdKey failed to capture Tab while button was focused");

                L("ui-test OK: interactive controller hit testing, mouse filter and Tab key capture passed.");
                mappingsButton.PerformClick();
                Application.DoEvents();
                if (mouseSettings.Visible || !mappings.Visible)
                {
                    L("ui-test FAILED: mappings view did not reopen");
                    rc = 1;
                }
                var listView = mappings.Controls.OfType<ListView>().Single();
                if (!listView.Items.Cast<ListViewItem>().Any(it => it.Text == "Guide"))
                {
                    L("ui-test FAILED: Target.Guide missing from bindings list");
                    rc = 1;
                }
            }

            // Import routing: a keys→gamepad preset must land on the kb tab from any tab.
            const string vortex = @"C:\Users\Admin\Downloads\vortex1M(6).rewasd";
            if (File.Exists(vortex))
            {
                string rep = f.ImportForTest(vortex);
                L("import routing:");
                foreach (var line in rep.Split('\n')) L("  " + line);
                if (!rep.StartsWith("applied=True") || !rep.Contains("kbBinds=18") || !rep.Contains("kbLayers=3"))
                {
                    L("ui-test FAILED: import did not route to the kb tab");
                    rc = 1;
                }
                if (shot is not null) { Application.DoEvents(); Thread.Sleep(300); Application.DoEvents(); Snap(f, shot + "_imported.png"); }
                f.LayerForTest(0);   // show the imported shift layer in the editor
                Application.DoEvents(); Thread.Sleep(300); Application.DoEvents();
                if (shot is not null) Snap(f, shot + "_layer.png");
            }

            f.Close();
            if (rc == 0) L("ui-test OK: both modes painted and mouse settings navigation passed.");
        }
        catch (Exception e)
        {
            L("ui-test FAILED: " + e);
            rc = 1;
        }

        if (logPath is not null) log.Dispose();
        return rc;
    }

    // Imports a .rewasd preset (or the built-in samples) and prints what we could represent.
    private static int RewasdTest(string? logPath, string? file)
    {
        AttachConsole(-1);
        var log = logPath is null ? Console.Out : new StreamWriter(logPath, false) { AutoFlush = true };
        void L(string s) { log.WriteLine(s); Console.WriteLine(s); }

        int rc = 0;
        var files = new List<string>();
        if (file is not null) files.Add(file);
        else
        {
            files.Add(@"C:\Users\Public\Documents\reWASD\Presets\Gamepad to Keyboard and Mouse.rewasd");
            files.Add(@"C:\Users\Public\Documents\reWASD\Presets\Keyboard and Mouse to Gamepad.rewasd");
            files.Add(@"C:\Users\Admin\Downloads\vortex1M(6).rewasd");
        }

        foreach (var f in files)
        {
            L("=== " + f);
            if (!File.Exists(f)) { L("  (missing)"); rc = 1; continue; }
            try
            {
                var r = Rewasd.Import(f);
                L($"  direction : {(r.Profile is not null ? "Gamepad→K&M " : "")}{(r.Config is not null ? "K&M→Gamepad" : "")}".TrimEnd());

                if (r.Profile is not null)
                {
                    L($"  pad: imported {r.ProfileImported}, skipped {r.ProfileSkipped}   RS→mouse={r.Profile.RightStickToMouse} LS→mouse={r.Profile.LeftStickToMouse}");
                    foreach (var b in r.Profile.Binds) L($"     {b.Input,-6} -> {b.Describe()}");
                }

                if (r.Config is not null)
                {
                    var c = r.Config;
                    L($"  kb: imported {r.ConfigImported}, skipped {r.ConfigSkipped}   mouse={c.MouseEnabled}");
                    L($"     LStick U/D/L/R = {KbConfigLoader.KeyToName(c.LUp)}/{KbConfigLoader.KeyToName(c.LDown)}/{KbConfigLoader.KeyToName(c.LLeft)}/{KbConfigLoader.KeyToName(c.LRight)}, Walk={KbConfigLoader.KeyToName(c.WalkKey)}");
                    foreach (var b in c.Binds) L($"     {b.Target,-6} <- {KbConfigLoader.KeyToName(b.Source)}");
                    foreach (var ly in c.Layers)
                    {
                        L($"  layer '{ly.Name}'  activate={string.Join(",", ly.Activate.Select(KbConfigLoader.KeyToName))}  toggle={ly.Toggle}");
                        void V(string k, int? v) { if (v is int x) L($"     {k,-12} = {KbConfigLoader.KeyToName(x)}"); }
                        V("lstick_up", ly.LUp); V("lstick_down", ly.LDown); V("lstick_left", ly.LLeft); V("lstick_right", ly.LRight);
                        V("rstick_up", ly.RUp); V("rstick_down", ly.RDown); V("rstick_left", ly.RLeft); V("rstick_right", ly.RRight);
                        foreach (var b in ly.Binds) L($"     {b.Target,-6} <- {KbConfigLoader.KeyToName(b.Source)}");
                        if (ly.Cleared.Count > 0) L("     clear          = " + string.Join(",", ly.Cleared));
                    }
                }

                foreach (var n in r.Notes) L("  note: " + n);
            }
            catch (Exception e) { L("  FAILED: " + e.Message); rc = 1; }
        }

        L(rc == 0 ? "rewasd-test OK" : "rewasd-test had problems");
        if (logPath is not null) log.Dispose();
        return rc;
    }

    private static void Snap(Form f, string path)
    {
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
