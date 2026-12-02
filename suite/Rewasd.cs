using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace PadSuite;

/// <summary>Outcome of importing a .rewasd preset.</summary>
public sealed class RewasdImportResult
{
    public PadProfile? Profile;      // gamepad -> keyboard/mouse side
    public KbConfig? Config;         // keyboard/mouse -> gamepad side

    public int ProfileImported, ProfileSkipped;
    public int ConfigImported, ConfigSkipped;

    public List<string> Notes = new();

    public bool Any => Profile is not null || Config is not null;
}

/// <summary>
/// Reads a reWASD .rewasd preset (JSON, schemaVersion 3) and turns the parts we can
/// represent into a <see cref="PadProfile"/> and/or a <see cref="KbConfig"/>.
/// Combos, turbo/onetime activators, wheel and pauses are best-effort or skipped, with a note.
/// </summary>
public static class Rewasd
{
    private const uint MAPVK_VSC_TO_VK_EX = 3;

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    // ---- public API -----------------------------------------------------

    public static RewasdImportResult Import(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return Import(doc.RootElement);
    }

    /// <summary>File picker for the Import buttons.</summary>
    public static string? PickFile(IWin32Window owner)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Import reWASD config",
            Filter = "reWASD presets (*.rewasd)|*.rewasd|All files (*.*)|*.*",
            CheckFileExists = true,
        };
        return dlg.ShowDialog(owner) == DialogResult.OK ? dlg.FileName : null;
    }

    /// <summary>Short human summary of what an import produced, for a message box or the status line.</summary>
    public static string Summarize(RewasdImportResult r)
    {
        var sb = new StringBuilder();
        if (r.Profile is not null) sb.AppendLine($"Gamepad → keys: {r.ProfileImported} bound, {r.ProfileSkipped} skipped.");
        if (r.Config is not null) sb.AppendLine($"Keys → gamepad: {r.ConfigImported} bound, {r.ConfigSkipped} skipped.");
        if (!r.Any) sb.AppendLine("Nothing importable found.");
        foreach (var n in r.Notes) sb.AppendLine("• " + n);
        return sb.ToString().TrimEnd();
    }

    public static RewasdImportResult Import(JsonElement root)
    {
        var res = new RewasdImportResult();

        // deviceId -> whether it's a gamepad (all other hardware is treated as keyboard/mouse).
        var devices = new Dictionary<int, bool>();
        var isMouseDev = new Dictionary<int, bool>();
        if (root.TryGetProperty("devices", out var dv) && dv.TryGetProperty("hardware", out var hw)
            && hw.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in hw.EnumerateArray())
            {
                int id = Int(d, "id", -1);
                string name = Str(d, "name").ToLowerInvariant();
                if (id < 0) continue;
                devices[id] = name.Contains("gamepad") || name.Contains("controller");
                isMouseDev[id] = name.Contains("mouse");
            }
        }

        // Base shift: reWASD omits shiftId on mappings that live in the default layer.
        int baseShift = 1;
        if (root.TryGetProperty("shifts", out var shifts) && shifts.ValueKind == JsonValueKind.Array)
            foreach (var s in shifts.EnumerateArray())
            {
                int id = Int(s, "id", -1);
                if (id > 0 && id < baseShift) baseShift = id;
            }

        // mask id -> (deviceId, buttonId)
        var masks = new Dictionary<int, (int dev, int btn)>();
        if (root.TryGetProperty("masks", out var mk) && mk.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in mk.EnumerateArray())
            {
                int id = Int(m, "id", -1);
                if (id < 0) continue;
                if (m.TryGetProperty("set", out var set) && set.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in set.EnumerateArray())
                    {
                        if (s.TryGetProperty("buttonId", out _) || s.TryGetProperty("stick", out _))
                        {
                            masks[id] = (Int(s, "deviceId", -1), Int(s, "buttonId", -1));
                            break;
                        }
                    }
                }
            }
        }

        var pad = new PadProfile();
        var kb = BlankConfig();
        bool padTouched = false, kbTouched = false;
        int shifted = 0;

        if (root.TryGetProperty("mappings", out var maps) && maps.ValueKind == JsonValueKind.Array)
        {
            // Presets with an explicit jump to shift 1 distinguish it from the implicit base.
            if (maps.EnumerateArray().Any(map => map.TryGetProperty("jumpToLayer", out var jump)
                && Int(jump, "layer", -1) == 1))
                baseShift = 0;
            foreach (var map in maps.EnumerateArray())
            {
                if (!map.TryGetProperty("condition", out var cond)) continue;
                if (!cond.TryGetProperty("mask", out var me)) continue;

                int shiftId = cond.TryGetProperty("shiftId", out var sh) && sh.ValueKind == JsonValueKind.Number
                    ? sh.GetInt32() : baseShift;

                int mid = Int(me, "id", -1);
                if (!masks.TryGetValue(mid, out var src)) continue;
                bool srcIsPad = devices.TryGetValue(src.dev, out var isPad) && isPad;

                if (shiftId != baseShift)
                {
                    // Shift layers on the keyboard/mouse side become real layers (built below);
                    // gamepad-side shifts are not representable and are counted as skipped.
                    if (!srcIsPad) continue;
                    shifted++;
                    continue;
                }

                if (!map.TryGetProperty("macros", out var macros) || macros.ValueKind != JsonValueKind.Array)
                    continue;

                if (srcIsPad) ImportPadMapping(map, macros, src.btn, pad, res, ref padTouched);
                else ImportKbMapping(map, macros, src.dev, src.btn, kb, res, isMouseDev, ref kbTouched);
            }
        }

        BuildLayers(root, maps, masks, devices, isMouseDev, baseShift, kb, res, ref kbTouched);
        if (kbTouched) ImportMouseSettings(root, kb, res);
        if (shifted > 0) res.Notes.Add($"skipped {shifted} gamepad-side shift mapping(s)");

        if (padTouched) res.Profile = pad;
        if (kbTouched) res.Config = kb;
        if (!res.Any) res.Notes.Add("no mappings we can represent were found");
        return res;
    }

    private static void ImportMouseSettings(JsonElement root, KbConfig config, RewasdImportResult result)
    {
        if (!root.TryGetProperty("devices", out var devices)
            || !devices.TryGetProperty("hardware", out var hardware)
            || hardware.ValueKind != JsonValueKind.Array) return;
        foreach (var device in hardware.EnumerateArray())
        {
            if (!Str(device, "name").Contains("mouse", StringComparison.OrdinalIgnoreCase)
                || !device.TryGetProperty("default", out var defaults)
                || !defaults.TryGetProperty("stick", out var stick)) continue;

            config.ImportedMouse = ReadMouseSettings(stick, null);
            if (device.TryGetProperty("shifts", out var shifts) && shifts.ValueKind == JsonValueKind.Array)
                foreach (var shift in shifts.EnumerateArray())
                {
                    int id = Int(shift, "shiftId", -1);
                    var layer = config.Layers.Find(candidate => candidate.ImportId == id);
                    if (layer is not null && shift.TryGetProperty("stick", out var settings))
                        layer.ImportedMouse = ReadMouseSettings(settings, config.ImportedMouse);
                }
            result.Notes.Add("Imported mouse curves and relative axis scales. Mouse gain and smoothing use PadSuite's input model.");
            return;
        }
    }

    private static RewasdMouseSettings ReadMouseSettings(JsonElement stick, RewasdMouseSettings? fallback)
    {
        RewasdCurvePoint[] ReadCurve(string axis, RewasdCurvePoint[]? inherited)
        {
            if (!stick.TryGetProperty("curves", out var curves)
                || !curves.TryGetProperty("points", out var points)
                || !points.TryGetProperty(axis, out var values) || values.ValueKind != JsonValueKind.Array)
                return inherited ?? Array.Empty<RewasdCurvePoint>();
            return values.EnumerateArray()
                .Select(p => new RewasdCurvePoint(
                    Math.Min(Int(p, "value", -1), 32767),
                    Math.Min(Int(p, "travel", -1), 32767)))
                .Where(p => p.Value is >= 0 and <= 32767 && p.Travel is >= 0 and <= 32767)
                .OrderBy(p => p.Value).DistinctBy(p => p.Value).ToArray();
        }

        return new RewasdMouseSettings(
            Math.Clamp(Int(stick, "scaleFactorX", fallback?.ScaleX ?? 400), 1, 32767),
            Math.Clamp(Int(stick, "scaleFactorY", fallback?.ScaleY ?? 400), 1, 32767),
            Math.Clamp(Int(stick, "smoothing", fallback?.Smoothing ?? 0), 0, 100),
            Math.Clamp(Int(stick, "noiseFilter", fallback?.NoiseFilter ?? 0), 0, 20),
            ReadCurve("horizontal", fallback?.Horizontal), ReadCurve("vertical", fallback?.Vertical));
    }

    // ---- shift layers (reWASD jumpToLayer) ------------------------------

    /// <summary>A single mapping output: a gamepad target, or one of the eight stick directions.</summary>
    private readonly record struct OutSpec(bool IsStick, int StickBtn, Target Target)
    {
        public bool Valid => IsStick || Target != Target.None;
    }

    /// <summary>
    /// reWASD turns its Shift layers into a state machine of <c>jumpToLayer</c> mappings.
    /// Layer 0 is the base; layer N (N&gt;0) matches shift id N. A base-layer mapping that jumps
    /// to layer N is that layer's activation source; the outputs of shift N are its overrides.
    /// </summary>
    private static void BuildLayers(JsonElement root, JsonElement maps,
                                    Dictionary<int, (int dev, int btn)> masks,
                                    Dictionary<int, bool> devices, Dictionary<int, bool> isMouseDev,
                                    int baseShift, KbConfig kb, RewasdImportResult res, ref bool touched)
    {
        if (!root.TryGetProperty("shifts", out var shifts) || shifts.ValueKind != JsonValueKind.Array)
            return;

        var names = new Dictionary<int, string>();
        var layerUninherit = new Dictionary<int, HashSet<int>>();
        var unherit = new HashSet<int>();
        foreach (var s in shifts.EnumerateArray())
        {
            int id = Int(s, "id", -1);
            if (id < 0) continue;
            names[id] = Str(s, "description");
            if (s.TryGetProperty("unheritableMasks", out var um) && um.ValueKind == JsonValueKind.Array)
            {
                var excluded = new HashSet<int>();
                foreach (var x in um.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.Number) excluded.Add(x.GetInt32());
                layerUninherit[id] = excluded;
                if (id == baseShift) unherit = excluded;
            }
        }

        if (maps.ValueKind != JsonValueKind.Array) return;

        // Base-layer jump mappings activate a layer; base-layer outputs give the per-mask default.
        var activate = new Dictionary<int, List<int>>();
        var baseOut = new Dictionary<int, OutSpec>();
        foreach (var map in maps.EnumerateArray())
        {
            if (!map.TryGetProperty("condition", out var cond) || !cond.TryGetProperty("mask", out var me)) continue;
            int shiftId = cond.TryGetProperty("shiftId", out var sh) && sh.ValueKind == JsonValueKind.Number
                ? sh.GetInt32() : baseShift;
            int mid = Int(me, "id", -1);
            if (!masks.TryGetValue(mid, out var src)) continue;
            bool mouseDev = isMouseDev.TryGetValue(src.dev, out var m) && m;
            if (devices.TryGetValue(src.dev, out var isPad) && isPad) continue;

            if (map.TryGetProperty("jumpToLayer", out var jl) && jl.ValueKind == JsonValueKind.Object)
            {
                int to = Int(jl, "layer", -1);
                int source = ResolveSource(mouseDev, src.btn);
                if (source == Src.None) continue;
                if (baseShift == 0 && to >= 0 && (to == 0 || names.ContainsKey(to))
                    && (shiftId == 0 || names.ContainsKey(shiftId)))
                {
                    var trigger = me.TryGetProperty("activator", out var activator) ? Str(activator, "type") : "";
                    if (trigger is "" or "single" or "release")
                        kb.LayerJumps.Add(new KbLayerJump(shiftId, to, source, trigger == "release"));
                }
                if (shiftId != baseShift || to <= baseShift) continue;
                (activate.TryGetValue(to, out var list) ? list : activate[to] = new List<int>()).Add(source);
            }
            else if (shiftId == baseShift && map.TryGetProperty("macros", out var macros) && macros.ValueKind == JsonValueKind.Array)
            {
                var spec = ReadOut(macros);
                if (spec.Valid) baseOut[mid] = spec;
            }
        }

        if (baseShift == 0)
            foreach (var jump in kb.LayerJumps)
                if (jump.To != 0) activate.TryAdd(jump.To, new List<int>());
        if (activate.Count == 0) return;

        // For each activated layer, take shift N's own outputs and clear the unheritable base
        // masks it does not respecify.
        var specified = new HashSet<int>();
        foreach (var (layerNo, sources) in activate)
        {
            var L = new KbLayer { Name = names.TryGetValue(layerNo, out var n) && n.Length > 0 ? n : "Layer " + layerNo };
            if (baseShift == 0) L.ImportId = layerNo;
            L.Activate.AddRange(sources);
            specified.Clear();

            foreach (var map in maps.EnumerateArray())
            {
                if (!map.TryGetProperty("condition", out var cond) || !cond.TryGetProperty("mask", out var me)) continue;
                int shiftId = cond.TryGetProperty("shiftId", out var sh) && sh.ValueKind == JsonValueKind.Number
                    ? sh.GetInt32() : baseShift;
                if (shiftId != layerNo) continue;
                int mid = Int(me, "id", -1);
                if (!masks.TryGetValue(mid, out var src)) continue;
                if (devices.TryGetValue(src.dev, out var isPad) && isPad) continue;
                if (map.TryGetProperty("jumpToLayer", out _)) continue;
                if (!map.TryGetProperty("macros", out var macros) || macros.ValueKind != JsonValueKind.Array) continue;

                var spec = ReadOut(macros);
                int source = ResolveSource(isMouseDev.TryGetValue(src.dev, out var mm) && mm, src.btn);
                if (source == Src.None) continue;
                bool hasOffset = ReadRightStickOffset(map, macros, source, res, out var offset);
                if (!spec.Valid && !hasOffset) continue;
                specified.Add(mid);
                if (spec.Valid)
                {
                    ApplyOut(L, spec, source);
                    if (!spec.IsStick && source != Src.None && IsSimultaneousHold(map, macros))
                        foreach (var target in HeldButtons(macros).Where(t => t != spec.Target))
                            ApplyOut(L, new OutSpec(false, 0, target), source);
                }
                if (hasOffset)
                {
                    L.RightStickOffsets.Add(offset);
                    res.Notes.Add($"imported held right-stick offset in '{L.Name}': {KbConfigLoader.KeyToName(source)} -> ({offset.X}, {offset.Y})");
                }
            }

            var excluded = baseShift == 0 ? layerUninherit.GetValueOrDefault(layerNo) : unherit;
            foreach (int mid in excluded ?? Enumerable.Empty<int>())
                if (!specified.Contains(mid) && baseOut.TryGetValue(mid, out var spec))
                    ApplyOut(L, spec, Src.None);
            if (baseShift == 0 && excluded is { Count: > 0 }
                && !L.Binds.Any() && L.LUp == 0 && L.LDown == 0 && L.LLeft == 0 && L.LRight == 0)
                L.Passthrough = true;
            if (baseShift == 0 && !L.Passthrough)
            {
                bool hasEnter = kb.LayerJumps.Any(j => j.From == 0 && j.To == layerNo && !j.OnRelease);
                bool hasPressExit = kb.LayerJumps.Any(j => j.From == layerNo && j.To == 0 && !j.OnRelease);
                bool hasReleaseExit = kb.LayerJumps.Any(j => j.From == layerNo && j.OnRelease);
                if (hasEnter && hasPressExit && !hasReleaseExit) L.Toggle = true;
            }

            PruneLayer(L, kb);

            bool meaningful =
                L.Binds.Count > 0 || L.Cleared.Count > 0 || L.RightStickOffsets.Count > 0 ||
                L.LUp is not null || L.LDown is not null || L.LLeft is not null || L.LRight is not null ||
                L.RUp is not null || L.RDown is not null || L.RLeft is not null || L.RRight is not null ||
                L.WalkKey is not null || L.MouseAimKey is not null || L.MouseEnabled is not null ||
                L.SensX is not null || L.SensY is not null || L.Curve is not null ||
                L.MaxDeflection is not null || L.Passthrough;
            if (!meaningful && L.ImportId == 0) continue;

            kb.Layers.Add(L);
        }

        if (kb.Layers.Count > 0)
        {
            touched = true;
            res.Notes.Add($"imported {kb.Layers.Count} shift layer(s): " +
                          string.Join(", ", kb.Layers.Select(l => l.Name)));
        }
    }

    /// <summary>Reads a mapping's gamepad output (a button, or a stick direction).</summary>
    private static OutSpec ReadOut(JsonElement macros)
    {
        foreach (var m in macros.EnumerateArray())
        {
            if (!m.TryGetProperty("gamepad", out var g)) continue;
            int btn = Int(g, "buttonId", -1);
            if (btn is >= 47 and <= 50 && g.TryGetProperty("absolute", out var absolute)
                && absolute.ValueKind == JsonValueKind.False) continue;
            if (btn is 40 or 41 or 42 or 43 or 47 or 48 or 49 or 50) return new OutSpec(true, btn, Target.None);
            var t = TargetFromButtonId(btn);
            if (t is not null) return new OutSpec(false, 0, t.Value);
        }
        return new OutSpec(false, 0, Target.None);
    }

    private static bool ReadRightStickOffset(JsonElement map, JsonElement macros, int source,
                                            RewasdImportResult res, out KbStickOffset offset)
    {
        offset = default;
        long x = 0, y = 0;
        bool found = false;
        foreach (var macro in macros.EnumerateArray())
        {
            if (!macro.TryGetProperty("gamepad", out var gp)) continue;
            int button = Int(gp, "buttonId", -1);
            if (button is < 47 or > 50 || !gp.TryGetProperty("absolute", out var absolute)
                || absolute.ValueKind != JsonValueKind.False) continue;
            if (!gp.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Number
                || !value.TryGetInt32(out int amount) || amount is < 0 or > 32767)
                throw new FormatException("Relative right-stick value must be 0..32767");
            found = true;
            if (button == 47) y += amount;
            else if (button == 48) y -= amount;
            else if (button == 49) x -= amount;
            else x += amount;
        }
        if (!found || source == Src.None) return false;

        if (!IsSimultaneousHold(map, macros))
        {
            res.Notes.Add("skipped timed/non-hold relative stick macro; only simultaneous holds are supported");
            return false;
        }
        offset = new KbStickOffset(source, (int)Math.Clamp(x, -32767, 32767), (int)Math.Clamp(y, -32767, 32767));
        return true;
    }

    private static bool IsSimultaneousHold(JsonElement map, JsonElement macros)
    {
        var mask = map.GetProperty("condition").GetProperty("mask");
        bool held = !mask.TryGetProperty("activator", out var activator)
            || ((Str(activator, "type") is "" or "single") && (Str(activator, "mode") is "" or "hold_until_release"));
        return held && macros.EnumerateArray().All(m => m.TryGetProperty("gamepad", out var gp)
            && !gp.TryGetProperty("action", out _) && m.EnumerateObject().All(p => p.Name == "gamepad"));
    }

    private static IEnumerable<Target> HeldButtons(JsonElement macros) =>
        macros.EnumerateArray()
            .Select(m => TargetFromButtonId(Int(m.GetProperty("gamepad"), "buttonId", -1)))
            .OfType<Target>().Distinct();

    /// <summary>Writes a mapping output into a layer, with the given source (Src.None clears it).</summary>
    private static void ApplyOut(KbLayer L, OutSpec spec, int source)
    {
        if (spec.IsStick)
        {
            switch (spec.StickBtn)
            {
                case 40: L.LUp = source; break;
                case 41: L.LDown = source; break;
                case 42: L.LLeft = source; break;
                case 43: L.LRight = source; break;
                case 47: L.RUp = source; break;
                case 48: L.RDown = source; break;
                case 49: L.RLeft = source; break;
                case 50: L.RRight = source; break;
            }
            return;
        }

        if (source != Src.None)
        {
            if (!L.Binds.Any(b => b.Target == spec.Target && b.Source == source))
                L.Binds.Add(new KbBind(spec.Target, source));
        }
        else if (!L.Cleared.Contains(spec.Target)) L.Cleared.Add(spec.Target);
    }

    /// <summary>Drops overrides that merely repeat the base config, so a layer shows only what it changes.</summary>
    private static void PruneLayer(KbLayer L, KbConfig kb)
    {
        static int? Eq(int? lv, int bv) => lv is int v && v == bv ? null : lv;
        L.LUp = Eq(L.LUp, kb.LUp); L.LDown = Eq(L.LDown, kb.LDown);
        L.LLeft = Eq(L.LLeft, kb.LLeft); L.LRight = Eq(L.LRight, kb.LRight);
        L.RUp = Eq(L.RUp, kb.RUp); L.RDown = Eq(L.RDown, kb.RDown);
        L.RLeft = Eq(L.RLeft, kb.RLeft); L.RRight = Eq(L.RRight, kb.RRight);
        L.WalkKey = Eq(L.WalkKey, kb.WalkKey);

        var inherited = L.Binds.GroupBy(b => b.Target)
            .Where(g => g.Select(b => b.Source).ToHashSet().SetEquals(
                kb.Binds.Where(b => b.Target == g.Key).Select(b => b.Source)))
            .Select(g => g.Key).ToHashSet();
        L.Binds.RemoveAll(b => inherited.Contains(b.Target));
        L.Cleared.RemoveAll(t => !kb.Binds.Any(k => k.Target == t));  // nothing to clear
        L.Cleared.RemoveAll(t => L.Binds.Any(b => b.Target == t));    // bound wins over cleared
    }

    // A config with the stick keys and mouse-stick cleared, so an import starts from a clean slate
    // rather than the built-in WASD defaults.
    private static KbConfig BlankConfig() => new()
    {
        LUp = 0, LDown = 0, LLeft = 0, LRight = 0,
        RUp = 0, RDown = 0, RLeft = 0, RRight = 0,
        WalkKey = 0, MouseAimKey = Src.None, MouseEnabled = false,
    };

    // ---- gamepad -> keyboard/mouse -------------------------------------

    private static void ImportPadMapping(JsonElement map, JsonElement macros, int gpBtn,
                                         PadProfile pad, RewasdImportResult res, ref bool touched)
    {
        var gp = GpFromButtonId(gpBtn);
        if (gp is null) { res.ProfileSkipped++; return; }

        // Stick directions drive the mouse; enable the matching stick->mouse option.
        foreach (var m in macros.EnumerateArray())
        {
            if (IsMouseDir(m, out _))
            {
                if (IsRightStick(gpBtn)) { pad.RightStickToMouse = true; touched = true; }
                else if (IsLeftStick(gpBtn)) { pad.LeftStickToMouse = true; touched = true; }
                return;
            }
        }

        // Prefer a clean single key / mouse-button press.
        (Act act, int code)? clean = null;
        (Act act, int code)? bestEffort = null;
        bool simplified = false, wheel = false;

        foreach (var m in macros.EnumerateArray())
        {
            if (m.TryGetProperty("keyboard", out var kb))
            {
                int vk = KeyboardVk(kb);
                if (vk <= 0) continue;
                if (!kb.TryGetProperty("action", out _)) { clean ??= (Act.Key, vk); }
                else { bestEffort ??= (Act.Key, vk); simplified = true; }
            }
            else if (m.TryGetProperty("mouse", out var ms))
            {
                if (ms.TryGetProperty("buttonId", out var mb))
                {
                    int code = MouseCode(Int(ms, "buttonId", 0));
                    if (code >= 0) clean ??= (Act.MouseBtn, code);
                }
                else if (ms.TryGetProperty("wheel", out _)) wheel = true;
            }
        }

        var pick = clean ?? bestEffort;
        if (pick is null)
        {
            if (wheel) res.Notes.Add($"skipped mouse-wheel binding ({gp})");
            res.ProfileSkipped++;
            return;
        }

        pad.Set(gp.Value, pick.Value.act, pick.Value.code);
        touched = true;
        res.ProfileImported++;
        if (simplified) res.Notes.Add($"simplified macro -> single key ({gp})");
    }

    // ---- keyboard/mouse -> gamepad -------------------------------------

    private static void ImportKbMapping(JsonElement map, JsonElement macros, int devId, int btn,
                                        KbConfig kb, RewasdImportResult res,
                                        Dictionary<int, bool> isMouseDev, ref bool touched)
    {
        // Output target comes from the first gamepad macro.
        JsonElement gp = default;
        bool haveGp = false;
        foreach (var m in macros.EnumerateArray())
            if (m.TryGetProperty("gamepad", out var g)) { gp = g; haveGp = true; break; }

        if (!haveGp) { res.ConfigSkipped++; return; }

        int outBtn = Int(gp, "buttonId", -1);
        if (outBtn < 0) { res.ConfigSkipped++; return; }

        // Resolve the source key / mouse button from the mask device kind.
        bool mouseDev = isMouseDev.TryGetValue(devId, out var mm) && mm;

        // A mouse-position zone feeding a gamepad stick direction == "mouse drives the right stick".
        if (mouseDev && btn is >= 64 and <= 67 && outBtn is >= 47 and <= 50)
        {
            kb.MouseEnabled = true;
            touched = true;
            res.ConfigImported++;
            return;
        }

        int source = ResolveSource(mouseDev, btn);
        if (source == Src.None) { res.ConfigSkipped++; return; }

        // Stick-direction outputs configure the stick keys; everything else is a button bind.
        if (outBtn is 40 or 41 or 42 or 43 or 47 or 48 or 49 or 50)
        {
            switch (outBtn)
            {
                case 40: kb.LUp = source; break;
                case 41: kb.LDown = source; break;
                case 42: kb.LLeft = source; break;
                case 43: kb.LRight = source; break;
                case 47: kb.RUp = source; break;
                case 48: kb.RDown = source; break;
                case 49: kb.RLeft = source; break;
                case 50: kb.RRight = source; break;
            }
            touched = true;
            res.ConfigImported++;
            return;
        }

        var target = TargetFromButtonId(outBtn);
        if (target is null) { res.ConfigSkipped++; return; }

        if (IsSimultaneousHold(map, macros))
            foreach (var held in HeldButtons(macros)) kb.Binds.Add(new KbBind(held, source));
        else kb.Binds.Add(new KbBind(target.Value, source));
        touched = true;
        res.ConfigImported++;
    }

    private static int ResolveSource(bool mouseDev, int btn)
    {
        // Mouse: buttons 1..5 -> L..X2. Stick zones (64..67,143,144) and wheel (171,172) are not keys.
        if (mouseDev) return btn is >= 1 and <= 5 ? Src.MouseL + (btn - 1) : Src.None;

        int vk = DikToVk(btn);
        return vk > 0 ? vk : Src.None;
    }

    // ---- button-id tables ----------------------------------------------

    private static Gp? GpFromButtonId(int b) => b switch
    {
        1 => Gp.A, 2 => Gp.B, 3 => Gp.X, 4 => Gp.Y,
        5 => Gp.LB, 6 => Gp.RB, 7 => Gp.Back, 8 => Gp.Start,
        9 => Gp.LS, 10 => Gp.RS, 11 => Gp.Guide,
        33 => Gp.DpadUp, 34 => Gp.DpadDown, 35 => Gp.DpadLeft, 36 => Gp.DpadRight,
        40 => Gp.LUp, 41 => Gp.LDown, 42 => Gp.LLeft, 43 => Gp.LRight,
        47 => Gp.RUp, 48 => Gp.RDown, 49 => Gp.RLeft, 50 => Gp.RRight,
        51 => Gp.LT, 55 => Gp.RT,
        _ => null
    };

    private static Target? TargetFromButtonId(int b) => b switch
    {
        1 => Target.A, 2 => Target.B, 3 => Target.X, 4 => Target.Y,
        5 => Target.LB, 6 => Target.RB, 7 => Target.Back, 8 => Target.Start,
        9 => Target.LS, 10 => Target.RS, 11 => Target.Guide,
        33 => Target.Up, 34 => Target.Down, 35 => Target.Left, 36 => Target.Right,
        51 => Target.LT, 55 => Target.RT,
        _ => null
    };

    private static bool IsRightStick(int b) => b is >= 47 and <= 50;
    private static bool IsLeftStick(int b) => b is >= 40 and <= 43;

    private static int MouseCode(int rewasdBtn) => rewasdBtn switch
    {
        1 => 0, 2 => 1, 3 => 2, 4 => 3, 5 => 4, _ => -1
    };

    // ---- macro helpers --------------------------------------------------

    private static bool IsMouseDir(JsonElement m, out string dir)
    {
        dir = "";
        if (m.TryGetProperty("mouse", out var ms) && ms.TryGetProperty("direction", out var d)
            && d.ValueKind == JsonValueKind.String)
        {
            dir = d.GetString()!.ToLowerInvariant();
            return true;
        }
        return false;
    }

    private static int KeyboardVk(JsonElement keyboard)
    {
        if (keyboard.TryGetProperty("description", out var desc) && desc.ValueKind == JsonValueKind.String)
        {
            string name = desc.GetString()!;
            if (name.StartsWith("DIK_", StringComparison.OrdinalIgnoreCase))
                name = name[4..];
            if (Dik.TryGetValue(name, out int vk)) return vk;
        }
        return keyboard.TryGetProperty("buttonId", out var b) ? DikToVk(Int(keyboard, "buttonId", 0)) : 0;
    }

    // DirectInput scancode -> Windows VK (the 0x80 bit marks an extended key).
    private static int DikToVk(int dik)
    {
        int sc = dik & 0x7F;
        int vk = (int)MapVirtualKey((uint)sc, MAPVK_VSC_TO_VK_EX);
        if (vk == 0) vk = (int)MapVirtualKey((uint)sc, 1);
        return vk;
    }

    // ---- JSON helpers ---------------------------------------------------

    private static int Int(JsonElement e, string name, int def) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : def;

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    // DIK name -> VK. The extended/right-hand variants that MapVirtualKey cannot resolve
    // from a bare scancode are pinned here.
    private static readonly Dictionary<string, int> Dik = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ESCAPE"] = 0x1B, ["MINUS"] = 0xBD, ["EQUALS"] = 0xBB, ["BACK"] = 0x08, ["TAB"] = 0x09,
        ["Q"] = 0x51, ["W"] = 0x57, ["E"] = 0x45, ["R"] = 0x52, ["T"] = 0x54, ["Y"] = 0x59,
        ["U"] = 0x55, ["I"] = 0x49, ["O"] = 0x4F, ["P"] = 0x50,
        ["LBRACKET"] = 0xDB, ["RBRACKET"] = 0xDD, ["RETURN"] = 0x0D, ["LCONTROL"] = 0xA2,
        ["A"] = 0x41, ["S"] = 0x53, ["D"] = 0x44, ["F"] = 0x46, ["G"] = 0x47, ["H"] = 0x48,
        ["J"] = 0x4A, ["K"] = 0x4B, ["L"] = 0x4C,
        ["SEMICOLON"] = 0xBA, ["APOSTROPHE"] = 0xDE, ["GRAVE"] = 0xC0, ["LSHIFT"] = 0xA0,
        ["BACKSLASH"] = 0xDC,
        ["Z"] = 0x5A, ["X"] = 0x58, ["C"] = 0x43, ["V"] = 0x56, ["B"] = 0x42, ["N"] = 0x4E, ["M"] = 0x4D,
        ["COMMA"] = 0xBC, ["PERIOD"] = 0xBE, ["SLASH"] = 0xBF, ["RSHIFT"] = 0xA1, ["MULTIPLY"] = 0x6A,
        ["LMENU"] = 0xA4, ["SPACE"] = 0x20, ["CAPITAL"] = 0x14,
        ["F1"] = 0x70, ["F2"] = 0x71, ["F3"] = 0x72, ["F4"] = 0x73, ["F5"] = 0x74, ["F6"] = 0x75,
        ["F7"] = 0x76, ["F8"] = 0x77, ["F9"] = 0x78, ["F10"] = 0x79, ["F11"] = 0x7A, ["F12"] = 0x7B,
        ["F13"] = 0x7C, ["F14"] = 0x7D, ["F15"] = 0x7E, ["F16"] = 0x7F, ["F17"] = 0x80, ["F18"] = 0x81,
        ["F19"] = 0x82, ["F20"] = 0x83, ["F21"] = 0x84, ["F22"] = 0x85, ["F23"] = 0x86, ["F24"] = 0x87,
        ["NUMLOCK"] = 0x90, ["SCROLL"] = 0x91, ["PAUSE"] = 0x13,
        ["NUMPAD0"] = 0x60, ["NUMPAD1"] = 0x61, ["NUMPAD2"] = 0x62, ["NUMPAD3"] = 0x63, ["NUMPAD4"] = 0x64,
        ["NUMPAD5"] = 0x65, ["NUMPAD6"] = 0x66, ["NUMPAD7"] = 0x67, ["NUMPAD8"] = 0x68, ["NUMPAD9"] = 0x69,
        ["SUBTRACT"] = 0x6D, ["ADD"] = 0x6B, ["DECIMAL"] = 0x6E, ["NUMPADENTER"] = 0x0D,
        ["NUMPADSLASH"] = 0x6F, ["OEM_102"] = 0xE2,
        ["HOME"] = 0x24, ["UP"] = 0x26, ["PRIOR"] = 0x21, ["LEFT"] = 0x25, ["RIGHT"] = 0x27,
        ["END"] = 0x23, ["DOWN"] = 0x28, ["NEXT"] = 0x22, ["INSERT"] = 0x2D, ["DELETE"] = 0x2E,
        ["RCONTROL"] = 0xA3, ["RMENU"] = 0xA5,
        ["LWIN"] = 0x5B, ["RWIN"] = 0x5C, ["APPS"] = 0x5D,
        ["0"] = 0x30, ["1"] = 0x31, ["2"] = 0x32, ["3"] = 0x33, ["4"] = 0x34,
        ["5"] = 0x35, ["6"] = 0x36, ["7"] = 0x37, ["8"] = 0x38, ["9"] = 0x39,
    };
}
