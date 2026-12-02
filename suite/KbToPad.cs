using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using IniSections = System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<(string Key, string Value)>>;

namespace PadSuite;

public enum Target
{
    None, A, B, X, Y, LB, RB, LT, RT, LS, RS, Start, Back, Guide, Up, Down, Left, Right
}

public enum DeadzoneShape { Radial = 0, Axial = 1, Hybrid = 2 }

public readonly record struct KbBind(Target Target, int Source);
public readonly record struct KbStickOffset(int Source, int X, int Y);
public readonly record struct KbLayerJump(int From, int To, int Source, bool OnRelease);

/// <summary>
/// A shift layer. While its activation source is held (or toggled on), its non-null fields and
/// binds replace the base mapping for the controls it mentions; everything else inherits base.
/// Mirrors reWASD shifts (hold / toggle).
/// </summary>
public sealed class KbLayer
{
    public string Name = "Layer";
    public int ImportId;
    public bool Passthrough;
    public bool Toggle;                       // false = hold to activate
    public List<int> Activate = new();        // sources that switch to this layer

    public int? LUp, LDown, LLeft, LRight, RUp, RDown, RLeft, RRight;
    public int? WalkKey, MouseAimKey, ToggleKey;
    public bool? MouseEnabled;
    public float? SensX, SensY, Curve, GameYRatio;
    public int? MaxDeflection;
    public int? TransitionMs;
    public RewasdMouseSettings? ImportedMouse;

    public List<KbBind> Binds = new();
    public List<Target> Cleared = new();   // base targets this layer unbinds
    public List<KbStickOffset> RightStickOffsets = new();

    internal KbLayer Copy()
    {
        var copy = (KbLayer)MemberwiseClone();
        copy.Activate = new(Activate);
        copy.Binds = new(Binds);
        copy.Cleared = new(Cleared);
        copy.RightStickOffsets = new(RightStickOffsets);
        copy.ImportedMouse = ImportedMouse?.Copy();
        return copy;
    }
}

public static class VK
{
    public const int F11 = 0x7A, F12 = 0x7B;
    public const int Space = 0x20, Return = 0x0D, Escape = 0x1B, Tab = 0x09, Back = 0x08;
    public const int Insert = 0x2D, Delete = 0x2E, Home = 0x24, End = 0x23;
    public const int Prior = 0x21, Next = 0x22;
    public const int Up = 0x26, Down = 0x28, Left = 0x25, Right = 0x27;
    public const int LShift = 0xA0, RShift = 0xA1, LControl = 0xA2, RControl = 0xA3;
    public const int LMenu = 0xA4, RMenu = 0xA5, Capital = 0x14;
    public const int OemMinus = 0xBD, OemPlus = 0xBB, OemComma = 0xBC, OemPeriod = 0xBE;
    public const int Oem2 = 0xBF, Oem1 = 0xBA, Oem3 = 0xC0, Oem4 = 0xDB, Oem6 = 0xDD;
}

/// <summary>Keyboard/mouse -> virtual Xbox 360 pad config.</summary>
public sealed class KbConfig
{
    public int TickMs = 4;
    public int ToggleKey = VK.F12;

    public int LUp = 'W', LDown = 'S', LLeft = 'A', LRight = 'D';
    public int RUp = 0, RDown = 0, RLeft = 0, RRight = 0;
    public int LeftDeadzone = 0;   // %
    public int WalkKey = 0;

    public bool MouseEnabled = true;
    public int MouseAimKey = Src.None;     // Src.None = always; else hold that key to aim
    public float SensX = 1.0f, SensY = 1.0f;
    public float Curve = 1.0f;
    public bool CustomMouseCurve;
    public bool SmoothMouseCurve;         // C1 monotone cubic spline through custom curve knots
    public bool RadialMouseCurve;         // shape vector magnitude, preserving mouse direction
    public int? MouseCurve10, MouseCurve40, MouseCurve65, MouseCurve90;
    public int MouseCurve25 = 25, MouseCurve50 = 50, MouseCurve75 = 75;
    public float Smooth = 0.6f;            // velocity response over 16 ms (1 = instant)
    public int MouseFullPps = 1200;        // px/s of mouse motion that saturates the stick
    public int MouseNoisePx = 1;           // per-tick move below this is treated as noise
    public float GameDeadzone = 0f;        // initial mouse deflection, as a fraction of full stick travel
    public float? GameDeadzoneY;           // optional separate Y deadzone compensation (null = same as X)
    public float GameDeadzoneSoft = 0f;    // smoothstep ramp range into anti-deadzone (0 = immediate step)
    public DeadzoneShape GameDeadzoneShape = DeadzoneShape.Radial;
    public float GameYRatio = 1.0f;        // post-curve vertical scale compensating game yaw/pitch ratio
    public int MouseMaxDeflection = 100;   // maximum mouse deflection, as a percent of full stick travel
    public int MouseNeutralMs = 32;        // how long to wait for more motion before centering
    public int MouseVelocityWindowMs = 40; // baseline displacement window before adapting to sparse counts
    public bool OneEuroFilter;             // speed-adaptive position-residual One Euro filter
    public float OneEuroMinCutoff = 10f;   // Hz at low speed (smoother 800 DPI micro-aim)
    public float OneEuroBeta = 0.025f;     // Hz per (px/s) cutoff slope (snappier flicks/stops)
    public int MouseTransitionMs;          // finite interpolation of mouse-only stick transitions (0 = off)
    public int LayerTransitionMs;          // smooth interpolation duration for layer sens/curve/limit transitions (0 = instant)
    public int MouseFlickCarryMs;          // bounded overflow carry for short saturated flicks (0 = off)
    public bool SmartRecoilBlend;          // max-blend same-direction manual aim with held rstick_offset
    public bool LockCursor = true;         // hide + clip the cursor while mouse→stick is emulating
    public bool UseImportedMouse = true;
    public RewasdMouseSettings? ImportedMouse;

    public List<KbBind> Binds = new();
    public List<KbLayer> Layers = new();
    public List<KbLayerJump> LayerJumps = new();

    // Accept synthetic (SendInput) keystrokes too (tests, macro keyboards).
    public bool AllowInjected = false;

    public bool[] Consumed = new bool[256];
    public bool[] MouseConsumed = new bool[5];

    internal KbConfig Snapshot()
    {
        var copy = (KbConfig)MemberwiseClone();
        copy.Binds = new(Binds);
        copy.Layers = Layers.ConvertAll(layer => layer.Copy());
        copy.LayerJumps = new(LayerJumps);
        copy.ImportedMouse = ImportedMouse?.Copy();
        copy.Consumed = new bool[256];
        copy.MouseConsumed = new bool[5];
        KbConfigLoader.MarkConsumed(copy);
        return copy;
    }
}

internal struct LayerBlendState
{
    private bool _init;
    private int _lastLayer;
    private int _lastDurationMs;
    private float _fromSensX, _fromSensY, _fromCurve, _fromMax, _fromYRatio;
    private float _curSensX, _curSensY, _curCurve, _curMax, _curYRatio;
    private float _elapsedMs, _durationMs;

    public readonly float SensX => _curSensX;
    public readonly float SensY => _curSensY;
    public readonly float Curve => _curCurve;
    public readonly float MaxDeflection => _curMax;
    public readonly float GameYRatio => _curYRatio;

    public void Reset() => _init = false;

    public void Update(int activeLayer, KbConfig c, KbLayer? layer, float dtMs)
    {
        float tgtSX = layer?.SensX ?? c.SensX;
        float tgtSY = layer?.SensY ?? c.SensY;
        float tgtCurve = layer?.Curve ?? c.Curve;
        float tgtMax = layer?.MaxDeflection ?? c.MouseMaxDeflection;
        float tgtYRatio = layer?.GameYRatio ?? c.GameYRatio;
        int layerDur = Math.Clamp(layer?.TransitionMs ?? c.LayerTransitionMs, 0, 400);

        if (!_init)
        {
            _init = true;
            _fromSensX = _curSensX = tgtSX;
            _fromSensY = _curSensY = tgtSY;
            _fromCurve = _curCurve = tgtCurve;
            _fromMax = _curMax = tgtMax;
            _fromYRatio = _curYRatio = tgtYRatio;
            _lastLayer = activeLayer;
            _lastDurationMs = layerDur;
            _elapsedMs = _durationMs = 0f;
            return;
        }

        if (activeLayer != _lastLayer)
        {
            int dur = Math.Clamp(activeLayer >= 0 ? layerDur : _lastDurationMs, 0, 400);
            _lastLayer = activeLayer;
            _lastDurationMs = layerDur;
            if (dur == 0)
            {
                _fromSensX = _curSensX = tgtSX;
                _fromSensY = _curSensY = tgtSY;
                _fromCurve = _curCurve = tgtCurve;
                _fromMax = _curMax = tgtMax;
                _fromYRatio = _curYRatio = tgtYRatio;
                _elapsedMs = _durationMs = 0f;
                return;
            }
            _fromSensX = _curSensX;
            _fromSensY = _curSensY;
            _fromCurve = _curCurve;
            _fromMax = _curMax;
            _fromYRatio = _curYRatio;
            _elapsedMs = 0f;
            _durationMs = dur;
        }
        else
        {
            _lastDurationMs = layerDur;
        }

        if (_durationMs > 0f && _elapsedMs < _durationMs)
        {
            float step = float.IsFinite(dtMs) && dtMs > 0f ? dtMs : 4f;
            _elapsedMs = Math.Min(_durationMs, _elapsedMs + step);
            float t = _elapsedMs / _durationMs;
            float s = t * t * (3f - 2f * t);
            _curSensX = _fromSensX + (tgtSX - _fromSensX) * s;
            _curSensY = _fromSensY + (tgtSY - _fromSensY) * s;
            _curCurve = _fromCurve + (tgtCurve - _fromCurve) * s;
            _curMax = _fromMax + (tgtMax - _fromMax) * s;
            _curYRatio = _fromYRatio + (tgtYRatio - _fromYRatio) * s;
            if (_elapsedMs >= _durationMs) _durationMs = 0f;
        }
        else
        {
            _curSensX = tgtSX;
            _curSensY = tgtSY;
            _curCurve = tgtCurve;
            _curMax = tgtMax;
            _curYRatio = tgtYRatio;
        }
    }
}

/// <summary>Shared input snapshot, written by the hooks, read by the feeder.</summary>
public sealed class InputState
{
    public readonly object Lock = new();
    public bool Emulating;
    public readonly bool[] Key = new bool[256];
    public readonly bool[] Mouse = new bool[5];
    internal readonly bool[] FeedKeys = new bool[256], FeedMouse = new bool[5];
    public long Dx, Dy;
    public bool HadMouseMotion;
    internal long NoiseAccX, NoiseAccY;
    internal float NoiseAgeMs;
    internal readonly MouseVelocity Motion = new();
    internal readonly FlickCarryFilter Carry = new();
    internal readonly StickTransitionFilter Transition = new();
    internal LayerBlendState LayerBlend;
    public float VelX, VelY;         // low-passed mouse velocity (px/s), feeder thread only
    public float MouseIdleMs;        // elapsed time with no mouse motion, feeder thread only
    public float StickRX, StickRY;   // feeder thread only
    public float MouseClipRatio;     // recent pre-curve input above saturation, for the UI
    public float MouseCurrentInputRatio; // instantaneous input ratio, without the UI hold timer
    internal float MouseClipHoldMs;
    internal KbConfig? LayerStateConfig;
    public bool[] LayerToggle = Array.Empty<bool>();   // toggle-layer on/off state
    public bool[] LayerPrev = Array.Empty<bool>();      // previous activation state (edge detect)
    internal KbConfig? JumpConfig;
    internal volatile int ShiftId;
    internal volatile int ActiveLayerIndex = -1;
    internal bool[] JumpPrev = Array.Empty<bool>();
    internal volatile bool Passthrough;
    internal bool MouseDrivingStick;
}

public static class KbConfigLoader
{
    private static readonly Dictionary<string, int> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SPACE"] = VK.Space, ["ESC"] = VK.Escape, ["ESCAPE"] = VK.Escape,
        ["ENTER"] = VK.Return, ["RETURN"] = VK.Return, ["TAB"] = VK.Tab,
        ["BACKSPACE"] = VK.Back, ["BACK"] = VK.Back, ["INSERT"] = VK.Insert, ["INS"] = VK.Insert,
        ["DELETE"] = VK.Delete, ["DEL"] = VK.Delete, ["HOME"] = VK.Home, ["END"] = VK.End,
        ["PAGEUP"] = VK.Prior, ["PGUP"] = VK.Prior, ["PAGEDOWN"] = VK.Next, ["PGDN"] = VK.Next,
        ["UP"] = VK.Up, ["DOWN"] = VK.Down, ["LEFT"] = VK.Left, ["RIGHT"] = VK.Right,
        ["SHIFT"] = VK.LShift, ["LSHIFT"] = VK.LShift, ["RSHIFT"] = VK.RShift,
        ["CTRL"] = VK.LControl, ["LCTRL"] = VK.LControl, ["LCONTROL"] = VK.LControl,
        ["RCTRL"] = VK.RControl, ["RCONTROL"] = VK.RControl,
        ["ALT"] = VK.LMenu, ["LALT"] = VK.LMenu, ["RALT"] = VK.RMenu,
        ["CAPSLOCK"] = VK.Capital, ["CAPS"] = VK.Capital,
        ["MINUS"] = VK.OemMinus, ["EQUAL"] = VK.OemPlus, ["COMMA"] = VK.OemComma,
        ["PERIOD"] = VK.OemPeriod, ["SLASH"] = VK.Oem2, ["SEMICOLON"] = VK.Oem1,
        ["TILDE"] = VK.Oem3, ["LBRACKET"] = VK.Oem4, ["RBRACKET"] = VK.Oem6,
    };

    private static readonly Dictionary<string, Target> Targets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = Target.A, ["B"] = Target.B, ["X"] = Target.X, ["Y"] = Target.Y,
        ["LB"] = Target.LB, ["RB"] = Target.RB, ["LT"] = Target.LT, ["RT"] = Target.RT,
        ["LS"] = Target.LS, ["L3"] = Target.LS, ["RS"] = Target.RS, ["R3"] = Target.RS,
        ["START"] = Target.Start, ["BACK"] = Target.Back, ["GUIDE"] = Target.Guide, ["HOME"] = Target.Guide,
        ["UP"] = Target.Up, ["DOWN"] = Target.Down, ["LEFT"] = Target.Left, ["RIGHT"] = Target.Right,
        ["DPAD_UP"] = Target.Up, ["DPAD_DOWN"] = Target.Down,
        ["DPAD_LEFT"] = Target.Left, ["DPAD_RIGHT"] = Target.Right,
    };

    public static int ParseKey(string raw)
    {
        string s = (raw ?? "").Trim().ToUpperInvariant();
        if (s.Length == 0 || s == "NONE") return Src.None;

        switch (s)
        {
            case "LMB": case "MOUSE1": return Src.MouseL;
            case "RMB": case "MOUSE2": return Src.MouseR;
            case "MMB": case "MOUSE3": return Src.MouseM;
            case "X1": case "MOUSE4": case "MB4": return Src.MouseX1;
            case "X2": case "MOUSE5": case "MB5": return Src.MouseX2;
        }

        if (s.Length >= 2 && s[0] == 'F' && char.IsDigit(s[1]) &&
            int.TryParse(s[1..], out int fn) && fn >= 1 && fn <= 24)
            return 0x70 + (fn - 1);

        if (s.Length == 1)
        {
            char c = s[0];
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return c;
        }

        if (Named.TryGetValue(s, out int vk)) return vk;
        if (int.TryParse(s, out int rawvk) && rawvk >= 0 && rawvk < 256) return rawvk;   // decimal VK
        throw new Exception("unknown key name: " + raw);
    }

    public static Target ParseTarget(string raw)
    {
        string s = (raw ?? "").Trim();
        if (Targets.TryGetValue(s, out Target t)) return t;
        throw new Exception("unknown target: " + raw);
    }

    private static string StripComment(string v)
    {
        bool inSingle = false, inDouble = false;
        for (int i = 0; i < v.Length; i++)
        {
            char ch = v[i];
            if (ch == '\\' && (inSingle || inDouble) && i + 1 < v.Length) { i++; continue; }
            if (ch == '\'' && !inDouble) inSingle = !inSingle;
            else if (ch == '"' && !inSingle) inDouble = !inDouble;
            else if (ch == ';' && !inSingle && !inDouble) return v[..i].Trim();
        }
        return v.Trim();
    }

    private static IniSections ReadSections(string path)
    {
        var sections = new IniSections(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return sections;
        List<(string Key, string Value)>? current = null;
        // StreamReader detects UTF-8/UTF-16 BOMs; preserve repeated keys and explicitly empty sections.
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line.IndexOf(']') is int end && end > 1)
            {
                string name = line[1..end].Trim();
                if (!sections.TryGetValue(name, out current)) sections[name] = current = new();
                continue;
            }
            int eq = line.IndexOf('=');
            if (current is null || eq <= 0) continue;
            string value = StripComment(line[(eq + 1)..]);
            if (value.Length >= 2 && value[0] is '\'' or '"' && value[^1] == value[0]) value = value[1..^1];
            current.Add((line[..eq].Trim(), value));
        }
        return sections;
    }

    private static string? StrOrNull(string section, string key, IniSections sections)
    {
        if (sections.TryGetValue(section, out var values))
            foreach (var entry in values)
                if (entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) return entry.Value;
        return null;
    }

    private static string Str(string section, string key, string def, IniSections sections)
        => StrOrNull(section, key, sections) ?? def;

    private static int ReadKey(string section, string key, string def, IniSections sections) => ParseKey(Str(section, key, def, sections));

    private static float ReadFloat(string section, string key, float def, IniSections sections)
        => float.TryParse(Str(section, key, def.ToString(System.Globalization.CultureInfo.InvariantCulture), sections),
                          System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
                          && float.IsFinite(v) ? v : def;

    private static int ReadInt(string section, string key, int def, IniSections sections)
        => int.TryParse(Str(section, key, def.ToString(), sections), out var v) ? v : def;

    public static KbConfig Load(string path)
    {
        var c = new KbConfig();
        var sections = ReadSections(path);

        c.TickMs = Math.Clamp(ReadInt("general", "tick_ms", c.TickMs, sections), 1, 100);
        c.ToggleKey = ReadKey("general", "toggle_key", "F12", sections);

        c.LUp = ReadKey("stick_left", "up", "W", sections);
        c.LDown = ReadKey("stick_left", "down", "S", sections);
        c.LLeft = ReadKey("stick_left", "left", "A", sections);
        c.LRight = ReadKey("stick_left", "right", "D", sections);
        c.LeftDeadzone = Math.Clamp(ReadInt("stick_left", "deadzone", 0, sections), 0, 90);
        c.WalkKey = ReadKey("stick_left", "walk_key", "", sections);

        c.RUp = ReadKey("stick_right", "up", "", sections);
        c.RDown = ReadKey("stick_right", "down", "", sections);
        c.RLeft = ReadKey("stick_right", "left", "", sections);
        c.RRight = ReadKey("stick_right", "right", "", sections);

        c.MouseEnabled = ReadInt("stick_right", "mouse", 1, sections) != 0;
        c.MouseAimKey = ReadKey("stick_right", "aim_key", "", sections);
        c.SensX = Math.Clamp(ReadFloat("stick_right", "sens_x", 1.0f, sections), .1f, 20f);
        c.SensY = Math.Clamp(ReadFloat("stick_right", "sens_y", 1.0f, sections), .1f, 20f);
        c.Curve = Math.Clamp(ReadFloat("stick_right", "curve", 1.0f, sections), .1f, 4f);
        c.CustomMouseCurve = ReadInt("stick_right", "custom_curve", 0, sections) != 0;
        c.SmoothMouseCurve = ReadInt("stick_right", "smooth_curve", 0, sections) != 0;
        c.RadialMouseCurve = ReadInt("stick_right", "radial_curve", 0, sections) != 0;
        if (StrOrNull("stick_right", "curve_at_10", sections) is not null)
            c.MouseCurve10 = Math.Clamp(ReadInt("stick_right", "curve_at_10", 10, sections), 0, 100);
        c.MouseCurve25 = Math.Clamp(ReadInt("stick_right", "curve_at_25", 25, sections), 0, 100);
        if (StrOrNull("stick_right", "curve_at_40", sections) is not null)
            c.MouseCurve40 = Math.Clamp(ReadInt("stick_right", "curve_at_40", 40, sections), 0, 100);
        c.MouseCurve50 = Math.Clamp(ReadInt("stick_right", "curve_at_50", 50, sections), 0, 100);
        if (StrOrNull("stick_right", "curve_at_65", sections) is not null)
            c.MouseCurve65 = Math.Clamp(ReadInt("stick_right", "curve_at_65", 65, sections), 0, 100);
        c.MouseCurve75 = Math.Clamp(ReadInt("stick_right", "curve_at_75", 75, sections), 0, 100);
        if (StrOrNull("stick_right", "curve_at_90", sections) is not null)
            c.MouseCurve90 = Math.Clamp(ReadInt("stick_right", "curve_at_90", 90, sections), 0, 100);
        c.Smooth = Math.Clamp(ReadFloat("stick_right", "smooth", 0.6f, sections), .05f, 1f);
        c.MouseFullPps = Math.Clamp(ReadInt("stick_right", "full_pps", 1200, sections), 100, 32000);
        c.MouseNoisePx = Math.Clamp(ReadInt("stick_right", "noise_px", 1, sections), 0, 20);
        c.GameDeadzone = Math.Clamp(ReadFloat("stick_right", "game_deadzone", 0f, sections), 0f, .9f);
        if (StrOrNull("stick_right", "game_deadzone_y", sections) is not null)
            c.GameDeadzoneY = Math.Clamp(ReadFloat("stick_right", "game_deadzone_y", c.GameDeadzone, sections), 0f, .9f);
        c.GameDeadzoneSoft = Math.Clamp(ReadFloat("stick_right", "game_deadzone_soft", 0f, sections), 0f, .25f);
        c.GameDeadzoneShape = Str("stick_right", "deadzone_shape", "radial", sections).Trim().ToLowerInvariant() switch
        {
            "axial" => DeadzoneShape.Axial,
            "hybrid" => DeadzoneShape.Hybrid,
            _ => DeadzoneShape.Radial,
        };
        c.GameYRatio = Math.Clamp(ReadFloat("stick_right", "game_y_ratio", 1f, sections), .25f, 4f);
        c.MouseMaxDeflection = Math.Clamp(ReadInt("stick_right", "max_deflection", 100, sections), 0, 100);
        c.MouseNeutralMs = Math.Clamp(ReadInt("stick_right", "neutral_ms", 32, sections), 0, 250);
        c.MouseVelocityWindowMs = Math.Clamp(ReadInt("stick_right", "velocity_window_ms", 40, sections), 8, 250);
        c.OneEuroFilter = ReadInt("stick_right", "one_euro", 0, sections) != 0;
        c.OneEuroMinCutoff = Math.Clamp(ReadFloat("stick_right", "one_euro_min_cutoff", 10f, sections), 2f, 60f);
        c.OneEuroBeta = Math.Clamp(ReadFloat("stick_right", "one_euro_beta", 0.025f, sections), 0f, 0.5f);
        c.MouseTransitionMs = Math.Clamp(ReadInt("stick_right", "transition_ms", 0, sections), 0, 16);
        c.MouseFlickCarryMs = Math.Clamp(ReadInt("stick_right", "flick_carry_ms", 0, sections), 0, 60);
        c.LayerTransitionMs = Math.Clamp(ReadInt("stick_right", "layer_transition_ms", 0, sections), 0, 400);
        c.SmartRecoilBlend = ReadInt("stick_right", "smart_recoil", 0, sections) != 0;
        c.LockCursor = ReadInt("stick_right", "lock_cursor", 1, sections) != 0;
        c.UseImportedMouse = ReadInt("stick_right", "use_imported_mouse", 1, sections) != 0;
        if (StrOrNull("stick_right", "imported_mouse", sections) is string mouse)
            c.ImportedMouse = RewasdMouseSettings.ReadIni(mouse);

        if (sections.TryGetValue("buttons", out var buttons))
        {
            foreach (var (target, source) in buttons)
            {
                if (source.Length == 0) continue;
                var b = new KbBind(ParseTarget(target), ParseKey(source));
                if (b.Source != Src.None) c.Binds.Add(b);
            }
        }
        else DefaultBinds(c);
        LoadLayers(c, sections);
        if (sections.TryGetValue("layer_jumps", out var jumps))
            foreach (var (key, value) in jumps)
            {
                if (!key.Equals("jump", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = value.Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length != 4 || !int.TryParse(parts[0], out int from)
                    || !int.TryParse(parts[1], out int to) || parts[3] is not ("press" or "release")
                    || (from != 0 && !c.Layers.Any(l => l.ImportId == from))
                    || (to != 0 && !c.Layers.Any(l => l.ImportId == to)))
                    throw new FormatException($"Invalid layer jump: {value}");
                int source = ParseKey(parts[2]);
                if (source == Src.None) throw new FormatException($"Missing layer jump source: {value}");
                c.LayerJumps.Add(new KbLayerJump(from, to, source, parts[3] == "release"));
            }

        MarkConsumed(c);
        return c;
    }

    // ---- shift layers ----------------------------------------------------

    private static readonly Dictionary<string, Target> TargetByKey = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = Target.A, ["B"] = Target.B, ["X"] = Target.X, ["Y"] = Target.Y,
        ["LB"] = Target.LB, ["RB"] = Target.RB, ["LT"] = Target.LT, ["RT"] = Target.RT,
        ["LS"] = Target.LS, ["RS"] = Target.RS, ["START"] = Target.Start, ["BACK"] = Target.Back,
        ["GUIDE"] = Target.Guide,
        ["UP"] = Target.Up, ["DOWN"] = Target.Down, ["LEFT"] = Target.Left, ["RIGHT"] = Target.Right,
    };

    private static readonly (string key, Action<KbLayer, int> set)[] LayerVars =
    {
        ("lstick_up", (l, v) => l.LUp = v), ("lstick_down", (l, v) => l.LDown = v),
        ("lstick_left", (l, v) => l.LLeft = v), ("lstick_right", (l, v) => l.LRight = v),
        ("rstick_up", (l, v) => l.RUp = v), ("rstick_down", (l, v) => l.RDown = v),
        ("rstick_left", (l, v) => l.RLeft = v), ("rstick_right", (l, v) => l.RRight = v),
        ("walk_key", (l, v) => l.WalkKey = v), ("aim_key", (l, v) => l.MouseAimKey = v),
        ("toggle_key", (l, v) => l.ToggleKey = v),
    };

    internal static void SyncLayerJumpsForLayer(KbConfig c, KbLayer layer)
    {
        int id = layer.ImportId;
        if (id == 0 || c.LayerJumps.Count == 0) return;
        var otherFroms = new List<int>();
        foreach (var j in c.LayerJumps)
            if (j.To == id && j.From != 0 && j.From != id && !otherFroms.Contains(j.From))
                otherFroms.Add(j.From);
        c.LayerJumps.RemoveAll(j => j.To == id || (j.From == id && (j.To == 0 || layer.Passthrough)));
        if (layer.Toggle || layer.Passthrough)
        {
            foreach (int src in layer.Activate)
            {
                c.LayerJumps.Add(new KbLayerJump(0, id, src, false));
                c.LayerJumps.Add(new KbLayerJump(id, 0, src, false));
                if (layer.Passthrough)
                {
                    foreach (var other in c.Layers)
                        if (other.ImportId != 0 && other.ImportId != id)
                            c.LayerJumps.Add(new KbLayerJump(other.ImportId, id, src, false));
                }
                else
                {
                    foreach (int fromId in otherFroms)
                        c.LayerJumps.Add(new KbLayerJump(fromId, id, src, false));
                }
            }
        }
        else
        {
            foreach (int src in layer.Activate)
            {
                c.LayerJumps.Add(new KbLayerJump(0, id, src, false));
                c.LayerJumps.Add(new KbLayerJump(id, 0, src, true));
                foreach (int fromId in otherFroms)
                    c.LayerJumps.Add(new KbLayerJump(fromId, id, src, false));
            }
        }
    }

    private static void LoadLayers(KbConfig c, IniSections sections)
    {
        foreach (var (section, entries) in sections)
        {
            if (!section.StartsWith("layer.", StringComparison.OrdinalIgnoreCase)) continue;
            var L = new KbLayer { Name = section[6..], ImportId = ReadInt(section, "import_id", 0, sections) };
            L.Passthrough = ReadInt(section, "passthrough", 0, sections) == 1;
            if (StrOrNull(section, "imported_mouse", sections) is string mouse)
                L.ImportedMouse = RewasdMouseSettings.ReadIni(mouse);
            if (StrOrNull(section, "sens_x", sections) is not null)
                L.SensX = Math.Clamp(ReadFloat(section, "sens_x", 1f, sections), .1f, 20f);
            if (StrOrNull(section, "sens_y", sections) is not null)
                L.SensY = Math.Clamp(ReadFloat(section, "sens_y", 1f, sections), .1f, 20f);
            if (StrOrNull(section, "curve", sections) is not null)
                L.Curve = Math.Clamp(ReadFloat(section, "curve", 1f, sections), .1f, 4f);
            if (StrOrNull(section, "game_y_ratio", sections) is not null)
                L.GameYRatio = Math.Clamp(ReadFloat(section, "game_y_ratio", 1f, sections), .25f, 4f);
            if (StrOrNull(section, "max_deflection", sections) is not null)
                L.MaxDeflection = Math.Clamp(ReadInt(section, "max_deflection", 100, sections), 0, 100);
            if (StrOrNull(section, "transition_ms", sections) is not null)
                L.TransitionMs = Math.Clamp(ReadInt(section, "transition_ms", 0, sections), 0, 400);

            string acts = StrOrNull(section, "activate", sections) ?? "";
            foreach (string a in acts.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                try { int s = ParseKey(a); if (s != Src.None) L.Activate.Add(s); } catch { }
            }
            L.Toggle = StrOrNull(section, "toggle", sections) == "1";
            if (StrOrNull(section, "mouse", sections) is string ms) L.MouseEnabled = ms == "1";

            {
                foreach (var (k, val) in entries)
                {
                    if (k.Equals("activate", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("toggle", StringComparison.OrdinalIgnoreCase) || k.Equals("mouse", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("import_id", StringComparison.OrdinalIgnoreCase) || k.Equals("passthrough", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("imported_mouse", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("sens_x", StringComparison.OrdinalIgnoreCase) || k.Equals("sens_y", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("curve", StringComparison.OrdinalIgnoreCase) || k.Equals("game_y_ratio", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("max_deflection", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("transition_ms", StringComparison.OrdinalIgnoreCase)) continue;

                    if (k.Equals("rstick_offset", StringComparison.OrdinalIgnoreCase))
                    {
                        string[] parts = val.Split(',');
                        if (parts.Length != 3 || !int.TryParse(parts[1], out int x) || !int.TryParse(parts[2], out int y)
                            || x is < -32767 or > 32767 || y is < -32767 or > 32767)
                            throw new FormatException($"Invalid right-stick offset in [{section}]: {val}");
                        int source;
                        try { source = ParseKey(parts[0]); }
                        catch (Exception e) { throw new FormatException($"Invalid offset source in [{section}]: {parts[0]}", e); }
                        if (source == Src.None) throw new FormatException($"Offset source is empty in [{section}]");
                        L.RightStickOffsets.Add(new KbStickOffset(source, x, y));
                        continue;
                    }

                    if (k.Equals("clear", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (string ct in val.Split(',', StringSplitOptions.RemoveEmptyEntries))
                            try { L.Cleared.Add(ParseTarget(ct)); } catch { }
                        continue;
                    }

                    var vf = Array.Find(LayerVars, x => x.key.Equals(k, StringComparison.OrdinalIgnoreCase));
                    if (vf.key is not null) { vf.set(L, ParseKey(val)); continue; }

                    if (TargetByKey.TryGetValue(k, out Target t) && val.Length > 0)
                    {
                        int s = ParseKey(val);
                        if (s != Src.None) L.Binds.Add(new KbBind(t, s));
                    }
                }
            }

            c.Layers.Add(L);
        }
    }

    private static void DefaultBinds(KbConfig c)
    {
        void Add(string t, string s) => c.Binds.Add(new KbBind(ParseTarget(t), ParseKey(s)));
        Add("A", "SPACE"); Add("B", "LSHIFT"); Add("X", "R"); Add("Y", "F");
        Add("LB", "Q"); Add("RB", "E"); Add("LT", "MMB"); Add("RT", "LMB");
        Add("LS", "V");
        Add("START", "ENTER"); Add("BACK", "BACKSPACE");
        Add("UP", "UP"); Add("DOWN", "DOWN"); Add("LEFT", "LEFT"); Add("RIGHT", "RIGHT");
    }

    public static void MarkConsumed(KbConfig c)
    {
        Array.Clear(c.Consumed);
        Array.Clear(c.MouseConsumed);
        void Mark(int s)
        {
            if (Src.IsMouse(s)) c.MouseConsumed[Src.MouseIndex(s)] = true;
            else if (s > 0 && s < 256)
            {
                c.Consumed[s] = true;
                if (s is 0x10 or 0x11 or 0x12)
                {
                    int left = 0xA0 + (s - 0x10) * 2;
                    c.Consumed[left] = c.Consumed[left + 1] = true;
                }
            }
        }
        foreach (int s in new[] { c.ToggleKey, c.LUp, c.LDown, c.LLeft, c.LRight,
            c.RUp, c.RDown, c.RLeft, c.RRight, c.WalkKey, c.MouseAimKey }) Mark(s);
        foreach (var b in c.Binds) Mark(b.Source);
        foreach (var jump in c.LayerJumps) Mark(jump.Source);

        foreach (var L in c.Layers)
        {
            foreach (var a in L.Activate) Mark(a);
            foreach (var b in L.Binds) Mark(b.Source);
            foreach (var offset in L.RightStickOffsets) Mark(offset.Source);
            foreach (int s in new[] { L.LUp ?? 0, L.LDown ?? 0, L.LLeft ?? 0, L.LRight ?? 0,
                L.RUp ?? 0, L.RDown ?? 0, L.RLeft ?? 0, L.RRight ?? 0,
                L.WalkKey ?? 0, L.MouseAimKey ?? 0, L.ToggleKey ?? 0 }) Mark(s);
        }
    }

    private static readonly Dictionary<int, string> ReverseNames = new()
    {
        [VK.Space] = "SPACE", [VK.Escape] = "ESC", [VK.Return] = "ENTER", [VK.Tab] = "TAB",
        [VK.Back] = "BACKSPACE", [VK.Insert] = "INSERT", [VK.Delete] = "DELETE",
        [VK.Home] = "HOME", [VK.End] = "END", [VK.Prior] = "PAGEUP", [VK.Next] = "PAGEDOWN",
        [VK.Up] = "UP", [VK.Down] = "DOWN", [VK.Left] = "LEFT", [VK.Right] = "RIGHT",
        [VK.LShift] = "LSHIFT", [VK.RShift] = "RSHIFT", [VK.LControl] = "LCTRL", [VK.RControl] = "RCTRL",
        [VK.LMenu] = "LALT", [VK.RMenu] = "RALT", [VK.Capital] = "CAPSLOCK",
        [VK.OemMinus] = "MINUS", [VK.OemPlus] = "EQUAL", [VK.OemComma] = "COMMA",
        [VK.OemPeriod] = "PERIOD", [VK.Oem2] = "SLASH", [VK.Oem1] = "SEMICOLON",
        [VK.Oem3] = "TILDE", [VK.Oem4] = "LBRACKET", [VK.Oem6] = "RBRACKET",
    };

    public static string KeyToName(int src)
    {
        if (src == Src.None) return "";
        if (Src.IsMouse(src))
            return Src.MouseIndex(src) switch { 0 => "LMB", 1 => "RMB", 2 => "MMB", 3 => "X1", _ => "X2" };
        if ((src >= 'A' && src <= 'Z') || (src >= '0' && src <= '9')) return ((char)src).ToString();
        if (src >= 0x70 && src <= 0x87) return "F" + (src - 0x70 + 1);
        if (ReverseNames.TryGetValue(src, out string? n)) return n;
        return src.ToString();
    }

    private static string TargetToName(Target t) => t switch
    {
        Target.Up => "UP", Target.Down => "DOWN", Target.Left => "LEFT", Target.Right => "RIGHT",
        _ => t.ToString().ToUpperInvariant()
    };

    public static void Save(KbConfig c, string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine("; PadSuite keyboard/mouse -> gamepad config");
        sb.AppendLine("[general]");
        sb.AppendLine("tick_ms    = " + c.TickMs);
        sb.AppendLine("toggle_key = " + KeyToName(c.ToggleKey));
        sb.AppendLine();
        sb.AppendLine("[stick_left]");
        sb.AppendLine("up       = " + KeyToName(c.LUp));
        sb.AppendLine("down     = " + KeyToName(c.LDown));
        sb.AppendLine("left     = " + KeyToName(c.LLeft));
        sb.AppendLine("right    = " + KeyToName(c.LRight));
        sb.AppendLine("deadzone = " + c.LeftDeadzone);
        sb.AppendLine("walk_key = " + KeyToName(c.WalkKey));
        sb.AppendLine();
        sb.AppendLine("[stick_right]");
        if (!c.UseImportedMouse) sb.AppendLine("use_imported_mouse = 0");
        if (c.ImportedMouse is not null)
            sb.AppendLine("imported_mouse = " + System.Text.Json.JsonSerializer.Serialize(c.ImportedMouse));
        sb.AppendLine("mouse    = " + (c.MouseEnabled ? 1 : 0));
        sb.AppendLine("aim_key  = " + KeyToName(c.MouseAimKey));
        sb.AppendLine("sens_x   = " + c.SensX.ToString(System.Globalization.CultureInfo.InvariantCulture));
        sb.AppendLine("sens_y   = " + c.SensY.ToString(System.Globalization.CultureInfo.InvariantCulture));
        sb.AppendLine("curve    = " + c.Curve.ToString(System.Globalization.CultureInfo.InvariantCulture));
        sb.AppendLine("custom_curve = " + (c.CustomMouseCurve ? 1 : 0));
        if (c.SmoothMouseCurve) sb.AppendLine("smooth_curve = 1");
        sb.AppendLine("radial_curve = " + (c.RadialMouseCurve ? 1 : 0));
        if (c.MouseCurve10 is int c10) sb.AppendLine("curve_at_10 = " + c10);
        sb.AppendLine("curve_at_25 = " + c.MouseCurve25);
        if (c.MouseCurve40 is int c40) sb.AppendLine("curve_at_40 = " + c40);
        sb.AppendLine("curve_at_50 = " + c.MouseCurve50);
        if (c.MouseCurve65 is int c65) sb.AppendLine("curve_at_65 = " + c65);
        sb.AppendLine("curve_at_75 = " + c.MouseCurve75);
        if (c.MouseCurve90 is int c90) sb.AppendLine("curve_at_90 = " + c90);
        sb.AppendLine("smooth   = " + c.Smooth.ToString(System.Globalization.CultureInfo.InvariantCulture));
        sb.AppendLine("full_pps = " + c.MouseFullPps);
        sb.AppendLine("noise_px = " + c.MouseNoisePx);
        sb.AppendLine("game_deadzone = " + c.GameDeadzone.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (c.GameDeadzoneY is float dzy)
            sb.AppendLine("game_deadzone_y = " + dzy.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (c.GameDeadzoneSoft > 0f)
            sb.AppendLine("game_deadzone_soft = " + c.GameDeadzoneSoft.ToString(System.Globalization.CultureInfo.InvariantCulture));
        sb.AppendLine("deadzone_shape = " + (c.GameDeadzoneShape switch
        {
            DeadzoneShape.Axial => "axial",
            DeadzoneShape.Hybrid => "hybrid",
            _ => "radial",
        }));
        if (MathF.Abs(c.GameYRatio - 1f) > 1e-4f)
            sb.AppendLine("game_y_ratio = " + c.GameYRatio.ToString(System.Globalization.CultureInfo.InvariantCulture));
        sb.AppendLine("max_deflection = " + c.MouseMaxDeflection);
        sb.AppendLine("neutral_ms = " + c.MouseNeutralMs);
        sb.AppendLine("velocity_window_ms = " + c.MouseVelocityWindowMs);
        sb.AppendLine("one_euro = " + (c.OneEuroFilter ? 1 : 0));
        sb.AppendLine("one_euro_min_cutoff = " + c.OneEuroMinCutoff.ToString(System.Globalization.CultureInfo.InvariantCulture));
        sb.AppendLine("one_euro_beta = " + c.OneEuroBeta.ToString(System.Globalization.CultureInfo.InvariantCulture));
        sb.AppendLine("transition_ms = " + c.MouseTransitionMs);
        sb.AppendLine("flick_carry_ms = " + c.MouseFlickCarryMs);
        sb.AppendLine("layer_transition_ms = " + c.LayerTransitionMs);
        if (c.SmartRecoilBlend) sb.AppendLine("smart_recoil = 1");
        sb.AppendLine("lock_cursor = " + (c.LockCursor ? 1 : 0));
        sb.AppendLine("up    = " + KeyToName(c.RUp));
        sb.AppendLine("down  = " + KeyToName(c.RDown));
        sb.AppendLine("left  = " + KeyToName(c.RLeft));
        sb.AppendLine("right = " + KeyToName(c.RRight));
        sb.AppendLine();
        sb.AppendLine("[buttons]");
        foreach (var b in c.Binds)
            sb.AppendLine($"{TargetToName(b.Target),-5} = {KeyToName(b.Source)}");

        foreach (var L in c.Layers)
        {
            sb.AppendLine();
            sb.AppendLine($"[layer.{L.Name}]");
            if (L.ImportId != 0) sb.AppendLine($"import_id = {L.ImportId}");
            if (L.Passthrough) sb.AppendLine("passthrough = 1");
            if (L.ImportedMouse is not null)
                sb.AppendLine("imported_mouse = " + System.Text.Json.JsonSerializer.Serialize(L.ImportedMouse));
            sb.AppendLine("activate = " + string.Join(", ", L.Activate.Select(KeyToName)));
            sb.AppendLine("toggle   = " + (L.Toggle ? 1 : 0));
            if (L.MouseEnabled is bool me) sb.AppendLine("mouse = " + (me ? 1 : 0));
            if (L.SensX is float lsx) sb.AppendLine("sens_x   = " + lsx.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (L.SensY is float lsy) sb.AppendLine("sens_y   = " + lsy.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (L.Curve is float lcv) sb.AppendLine("curve    = " + lcv.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (L.GameYRatio is float lyr) sb.AppendLine("game_y_ratio = " + lyr.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (L.MaxDeflection is int lmd) sb.AppendLine("max_deflection = " + lmd);
            if (L.TransitionMs is int ltm) sb.AppendLine("transition_ms = " + ltm);
            void V(string k, int? v) { if (v is int x) sb.AppendLine($"{k} = {KeyToName(x)}"); }
            V("lstick_up", L.LUp); V("lstick_down", L.LDown); V("lstick_left", L.LLeft); V("lstick_right", L.LRight);
            V("rstick_up", L.RUp); V("rstick_down", L.RDown); V("rstick_left", L.RLeft); V("rstick_right", L.RRight);
            V("walk_key", L.WalkKey); V("aim_key", L.MouseAimKey); V("toggle_key", L.ToggleKey);
            if (L.Cleared.Count > 0)
                sb.AppendLine("clear    = " + string.Join(", ", L.Cleared.Select(TargetToName)));
            foreach (var b in L.Binds)
                sb.AppendLine($"{TargetToName(b.Target),-5} = {KeyToName(b.Source)}");
            foreach (var offset in L.RightStickOffsets)
                sb.AppendLine($"rstick_offset = {KeyToName(offset.Source)}, {offset.X}, {offset.Y}");
        }

        if (c.LayerJumps.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("[layer_jumps]");
            foreach (var jump in c.LayerJumps)
                sb.AppendLine($"jump = {jump.From}, {jump.To}, {KeyToName(jump.Source)}, {(jump.OnRelease ? "release" : "press")}");
        }
        File.WriteAllText(path, sb.ToString());
    }
}

internal static class KbNative
{
    public const int WH_KEYBOARD_LL = 13;
    public const int WH_MOUSE_LL = 14;
    public const int HC_ACTION = 0;

    public const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101;
    public const int WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    public const uint LLKHF_INJECTED = 0x10;

    public const int WM_MOUSEMOVE = 0x200;
    public const int WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202;
    public const int WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205;
    public const int WM_MBUTTONDOWN = 0x207, WM_MBUTTONUP = 0x208;
    public const int WM_XBUTTONDOWN = 0x20B, WM_XBUTTONUP = 0x20C;
    public const int XBUTTON1 = 1;
    public const uint LLMHF_INJECTED = 0x01;
    public const uint LLMHF_LOWER_IL_INJECTED = 0x02;

    public const int ProcessPowerThrottling = 4;
    public const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    public const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
    public const uint PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll")] public static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetProcessInformation(nint hProcess, int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation, int processInformationSize);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nint dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public nint dwExtraInfo; }

    public delegate nint HookProc(int nCode, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SetWindowsHookExW(int idHook, HookProc lpfn, nint hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnhookWindowsHookEx(nint hhk);

    [DllImport("user32.dll")]
    public static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [DllImport("kernel32.dll")]
    public static extern nint GetModuleHandleW(string? name);

    // ---- raw input (true relative mouse deltas, unaffected by cursor clipping) ----
    public const int WM_INPUT = 0x00FF;
    public const uint RID_INPUT = 0x10000003;
    public const uint RIDEV_INPUTSINK = 0x00000100;
    public const ushort MOUSE_MOVE_ABSOLUTE = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public nint hwndTarget; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTHEADER { public uint dwType, dwSize; public nint hDevice, wParam; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    public struct RAWMOUSE
    {
        [FieldOffset(0)] public ushort usFlags;
        [FieldOffset(4)] public uint ulButtons;
        [FieldOffset(4)] public ushort usButtonFlags;
        [FieldOffset(6)] public ushort usButtonData;
        [FieldOffset(8)] public uint ulRawButtons;
        [FieldOffset(12)] public int lLastX;
        [FieldOffset(16)] public int lLastY;
        [FieldOffset(20)] public uint ulExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUT { public RAWINPUTHEADER header; public RAWMOUSE mouse; }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll")]
    public static extern uint GetRawInputData(nint hRawInput, uint uiCommand, nint pData, ref uint pcbSize, uint cbSizeHeader);

    // ---- cursor parking while mouse→stick emulates ----
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] public static extern bool ClipCursor(ref RECT r);
    [DllImport("user32.dll")] public static extern bool ClipCursor(nint r);
    [DllImport("user32.dll")] public static extern bool GetClipCursor(out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] public static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfoW(nint hMonitor, ref MONITORINFO lpmi);

    [DllImport("avrt.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint AvSetMmThreadCharacteristicsW(string taskName, ref uint taskIndex);
    [DllImport("avrt.dll", SetLastError = true)]
    public static extern bool AvRevertMmThreadCharacteristics(nint avrtHandle);
}

internal readonly struct MmcssScope : IDisposable
{
    private readonly nint _handle;
    private MmcssScope(nint handle) => _handle = handle;

    public static MmcssScope Enter(string taskName)
    {
        try
        {
            uint index = 0;
            return new MmcssScope(KbNative.AvSetMmThreadCharacteristicsW(taskName, ref index));
        }
        catch { return default; }
    }

    public void Dispose()
    {
        if (_handle != 0)
        {
            try { KbNative.AvRevertMmThreadCharacteristics(_handle); } catch { }
        }
    }
}

/// <summary>Keeps the OS cursor pinned to the active monitor centre while the mouse drives the stick.</summary>
internal static class CursorLock
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    static CursorLock()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ReleaseClip();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => ReleaseClip();
    }

    internal static void ReleaseClip()
    {
        try { KbNative.ClipCursor(0); } catch { }
    }

    private static (int X, int Y) ActiveMonitorCenter()
    {
        nint hwnd = KbNative.GetForegroundWindow();
        if (hwnd != 0)
        {
            nint mon = KbNative.MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            if (mon != 0)
            {
                var info = new KbNative.MONITORINFO { cbSize = (uint)Marshal.SizeOf<KbNative.MONITORINFO>() };
                if (KbNative.GetMonitorInfoW(mon, ref info))
                {
                    int w = info.rcMonitor.Right - info.rcMonitor.Left;
                    int h = info.rcMonitor.Bottom - info.rcMonitor.Top;
                    if (w > 0 && h > 0)
                        return (info.rcMonitor.Left + w / 2, info.rcMonitor.Top + h / 2);
                }
            }
        }
        return (KbNative.GetSystemMetrics(0) / 2, KbNative.GetSystemMetrics(1) / 2);
    }

    public static void Set(bool on)
    {
        if (on)
        {
            var (cx, cy) = ActiveMonitorCenter();
            var box = new KbNative.RECT { Left = cx, Top = cy, Right = cx + 1, Bottom = cy + 1 };
            KbNative.SetCursorPos(cx, cy);
            KbNative.ClipCursor(ref box);
        }
        else
        {
            KbNative.ClipCursor(0);
        }
    }

    internal static void Maintain(bool want, ref bool locked, ref nint lastFg, KbHooks? hooks)
    {
        if (!want)
        {
            if (locked)
            {
                ReleaseClip();
                locked = false;
                lastFg = 0;
            }
            return;
        }

        nint fg = KbNative.GetForegroundWindow();
        if (fg != 0)
        {
            KbNative.GetWindowThreadProcessId(fg, out uint pid);
            if (pid == (uint)Environment.ProcessId)
            {
                if (locked) ReleaseClip();
                locked = false;
                lastFg = fg;
                return;
            }
        }

        if (!locked || fg != lastFg)
        {
            hooks?.ResetCursorFallback();
            Set(true);
            hooks?.ResetCursorFallback();
            locked = true;
            lastFg = fg;
        }
    }
}

/// <summary>Global low-level keyboard + mouse hooks; writes a shared InputState.</summary>
public sealed class KbHooks : IDisposable
{
    private readonly Func<KbConfig> _getConfig;
    private readonly InputState _st;
    private readonly Action<bool> _onToggle;

    // Keep delegates rooted so the GC does not collect them while hooks are installed.
    private KbNative.HookProc? _kbProc, _msProc;
    private nint _kbHook, _msHook;
    private KbNative.POINT _last;
    private bool _haveLast;
    private RawWindow? _raw;   // preferred: true relative deltas; falls back to the LL cursor delta
    private long _rawDx, _rawDy;
    private bool _hadRawMotion;
    private volatile bool _rawMotionSeen;
    private long _lastRawTickMs;
    private long _prevRawQpc;
    private float _lastRawGapMs;
    private long _fallbackMotionStartMs;
    private readonly EventWaitHandle? _rawWake;
    private Thread? _inputThread;
    private Control? _dispatcher;
    private ApplicationContext? _inputContext;
    private long _rawFrames;
    private volatile Exception? _inputError;
    private readonly bool[] _suppressedKeys = new bool[256];
    private readonly bool[] _suppressedMouse = new bool[5];
    private int _toggleHeldSource;
    public Exception? InputError => _inputError;

    public KbHooks(KbConfig cfg, InputState st, Action<bool> onToggle)
        : this(() => cfg, st, onToggle, null) { }

    internal KbHooks(Func<KbConfig> getConfig, InputState st, Action<bool> onToggle, EventWaitHandle? rawWake = null)
    {
        _getConfig = getConfig; _st = st; _onToggle = onToggle; _rawWake = rawWake;
    }

    public void Install()
    {
        if (_inputThread is not null) return;
        using var ready = new ManualResetEventSlim();
        Exception? startupError = null;
        _inputError = null;
        _inputThread = new Thread(() => {
            bool announced = false;
            using var mmcss = MmcssScope.Enter("Games");
            try {
                _dispatcher = new Control();
                _ = _dispatcher.Handle;
                _inputContext = new ApplicationContext();
                InstallOnInputThread();
                announced = true; ready.Set();
                Application.Run(_inputContext);
            }
            catch (Exception error) {
                _inputError = error;
                if (!announced) { startupError = error; ready.Set(); }
                else lock (_st.Lock) _st.Emulating = false;
            }
            finally {
                UninstallOnInputThread();
                _inputContext?.Dispose(); _inputContext = null;
                _dispatcher?.Dispose(); _dispatcher = null;
            }
        }) { IsBackground = true, Name = "KbInput", Priority = ThreadPriority.Highest };
        _inputThread.SetApartmentState(ApartmentState.STA);
        _inputThread.Start();
        ready.Wait();
        if (startupError is not null) {
            _inputThread.Join(); _inputThread = null;
            throw new InvalidOperationException("Input thread startup failed", startupError);
        }
    }

    private void InstallOnInputThread()
    {
        _kbProc = KbProc;
        _msProc = MsProc;
        nint hMod = KbNative.GetModuleHandleW(null);

        _kbHook = KbNative.SetWindowsHookExW(KbNative.WH_KEYBOARD_LL, _kbProc, hMod, 0);
        _msHook = KbNative.SetWindowsHookExW(KbNative.WH_MOUSE_LL, _msProc, hMod, 0);

        if (_kbHook == 0 || _msHook == 0)
            throw new Exception($"SetWindowsHookEx failed: {Marshal.GetLastWin32Error()}");

        // Raw input and hooks share a dedicated message loop, independent of UI painting.
        try { _raw = new RawWindow(_getConfig, AddRaw); } catch { _raw?.Dispose(); _raw = null; }
        RawRegistered = _raw is { Registered: true };
    }

    /// <summary>True if raw mouse input registered (may still be undelivered; see <see cref="TakeDelta"/>).</summary>
    public bool RawRegistered { get; private set; }

    private void AddRaw(long dx, long dy)
    {
        long nowQpc = System.Diagnostics.Stopwatch.GetTimestamp();
        Interlocked.Increment(ref _rawFrames);
        if (dx == 0 && dy == 0) return;

        lock (_st.Lock)
        {
            _rawDx += dx;
            _rawDy += dy;
            if (_prevRawQpc != 0)
            {
                _lastRawGapMs = Math.Clamp((nowQpc - _prevRawQpc) * 1000f / System.Diagnostics.Stopwatch.Frequency, 0.05f, 500f);
            }
            _prevRawQpc = nowQpc;
            _hadRawMotion = true;
            _rawMotionSeen = true;
            _fallbackMotionStartMs = 0;
            Volatile.Write(ref _lastRawTickMs, Environment.TickCount64);
            if (_st.Emulating) _rawWake?.Set();
        }
    }

    /// <summary>Accepted raw mouse packets, including packets with no movement.</summary>
    public long RawFrames => Interlocked.Read(ref _rawFrames);

    internal void ResetCursorFallback()
    {
        lock (_st.Lock)
        {
            _haveLast = false;
            _st.Dx = _st.Dy = 0;
            _st.HadMouseMotion = false;
            _fallbackMotionStartMs = 0;
        }
    }

    /// <summary>
    /// Consumes movement for this tick. Fall back to cursor deltas until Raw Input delivers
    /// actual motion, and again if non-injected cursor motion occurs for 2s without raw input.
    /// </summary>
    public MouseDelta TakeDelta() => TakeDelta(out _);

    internal MouseDelta TakeDelta(out bool rawMotionActive)
    {
        lock (_st.Lock)
        {
            if (_rawMotionSeen && _fallbackMotionStartMs != 0 && Environment.TickCount64 - _fallbackMotionStartMs >= 2000)
            {
                _rawMotionSeen = false;
                _fallbackMotionStartMs = 0;
            }
            rawMotionActive = _rawMotionSeen;
            float rawGap = _hadRawMotion ? _lastRawGapMs : 0f;
            var delta = rawMotionActive
                ? new MouseDelta(_rawDx, _rawDy, Timestamp: System.Diagnostics.Stopwatch.GetTimestamp(), HadMotion: _hadRawMotion, RawGapMs: rawGap)
                : new MouseDelta(_st.Dx, _st.Dy, Timestamp: System.Diagnostics.Stopwatch.GetTimestamp(),
                    HadMotion: _st.HadMouseMotion || _st.Dx != 0 || _st.Dy != 0);
            _rawDx = _rawDy = 0;
            _st.Dx = _st.Dy = 0;
            _hadRawMotion = _st.HadMouseMotion = false;
            _rawWake?.Reset();
            return delta;
        }
    }

    private static bool SourceMatches(int expected, int actual)
    {
        if (expected == actual) return true;
        if (expected is 0x10 or 0x11 or 0x12)
        {
            int left = 0xA0 + (expected - 0x10) * 2;
            return actual == left || actual == left + 1;
        }
        return false;
    }

    private bool ShouldConsume(KbConfig cfg, int source)
    {
        if (!_st.Emulating) return false;
        bool consumed = Src.IsMouse(source)
            ? cfg.MouseConsumed[Src.MouseIndex(source)]
            : (source > 0 && source < 256 && cfg.Consumed[source]);
        if (!consumed) return false;
        if (!_st.Passthrough) return true;

        int shiftId = _st.ShiftId;
        if (cfg.LayerJumps.Count > 0 && shiftId != 0)
        {
            for (int i = 0; i < cfg.LayerJumps.Count; i++)
            {
                var j = cfg.LayerJumps[i];
                if (j.From == shiftId && SourceMatches(j.Source, source)) return true;
            }
            for (int i = 0; i < cfg.Layers.Count; i++)
            {
                var l = cfg.Layers[i];
                if (l.ImportId != 0) continue;
                for (int k = 0; k < l.Activate.Count; k++)
                    if (SourceMatches(l.Activate[k], source)) return true;
            }
            return false;
        }

        for (int i = 0; i < cfg.Layers.Count; i++)
        {
            var l = cfg.Layers[i];
            if (l.ImportId != 0 && cfg.LayerJumps.Count > 0) continue;
            for (int k = 0; k < l.Activate.Count; k++)
                if (SourceMatches(l.Activate[k], source)) return true;
        }
        return false;
    }

    private int EffectiveToggleKey(KbConfig cfg)
    {
        int activeIdx = _st.Emulating ? _st.ActiveLayerIndex : -1;
        if (activeIdx >= 0 && activeIdx < cfg.Layers.Count && cfg.Layers[activeIdx].ToggleKey is int ltk)
            return ltk;
        return cfg.ToggleKey;
    }

    private bool TryHandleToggle(KbConfig cfg, int source, bool down, bool up)
    {
        if (up)
        {
            lock (_st.Lock)
            {
                if (_toggleHeldSource == source) { _toggleHeldSource = 0; return true; }
            }
            return false;
        }

        int toggleKey = EffectiveToggleKey(cfg);
        if (toggleKey == Src.None || !SourceMatches(toggleKey, source)) return false;
        if (!down) return false;

        bool fire = false, on = false;
        lock (_st.Lock)
        {
            if (_toggleHeldSource == 0)
            {
                _toggleHeldSource = source;
                _st.Emulating = !_st.Emulating;
                on = _st.Emulating;
                fire = true;
            }
        }
        if (fire)
        {
            try { _onToggle(on); } catch { }
        }
        return true;
    }

    private nint KbProc(int code, nint wParam, nint lParam)
    {
        if (code == KbNative.HC_ACTION)
        {
            var k = Marshal.PtrToStructure<KbNative.KBDLLHOOKSTRUCT>(lParam);
            var cfg = _getConfig();
            int vk = (int)k.vkCode;
            bool injected = (k.flags & KbNative.LLKHF_INJECTED) != 0;
            bool ignoreInjected = injected && !cfg.AllowInjected;
            int msg = (int)wParam;
            bool down = msg == KbNative.WM_KEYDOWN || msg == KbNative.WM_SYSKEYDOWN;
            bool up = msg == KbNative.WM_KEYUP || msg == KbNative.WM_SYSKEYUP;

            if (!ignoreInjected && vk > 0 && vk < 256)
            {
                if (TryHandleToggle(cfg, vk, down, up)) return 1;
                lock (_st.Lock)
                {
                    if (down)
                    {
                        bool wasDown = _st.Key[vk];
                        _st.Key[vk] = true;
                        if (!wasDown) _suppressedKeys[vk] = ShouldConsume(cfg, vk);
                        if (_suppressedKeys[vk]) return 1;
                    }
                    else if (up)
                    {
                        _st.Key[vk] = false;
                        if (_suppressedKeys[vk]) { _suppressedKeys[vk] = false; return 1; }
                    }
                }
            }
        }
        return KbNative.CallNextHookEx(_kbHook, code, wParam, lParam);
    }

    private nint MsProc(int code, nint wParam, nint lParam)
    {
        if (code == KbNative.HC_ACTION)
        {
            int msg = (int)wParam;
            if (msg == KbNative.WM_MOUSEMOVE && _rawMotionSeen
                && Environment.TickCount64 - Volatile.Read(ref _lastRawTickMs) < 500)
                return KbNative.CallNextHookEx(_msHook, code, wParam, lParam);

            var m = Marshal.PtrToStructure<KbNative.MSLLHOOKSTRUCT>(lParam);
            var cfg = _getConfig();
            bool injected = (m.flags & (KbNative.LLMHF_INJECTED | KbNative.LLMHF_LOWER_IL_INJECTED)) != 0;
            bool ignoreInjected = injected && !cfg.AllowInjected;

            int idx = -1;
            bool isDown = false, isUp = false;
            switch (msg)
            {
                case KbNative.WM_LBUTTONDOWN: idx = 0; isDown = true; break;
                case KbNative.WM_LBUTTONUP:   idx = 0; isUp = true; break;
                case KbNative.WM_RBUTTONDOWN: idx = 1; isDown = true; break;
                case KbNative.WM_RBUTTONUP:   idx = 1; isUp = true; break;
                case KbNative.WM_MBUTTONDOWN: idx = 2; isDown = true; break;
                case KbNative.WM_MBUTTONUP:   idx = 2; isUp = true; break;
                case KbNative.WM_XBUTTONDOWN:
                    idx = ((m.mouseData >> 16) == KbNative.XBUTTON1) ? 3 : 4;
                    isDown = true;
                    break;
                case KbNative.WM_XBUTTONUP:
                    idx = ((m.mouseData >> 16) == KbNative.XBUTTON1) ? 3 : 4;
                    isUp = true;
                    break;
            }

            if (idx >= 0 && !ignoreInjected && TryHandleToggle(cfg, Src.MouseL + idx, isDown, isUp))
                return 1;

            lock (_st.Lock)
            {
                if (msg == KbNative.WM_MOUSEMOVE)
                {
                    // Cursor deltas stop at a clipped screen edge, so raw input is preferred
                    // (see TakeDelta); ignore injected warps unless AllowInjected is set.
                    if (!ignoreInjected && _haveLast)
                    {
                        long ddx = m.pt.X - _last.X, ddy = m.pt.Y - _last.Y;
                        bool moved = ddx != 0 || ddy != 0;
                        _st.Dx += ddx; _st.Dy += ddy;
                        _st.HadMouseMotion |= moved;
                        if (moved && _rawMotionSeen && !_hadRawMotion && _fallbackMotionStartMs == 0)
                            _fallbackMotionStartMs = Environment.TickCount64;
                    }
                    _last = m.pt; _haveLast = true;
                }
                else if (idx >= 0 && !ignoreInjected)
                {
                    if (isDown)
                    {
                        bool wasDown = _st.Mouse[idx];
                        _st.Mouse[idx] = true;
                        if (!wasDown) _suppressedMouse[idx] = ShouldConsume(cfg, Src.MouseL + idx);
                        if (_suppressedMouse[idx]) return 1;
                    }
                    else if (isUp)
                    {
                        _st.Mouse[idx] = false;
                        if (_suppressedMouse[idx]) { _suppressedMouse[idx] = false; return 1; }
                    }
                }
            }
        }
        return KbNative.CallNextHookEx(_msHook, code, wParam, lParam);
    }

    public void Dispose()
    {
        var thread = _inputThread;
        if (thread is null) return;
        if (thread == Thread.CurrentThread) {
            _inputContext?.ExitThread();
            return;
        }
        var dispatcher = _dispatcher;
        if (dispatcher is not null && thread.IsAlive) {
            try { dispatcher.BeginInvoke(new MethodInvoker(() => _inputContext?.ExitThread())); }
            catch (InvalidOperationException) { /* The input loop already exited. */ }
        }
        thread.Join();
        _inputThread = null;
    }

    private void UninstallOnInputThread()
    {
        if (_kbHook != 0) { KbNative.UnhookWindowsHookEx(_kbHook); _kbHook = 0; }
        if (_msHook != 0) { KbNative.UnhookWindowsHookEx(_msHook); _msHook = 0; }
        _raw?.Dispose(); _raw = null;
        RawRegistered = false;
    }

    /// <summary>Hidden top-level window that subscribes to raw mouse input (RIDEV_INPUTSINK).</summary>
    private sealed class RawWindow : NativeWindow, IDisposable
    {
        private readonly Func<KbConfig> _getConfig;
        private readonly Action<long, long> _onDelta;
        private readonly nint _buf;
        private readonly int _bufSize = Marshal.SizeOf<KbNative.RAWINPUT>();

        public bool Registered { get; }

        public RawWindow(Func<KbConfig> getConfig, Action<long, long> onDelta)
        {
            _getConfig = getConfig; _onDelta = onDelta;
            CreateHandle(new CreateParams());
            _buf = Marshal.AllocHGlobal(_bufSize);

            var rid = new KbNative.RAWINPUTDEVICE
            {
                usUsagePage = 0x01, usUsage = 0x02,
                dwFlags = KbNative.RIDEV_INPUTSINK,
                hwndTarget = Handle,
            };
            Registered = KbNative.RegisterRawInputDevices(new[] { rid }, 1,
                (uint)Marshal.SizeOf<KbNative.RAWINPUTDEVICE>());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == KbNative.WM_INPUT)
            {
                uint cb = (uint)_bufSize;
                uint got = KbNative.GetRawInputData(m.LParam, KbNative.RID_INPUT, _buf, ref cb,
                    (uint)Marshal.SizeOf<KbNative.RAWINPUTHEADER>());
                if (got != 0xFFFFFFFF && got >= (uint)_bufSize)
                {
                    var ri = Marshal.PtrToStructure<KbNative.RAWINPUT>(_buf);
                    // dwType 0 = mouse; SendInput leaves hDevice null, so it is our own injection
                    // unless AllowInjected. Absolute (tablet/RDP) moves are not relative deltas.
                    if (ri.header.dwType == 0
                        && (ri.header.hDevice != 0 || _getConfig().AllowInjected)
                        && (ri.mouse.usFlags & KbNative.MOUSE_MOVE_ABSOLUTE) == 0)
                    {
                        _onDelta(ri.mouse.lLastX, ri.mouse.lLastY);
                    }
                }
                m.Result = 0;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            // RIDEV_REMOVE with a null window unregisters.
            var off = new KbNative.RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x02, dwFlags = 0x00000001, hwndTarget = 0 };
            KbNative.RegisterRawInputDevices(new[] { off }, 1, (uint)Marshal.SizeOf<KbNative.RAWINPUTDEVICE>());
            Marshal.FreeHGlobal(_buf);
            DestroyHandle();
        }
    }
}

/// <summary>Mouse movement for one feeder tick (raw or fallback), with the elapsed ms.</summary>
public readonly record struct MouseDelta(long Dx, long Dy, float DtMs = 4f,
    long Timestamp = 0, bool? HadMotion = null, float RawGapMs = 0f);

/// <summary>Builds one Xbox 360 report from the current input state and submits it.</summary>
public static class KbMapping
{
    internal static bool SourcePressed(int source, bool[] key, bool[] mouse)
    {
        if (Src.IsMouse(source)) return mouse[Src.MouseIndex(source)];
        if (source <= 0 || source >= key.Length) return false;
        if (source is 0x10 or 0x11 or 0x12)
        {
            int left = 0xA0 + (source - 0x10) * 2;
            return key[source] || key[left] || key[left + 1];
        }
        return key[source];
    }

    private static short ToAxis(float v)
    {
        v = v < -1f ? -1f : (v > 1f ? 1f : v);
        return (short)Math.Round(v * 32767.0);
    }

    private static float Clamp(float v) => v < -1f ? -1f : (v > 1f ? 1f : v);

    private static float EvalMouseResponse(float input, KbConfig config, float powerCurve)
    {
        if (!config.CustomMouseCurve) return MathF.Pow(input, powerCurve);

        Span<float> xs = stackalloc float[9];
        Span<float> ys = stackalloc float[9];
        int n = 0;
        xs[n] = 0f; ys[n++] = 0f;
        if (config.MouseCurve10 is int p10) { xs[n] = 0.10f; ys[n++] = p10 / 100f; }
        xs[n] = 0.25f; ys[n++] = config.MouseCurve25 / 100f;
        if (config.MouseCurve40 is int p40) { xs[n] = 0.40f; ys[n++] = p40 / 100f; }
        xs[n] = 0.50f; ys[n++] = config.MouseCurve50 / 100f;
        if (config.MouseCurve65 is int p65) { xs[n] = 0.65f; ys[n++] = p65 / 100f; }
        xs[n] = 0.75f; ys[n++] = config.MouseCurve75 / 100f;
        if (config.MouseCurve90 is int p90) { xs[n] = 0.90f; ys[n++] = p90 / 100f; }
        xs[n] = 1f; ys[n++] = 1f;

        for (int i = 1; i < n; i++)
        {
            if (input <= xs[i] || i == n - 1)
            {
                float span = xs[i] - xs[i - 1];
                float t = span > 0f ? Math.Clamp((input - xs[i - 1]) / span, 0f, 1f) : 0f;
                if (!config.SmoothMouseCurve || n < 3)
                    return ys[i - 1] + (ys[i] - ys[i - 1]) * t;

                Span<float> h = stackalloc float[8];
                Span<float> d = stackalloc float[8];
                Span<float> m = stackalloc float[9];
                for (int k = 0; k < n - 1; k++)
                {
                    h[k] = xs[k + 1] - xs[k];
                    d[k] = h[k] > 0f ? (ys[k + 1] - ys[k]) / h[k] : 0f;
                }
                for (int k = 1; k < n - 1; k++)
                {
                    if (d[k - 1] * d[k] <= 0f) m[k] = 0f;
                    else
                    {
                        float w1 = 2f * h[k] + h[k - 1];
                        float w2 = h[k] + 2f * h[k - 1];
                        m[k] = (w1 + w2) / (w1 / d[k - 1] + w2 / d[k]);
                    }
                }
                m[0] = ((2f * h[0] + h[1]) * d[0] - h[0] * d[1]) / (h[0] + h[1]);
                if (m[0] * d[0] <= 0f) m[0] = 0f;
                else if (MathF.Abs(m[0]) > 3f * MathF.Abs(d[0])) m[0] = 3f * d[0];
                int last = n - 2;
                m[n - 1] = ((2f * h[last] + h[last - 1]) * d[last] - h[last] * d[last - 1]) / (h[last] + h[last - 1]);
                if (m[n - 1] * d[last] <= 0f) m[n - 1] = 0f;
                else if (MathF.Abs(m[n - 1]) > 3f * MathF.Abs(d[last])) m[n - 1] = 3f * d[last];

                float t2 = t * t, t3 = t2 * t;
                float h00 = 2f * t3 - 3f * t2 + 1f;
                float h10 = t3 - 2f * t2 + t;
                float h01 = -2f * t3 + 3f * t2;
                float h11 = t3 - t2;
                return Math.Clamp(h00 * ys[i - 1] + h10 * span * m[i - 1] + h01 * ys[i] + h11 * span * m[i], 0f, 1f);
            }
        }
        return 1f;
    }

    private static float SoftDzScale(float input, float soft)
    {
        if (soft <= 0f || input >= soft) return 1f;
        float t = Math.Clamp(input / soft, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float ShapeMouseAxis(float axis, KbConfig config, RewasdMouseSettings? imported, bool horizontal,
        KbLayer? layer = null, float? curveOverride = null, float? maxOverride = null, float? yRatioOverride = null)
    {
        if (axis == 0f) return 0f;

        float input = Math.Min(1f, MathF.Abs(axis));
        float response = imported is not null
            ? MathF.Abs(imported.Shape(axis, horizontal))
            : EvalMouseResponse(input, config, curveOverride ?? layer?.Curve ?? config.Curve);

        if (response == 0f) return 0f;
        float max = Math.Clamp(maxOverride ?? (layer?.MaxDeflection ?? config.MouseMaxDeflection), 0f, 100f) / 100f;
        float dz = horizontal ? config.GameDeadzone : (config.GameDeadzoneY ?? config.GameDeadzone);
        float softScale = imported is null ? SoftDzScale(input, config.GameDeadzoneSoft) : 1f;
        float initial = Math.Min(max, Math.Clamp(dz, 0f, 0.9f)) * softScale;
        float mag = initial + response * (max - initial);
        if (!horizontal && imported is null)
        {
            float yRatio = Math.Clamp(yRatioOverride ?? layer?.GameYRatio ?? config.GameYRatio, 0.25f, 4f);
            mag = Math.Min(max, mag * yRatio);
        }
        return MathF.CopySign(mag, axis);
    }

    private static readonly Target[] Targets =
        Enum.GetValues<Target>().Where(t => t != Target.None).ToArray();

    internal static (float X, float Y) ShapeMouseVector(float x, float y, KbConfig config,
        RewasdMouseSettings? imported, KbLayer? layer = null, float? curveOverride = null, float? maxOverride = null,
        float? yRatioOverride = null)
    {
        // Imported profiles have distinct horizontal/vertical curves; retain their semantics.
        if (!config.RadialMouseCurve || imported is not null)
            return (ShapeMouseAxis(x, config, imported, true, layer, curveOverride, maxOverride, yRatioOverride),
                    ShapeMouseAxis(y, config, imported, false, layer, curveOverride, maxOverride, yRatioOverride));
        double length = Math.Sqrt((double)x * x + (double)y * y);
        if (length == 0) return (0, 0);

        float clampedInput = (float)Math.Min(length, 1.0);
        float response = EvalMouseResponse(clampedInput, config, curveOverride ?? layer?.Curve ?? config.Curve);
        if (response == 0f) return (0, 0);

        float max = Math.Clamp(maxOverride ?? (layer?.MaxDeflection ?? config.MouseMaxDeflection), 0f, 100f) / 100f;
        float softScale = SoftDzScale(clampedInput, config.GameDeadzoneSoft);
        float dzX = Math.Min(max, Math.Clamp(config.GameDeadzone, 0f, 0.9f)) * softScale;
        float dzY = Math.Min(max, Math.Clamp(config.GameDeadzoneY ?? config.GameDeadzone, 0f, 0.9f)) * softScale;
        double ux = x / length, uy = y / length;
        double radX = ux * (dzX + response * (max - dzX));
        double radY = uy * (dzY + response * (max - dzY));
        double outX = radX, outY = radY;
        if (config.GameDeadzoneShape != DeadzoneShape.Radial)
        {
            double axX = ux == 0 ? 0 : Math.CopySign(dzX + Math.Abs(ux) * response * (max - dzX), ux);
            double axY = uy == 0 ? 0 : Math.CopySign(dzY + Math.Abs(uy) * response * (max - dzY), uy);
            outX = config.GameDeadzoneShape == DeadzoneShape.Axial ? axX : 0.5 * (radX + axX);
            outY = config.GameDeadzoneShape == DeadzoneShape.Axial ? axY : 0.5 * (radY + axY);
        }
        double yRatio = Math.Clamp(yRatioOverride ?? layer?.GameYRatio ?? config.GameYRatio, 0.25f, 4f);
        if (Math.Abs(yRatio - 1.0) > 1e-5) outY *= yRatio;
        double outLen = Math.Sqrt(outX * outX + outY * outY);
        if (outLen > max && outLen > 0)
        {
            double s = max / outLen;
            outX *= s;
            outY *= s;
        }
        return ((float)outX, (float)outY);
    }

    internal static float MouseInputRatio(float x, float y, KbConfig config, RewasdMouseSettings? imported)
    {
        if (imported is not null) { x *= imported.ScaleX / 400f; y *= imported.ScaleY / 400f; }
        return config.RadialMouseCurve && imported is null
            ? (float)Math.Sqrt((double)x * x + (double)y * y)
            : Math.Max(MathF.Abs(x), MathF.Abs(y));
    }

    public static void Apply(IXbox360Controller pad, KbConfig c, InputState st, MouseDelta? delta = null)
    {
        pad.AutoSubmitReport = false;
        bool[] key = st.FeedKeys;
        bool[] mouse = st.FeedMouse;
        long dx, dy;
        lock (st.Lock)
        {
            st.Key.CopyTo(key, 0);
            st.Mouse.CopyTo(mouse, 0);
            if (delta is { } d) { dx = d.Dx; dy = d.Dy; }
            else { dx = st.Dx; dy = st.Dy; st.Dx = 0; st.Dy = 0; }
        }

        bool P(int src) => SourcePressed(src, key, mouse);

        // --- active layer (reWASD-style hold / toggle) ---
        int active = -1;
        var lt = st.LayerToggle;
        var lp = st.LayerPrev;
        for (int i = 0; i < c.Layers.Count && i < lt.Length; i++)
        {
            var ly = c.Layers[i];
            if (ly.ImportId != 0 && c.LayerJumps.Count > 0) continue;
            bool pressed = false;
            foreach (var a in ly.Activate) if (P(a)) { pressed = true; break; }

            if (ly.Toggle)
            {
                if (pressed && !lp[i]) lt[i] = !lt[i];
                lp[i] = pressed;
                if (lt[i]) active = i;
            }
            else if (pressed) active = i;
        }
        if (c.LayerJumps.Count > 0)
        {
            if (st.JumpConfig != c)
            {
                if (st.JumpConfig is null || !st.JumpConfig.LayerJumps.SequenceEqual(c.LayerJumps))
                {
                    st.JumpPrev = new bool[c.LayerJumps.Count];
                    st.ShiftId = 0;
                }
                st.JumpConfig = c;
            }
            int next = st.ShiftId;
            bool jumped = false;
            int usedJumpSource = Src.None;
            for (int i = 0; i < c.LayerJumps.Count; i++)
            {
                var jump = c.LayerJumps[i];
                bool pressed = P(jump.Source);
                if (!jumped && jump.From == st.ShiftId && pressed != st.JumpPrev[i]
                    && pressed != jump.OnRelease)
                {
                    next = jump.To;
                    jumped = true;
                    usedJumpSource = jump.Source;
                }
                st.JumpPrev[i] = pressed;
            }
            if (jumped && next == 0)
            {
                for (int i = 0; i < c.LayerJumps.Count; i++)
                {
                    var candidate = c.LayerJumps[i];
                    if (candidate.From == 0 && candidate.To != 0 && !candidate.OnRelease
                        && P(candidate.Source) && candidate.Source != usedJumpSource)
                    {
                        bool hasReleaseReturn = false;
                        for (int r = 0; r < c.LayerJumps.Count; r++)
                        {
                            var ret = c.LayerJumps[r];
                            if (ret.From == candidate.To && ret.To == 0 && ret.Source == candidate.Source && ret.OnRelease)
                            {
                                hasReleaseReturn = true;
                                break;
                            }
                        }
                        if (hasReleaseReturn)
                        {
                            next = candidate.To;
                            break;
                        }
                    }
                }
            }
            st.ShiftId = next;
            int jumpActive = next != 0 ? c.Layers.FindIndex(layer => layer.ImportId == next) : -1;
            if (jumpActive >= 0 && c.Layers[jumpActive].Passthrough) active = jumpActive;
            else if (active < 0) active = jumpActive;
        }
        else if (st.ShiftId != 0 || st.JumpConfig is not null)
        {
            st.ShiftId = 0;
            st.JumpConfig = null;
            st.JumpPrev = Array.Empty<bool>();
        }
        st.ActiveLayerIndex = active;
        KbLayer? L = active >= 0 ? c.Layers[active] : null;
        st.Passthrough = L?.Passthrough == true;
        if (st.Passthrough)
        {
            st.MouseDrivingStick = false;
            ResetMotion(st);
            Neutral(pad);
            return;
        }

        bool TargetPressed(Target t)
        {
            if (L is not null)
            {
                bool overridden = false, pressed = false;
                foreach (var b in L.Binds)
                    if (b.Target == t) { overridden = true; pressed |= P(b.Source); }
                if (overridden) return pressed;
                if (L.Cleared.Contains(t)) return false;
            }
            foreach (var b in c.Binds) if (b.Target == t && P(b.Source)) return true;
            return false;
        }

        int lUp = L?.LUp ?? c.LUp, lDown = L?.LDown ?? c.LDown;
        int lLeft = L?.LLeft ?? c.LLeft, lRight = L?.LRight ?? c.LRight;
        int rUp = L?.RUp ?? c.RUp, rDown = L?.RDown ?? c.RDown;
        int rLeft = L?.RLeft ?? c.RLeft, rRight = L?.RRight ?? c.RRight;
        int walk = L?.WalkKey ?? c.WalkKey;
        int aim = L?.MouseAimKey ?? c.MouseAimKey;
        bool mouseEnabled = L?.MouseEnabled ?? c.MouseEnabled;
        var importedMouse = c.UseImportedMouse ? L?.ImportedMouse ?? c.ImportedMouse : null;

        // --- left stick ---
        float lx = (P(lRight) ? 1f : 0f) - (P(lLeft) ? 1f : 0f);
        float lyv = (P(lUp) ? 1f : 0f) - (P(lDown) ? 1f : 0f);
        float len = MathF.Sqrt(lx * lx + lyv * lyv);
        if (len > 1f) { lx /= len; lyv /= len; }

        float mag = P(walk) ? 0.5f : 1.0f;
        int dz = c.LeftDeadzone * 32767 / 100;
        if (ToAxis(MathF.Min(len, 1f) * mag) < dz) mag = 0f;
        pad.SetAxisValue(Xbox360Axis.LeftThumbX, ToAxis(lx * mag));
        pad.SetAxisValue(Xbox360Axis.LeftThumbY, ToAxis(lyv * mag));

        // --- right stick ---
        float rx = (P(rRight) ? 1f : 0f) - (P(rLeft) ? 1f : 0f);
        float ry = (P(rUp) ? 1f : 0f) - (P(rDown) ? 1f : 0f);

        // --- right stick: mouse velocity -> stick (reWASD-style pipeline) ---
        bool aimActive = aim == Src.None || P(aim);
        st.MouseDrivingStick = mouseEnabled && aimActive;
        float dt = 4f;
        if (delta is { } dd && dd.DtMs > 0f) dt = dd.DtMs;
        st.LayerBlend.Update(active, c, L, dt);

        if (mouseEnabled && aimActive)
        {
            // noise filter: drop moves shorter than MouseNoisePx (coalesce sub-threshold 1kHz packets over <=2.5ms)
            int noise = importedMouse?.NoiseFilter ?? c.MouseNoisePx;
            bool hadMotion = (delta?.HadMotion ?? false) || dx != 0 || dy != 0;
            if (noise > 1)
            {
                if (dx == 0 && dy == 0)
                {
                    st.NoiseAgeMs += dt;
                    if (st.NoiseAgeMs > 2.5f) { st.NoiseAccX = st.NoiseAccY = 0; }
                    hadMotion = false;
                }
                else
                {
                    if (st.NoiseAgeMs + dt > 2.5f) { st.NoiseAccX = st.NoiseAccY = 0; st.NoiseAgeMs = 0; }
                    else
                    {
                        if (dx * st.NoiseAccX < 0) st.NoiseAccX = 0;
                        if (dy * st.NoiseAccY < 0) st.NoiseAccY = 0;
                    }
                    st.NoiseAccX += dx;
                    st.NoiseAccY += dy;
                    st.NoiseAgeMs += dt;
                    if ((double)st.NoiseAccX * st.NoiseAccX + (double)st.NoiseAccY * st.NoiseAccY < (double)noise * noise)
                    {
                        dx = dy = 0;
                        hadMotion = false;
                    }
                    else
                    {
                        dx = st.NoiseAccX;
                        dy = st.NoiseAccY;
                        st.NoiseAccX = st.NoiseAccY = 0;
                        st.NoiseAgeMs = 0;
                        hadMotion = true;
                    }
                }
            }
            else if (noise == 1 && (dx != 0 || dy != 0) && (double)dx * dx + (double)dy * dy < 1.0)
            {
                dx = dy = 0;
                hadMotion = false;
            }
            // Lengthen the filter time constant while keeping a response of 1 immediate.
            float smooth = importedMouse is null ? c.Smooth
                : 1f - MathF.Pow(1f - c.Smooth, 1f / (1f + importedMouse.Smoothing / 10f));
            st.Motion.Update(dx, dy, dt, hadMotion, c, smooth, st.LayerBlend.SensX, st.LayerBlend.SensY, delta?.RawGapMs ?? 0f);
            st.VelX = st.Motion.X;
            st.VelY = st.Motion.Y;
            st.MouseIdleMs = st.Motion.IdleMs;
        }
        else
        {
            ResetMotion(st);
        }

        if (mouseEnabled && aimActive)
        {
            float full = Math.Max(50f, c.MouseFullPps);
            float ratio = MouseInputRatio(st.VelX / full, -st.VelY / full, c, importedMouse);
            st.MouseCurrentInputRatio = ratio;
            st.MouseClipHoldMs = Math.Max(0, st.MouseClipHoldMs - (float.IsFinite(dt) ? dt : 4));
            if (st.MouseClipHoldMs == 0) st.MouseClipRatio = 0;
            float maxDeflection = st.LayerBlend.MaxDeflection;
            if (ratio > 1.001f && maxDeflection > 0) {
                st.MouseClipRatio = Math.Max(st.MouseClipRatio, ratio);
                st.MouseClipHoldMs = 750;
            }
            float inX = st.VelX / full, inY = -st.VelY / full;
            bool allowCarry = st.MouseIdleMs <= 2.5f;
            if (importedMouse is not null)
            {
                float scaleX = importedMouse.ScaleX / 400f, scaleY = importedMouse.ScaleY / 400f;
                var carried = st.Carry.Update(inX * scaleX, inY * scaleY, dt, c.MouseFlickCarryMs, false, allowCarry);
                inX = carried.X / scaleX;
                inY = carried.Y / scaleY;
            }
            else
            {
                (inX, inY) = st.Carry.Update(inX, inY, dt, c.MouseFlickCarryMs, c.RadialMouseCurve, allowCarry);
            }
            var shaped = ShapeMouseVector(inX, inY, c, importedMouse, L, st.LayerBlend.Curve, st.LayerBlend.MaxDeflection, st.LayerBlend.GameYRatio);
            shaped = st.Transition.Update(shaped.X, shaped.Y, dt, c.MouseTransitionMs);
            rx = Clamp(rx + shaped.X);
            ry = Clamp(ry + shaped.Y);
        }

        // Relative holds add to the current report, never to the mouse history or previous report.
        if (L is not null)
        {
            float offX = 0f, offY = 0f;
            foreach (var offset in L.RightStickOffsets)
                if (P(offset.Source)) { offX += offset.X / 32767f; offY += offset.Y / 32767f; }
            if (offX != 0f || offY != 0f)
            {
                if (!c.SmartRecoilBlend) { rx += offX; ry += offY; }
                else
                {
                    static float BlendOffset(float manual, float offset)
                    {
                        if (offset == 0f) return manual;
                        if (manual != 0f && manual * offset > 0f)
                            return MathF.CopySign(MathF.Max(MathF.Abs(manual), MathF.Abs(offset)), offset);
                        return manual + offset;
                    }
                    rx = BlendOffset(rx, offX);
                    ry = BlendOffset(ry, offY);
                }
            }
        }
        rx = Clamp(rx); ry = Clamp(ry);

        // Empty observations age the velocity window; the idle timeout clears its remaining tail.
        st.StickRX = rx; st.StickRY = ry;
        pad.SetAxisValue(Xbox360Axis.RightThumbX, ToAxis(st.StickRX));
        pad.SetAxisValue(Xbox360Axis.RightThumbY, ToAxis(st.StickRY));

        // --- buttons / triggers / dpad (all targets, so a layer can clear a base bind) ---
        foreach (var t in Targets)
        {
            bool pressed = TargetPressed(t);
            switch (t)
            {
                case Target.A:     pad.SetButtonState(Xbox360Button.A, pressed); break;
                case Target.B:     pad.SetButtonState(Xbox360Button.B, pressed); break;
                case Target.X:     pad.SetButtonState(Xbox360Button.X, pressed); break;
                case Target.Y:     pad.SetButtonState(Xbox360Button.Y, pressed); break;
                case Target.LB:    pad.SetButtonState(Xbox360Button.LeftShoulder, pressed); break;
                case Target.RB:    pad.SetButtonState(Xbox360Button.RightShoulder, pressed); break;
                case Target.LS:    pad.SetButtonState(Xbox360Button.LeftThumb, pressed); break;
                case Target.RS:    pad.SetButtonState(Xbox360Button.RightThumb, pressed); break;
                case Target.Start: pad.SetButtonState(Xbox360Button.Start, pressed); break;
                case Target.Back:  pad.SetButtonState(Xbox360Button.Back, pressed); break;
                case Target.Guide: pad.SetButtonState(Xbox360Button.Guide, pressed); break;
                case Target.Up:    pad.SetButtonState(Xbox360Button.Up, pressed); break;
                case Target.Down:  pad.SetButtonState(Xbox360Button.Down, pressed); break;
                case Target.Left:  pad.SetButtonState(Xbox360Button.Left, pressed); break;
                case Target.Right: pad.SetButtonState(Xbox360Button.Right, pressed); break;
                case Target.LT:    pad.SetSliderValue(Xbox360Slider.LeftTrigger, (byte)(pressed ? 255 : 0)); break;
                case Target.RT:    pad.SetSliderValue(Xbox360Slider.RightTrigger, (byte)(pressed ? 255 : 0)); break;
            }
        }

        pad.SubmitReport();
    }

    public static void Neutral(IXbox360Controller pad)
    {
        pad.AutoSubmitReport = false;
        pad.ResetReport();
        pad.SubmitReport();
    }

    /// <summary>Zeroes the derived mouse-velocity/stick state so nothing carries over.</summary>
    public static void ResetMotion(InputState st)
    {
        st.VelX = st.VelY = st.MouseIdleMs = 0;
        st.StickRX = st.StickRY = 0;
        st.NoiseAccX = st.NoiseAccY = 0;
        st.NoiseAgeMs = 0;
        st.MouseClipRatio = st.MouseClipHoldMs = 0;
        st.MouseCurrentInputRatio = 0;
        st.Motion.Reset();
        st.Carry.Reset();
        st.Transition.Reset();
        st.LayerBlend.Reset();
    }
}

/// <summary>Presents a virtual Xbox 360 pad, fed from the keyboard/mouse hooks.</summary>
public sealed class KbEngine : IDisposable
{
    internal static volatile int ActiveVirtualSlot = -1;
    private ViGEmClient? _client;
    private IXbox360Controller? _pad;
    private KbHooks? _hooks;
    private Thread? _thread;
    private FeedTimer? _timer;
    private readonly ManualResetEvent _stopFeed = new(false);
    private readonly AutoResetEvent _rawWake = new(false);
    private volatile bool _run;
    private volatile bool _rawMotionActive;
    private volatile float _feedIntervalMs;
    private long _reportCount, _reportElapsedTicks, _reportMaxTicks;
    private bool _disposed;
    private volatile InputTrace? _trace;
    public bool TraceBusy => _trace?.Busy ?? false;
    public string TraceStatus => _trace?.Status ?? "";
    public string? TraceSummaryPath => _trace?.SummaryPath;

    public void StartInputTrace(string directory, int delayMs = 5000, int durationMs = 20000)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Running) throw new InvalidOperationException("Connect the virtual controller first");
        if (TraceBusy) throw new InvalidOperationException("An input recording is already running");
        if (delayMs is < 0 or > 10000 || durationMs is < 1 or > 30000) throw new ArgumentOutOfRangeException(nameof(durationMs));
        _trace = new InputTrace(directory, _config, delayMs, durationMs);
    }

    public InputState State { get; } = new();
    private volatile KbConfig _config = new KbConfig().Snapshot();
    public KbConfig Config
    {
        get => _config.Snapshot();
        set => _config = value.Snapshot();
    }
    public bool Running => _pad is not null;
    internal int ControllerSlot => _pad?.UserIndex ?? -1;

    /// <summary>True when the hooks registered for raw mouse input.</summary>
    public bool RawMouse => _hooks?.RawRegistered ?? false;
    public bool RawMotionActive => _rawMotionActive;
    public bool InputFailed => _hooks?.InputError is not null;
    public float FeedIntervalMs => _feedIntervalMs;
    public long FeedReportCount => Interlocked.Read(ref _reportCount);
    public double FeedMeanIntervalMs => Interlocked.Read(ref _reportElapsedTicks) * 1000d
        / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, FeedReportCount - 1);
    public double FeedMaxIntervalMs => Interlocked.Read(ref _reportMaxTicks) * 1000d
        / System.Diagnostics.Stopwatch.Frequency;

    /// <summary>Accepted raw mouse packets, including packets with no movement.</summary>
    public long RawFrames => _hooks?.RawFrames ?? 0;

    /// <summary>Resizes or resets per-layer state arrays when Config.Layers structure changes.</summary>
    private void EnsureLayerState(KbConfig config)
    {
        if (ReferenceEquals(State.LayerStateConfig, config)) return;
        int count = config.Layers.Count;
        var prevConfig = State.LayerStateConfig;
        bool reset = State.LayerToggle.Length != count || prevConfig is null;
        if (!reset && prevConfig is not null)
        {
            for (int i = 0; i < count; i++)
            {
                var a = prevConfig.Layers[i];
                var b = config.Layers[i];
                if (a.ImportId != b.ImportId || a.Toggle != b.Toggle || !string.Equals(a.Name, b.Name, StringComparison.Ordinal))
                {
                    reset = true;
                    break;
                }
            }
        }
        if (reset)
        {
            State.LayerToggle = new bool[count];
            State.LayerPrev = new bool[count];
        }
        State.LayerStateConfig = config;
    }

    /// <summary>Raised on the input thread; UI subscribers must marshal to their own thread.</summary>
    public event Action<bool>? EmulatingChanged;

    private static void DisablePowerThrottling()
    {
        try
        {
            nint process = KbNative.GetCurrentProcess();
            int size = Marshal.SizeOf<KbNative.PROCESS_POWER_THROTTLING_STATE>();
            var state = new KbNative.PROCESS_POWER_THROTTLING_STATE
            {
                Version = KbNative.PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = KbNative.PROCESS_POWER_THROTTLING_EXECUTION_SPEED | KbNative.PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION,
                StateMask = 0,
            };
            if (!KbNative.SetProcessInformation(process, KbNative.ProcessPowerThrottling, ref state, size))
            {
                state.ControlMask = KbNative.PROCESS_POWER_THROTTLING_EXECUTION_SPEED;
                KbNative.SetProcessInformation(process, KbNative.ProcessPowerThrottling, ref state, size);
            }
        }
        catch { }
    }

    // The hooks own their message loop; UI painting does not schedule input capture.
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_pad is not null) return;

        DisablePowerThrottling();

        _client = new ViGEmClient();
        _pad = _client.CreateXbox360Controller();
        _pad.Connect();

        _rawWake.Reset();
        _hooks = new KbHooks(() => _config, State, on => EmulatingChanged?.Invoke(on), _rawWake);
        try { _hooks.Install(); _timer = new FeedTimer(); }
        catch { _hooks.Dispose(); _hooks = null; _timer?.Dispose(); _timer = null;
            _pad.Disconnect(); _pad = null; _client.Dispose(); _client = null; throw; }

        lock (State.Lock) { State.Emulating = false; State.Dx = 0; State.Dy = 0; }

        _stopFeed.Reset();
        _reportCount = _reportElapsedTicks = _reportMaxTicks = 0;
        _run = true;
        _thread = new Thread(Feed) { IsBackground = true, Name = "KbFeed", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Feed()
    {
        using var mmcss = MmcssScope.Enter("Games");
        var pad = _pad!;
        long prev = System.Diagnostics.Stopwatch.GetTimestamp();
        long deadline = prev;
        long previousReport = 0;
        bool cursorLocked = false;
        nint lastLockedFg = 0;
        bool wokeEarly = false;
        bool padNeutral = false;

        while (_run)
        {
            if (ActiveVirtualSlot < 0)
            {
                try { ActiveVirtualSlot = pad.UserIndex; } catch { }
            }
            bool emu;
            lock (State.Lock) emu = State.Emulating;

            bool rawMotionActive = false;
            var motion = _hooks?.TakeDelta(out rawMotionActive) ?? default;
            long now = motion.Timestamp != 0 ? motion.Timestamp : System.Diagnostics.Stopwatch.GetTimestamp();
            float dtMs = Math.Max(0.001f, (now - prev) * 1000f / System.Diagnostics.Stopwatch.Frequency);
            prev = now;
            _feedIntervalMs = dtMs;
            _rawMotionActive = rawMotionActive;
            var delta = motion with { DtMs = dtMs };

            var config = _config;
            if (emu)
            {
                padNeutral = false;
                EnsureLayerState(config);
                KbMapping.Apply(pad, config, State, delta);
            }
            else
            {
                if (!padNeutral)
                {
                    KbMapping.Neutral(pad);
                    padNeutral = true;
                }
                KbMapping.ResetMotion(State);
                State.JumpConfig = null;
                State.ShiftId = 0;
                State.ActiveLayerIndex = -1;
                State.Passthrough = false;
                lock (State.Lock) { State.Dx = 0; State.Dy = 0; }
            }

            long reportTime = System.Diagnostics.Stopwatch.GetTimestamp();
            if (previousReport != 0)
            {
                long elapsed = reportTime - previousReport;
                Interlocked.Add(ref _reportElapsedTicks, elapsed);
                Interlocked.Exchange(ref _reportMaxTicks, Math.Max(_reportMaxTicks, elapsed));
            }
            previousReport = reportTime;
            Interlocked.Increment(ref _reportCount);
            _trace?.Observe(now, dtMs, emu, rawMotionActive, motion.HadMotion ?? (motion.Dx != 0 || motion.Dy != 0),
                RawFrames, motion.Dx, motion.Dy, State.StickRX, State.StickRY, State.MouseCurrentInputRatio,
                (reportTime-now)*1000f/System.Diagnostics.Stopwatch.Frequency,
                motion.RawGapMs, State.Motion.EffectiveWindowMs);

            // The cursor-coordinate fallback needs a free cursor; re-check ClipCursor in case Alt+Tab broke it.
            bool want = emu && !State.Passthrough && State.MouseDrivingStick && config.LockCursor && rawMotionActive;
            CursorLock.Maintain(want, ref cursorLocked, ref lastLockedFg, _hooks);

            long period = (long)(Math.Clamp(config.TickMs, 1, 100)
                * (System.Diagnostics.Stopwatch.Frequency / 1000d));
            long afterWork = System.Diagnostics.Stopwatch.GetTimestamp();
            if (wokeEarly)
            {
                deadline = afterWork + period;
            }
            else
            {
                deadline += period;
                if (deadline <= afterWork) deadline = afterWork + period;
            }
            WaitHandle? wake = emu ? _rawWake : null;
            if (!_timer!.WaitUntil(deadline, _stopFeed, wake, out wokeEarly)) break;
            if (wokeEarly)
            {
                long minInterval = Math.Min(period, (long)(0.8 * System.Diagnostics.Stopwatch.Frequency / 1000d));
                long earliest = prev + minInterval;
                if (earliest > System.Diagnostics.Stopwatch.GetTimestamp()
                    && !_timer!.WaitUntil(earliest, _stopFeed)) break;
            }
        }
        ActiveVirtualSlot = -1;
        if (cursorLocked) CursorLock.Set(false);
        _rawMotionActive = false;
        _feedIntervalMs = 0;
        KbMapping.Neutral(pad);
        KbMapping.ResetMotion(State);
    }

    public void Stop()
    {
        if (_disposed) return;
        _run = false;
        _stopFeed.Set();
        _thread?.Join();
        _thread = null;
        ActiveVirtualSlot = -1;
        _trace?.Finish(); _trace?.WaitForSave();
        _hooks?.Dispose(); _hooks = null;
        _timer?.Dispose(); _timer = null;
        _pad?.Disconnect(); _pad = null;
        _client?.Dispose(); _client = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _stopFeed.Dispose();
        _rawWake.Dispose();
        _disposed = true;
    }
}
