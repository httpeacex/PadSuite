using System.Runtime.InteropServices;
using System.Text;

namespace KbmPad;

public enum Target
{
    None, A, B, X, Y, LB, RB, LT, RT, LS, RS, Start, Back, Guide, Up, Down, Left, Right
}

public readonly record struct Bind(Target Target, int Source);

public sealed class Config
{
    public int TickMs = 4;
    public int ToggleKey = VK.F12;
    public int StopKey = VK.F11;

    public int LUp = 'W', LDown = 'S', LLeft = 'A', LRight = 'D';
    public int RUp = 0, RDown = 0, RLeft = 0, RRight = 0;
    public int LeftDeadzone = 0;   // %
    public int WalkKey = 0;

    public bool MouseEnabled = true;
    public int MouseAimKey = Src.MouseR;   // Src.None = always
    public float SensX = 1.0f, SensY = 1.0f;
    public float Curve = 1.0f;
    public float Smooth = 1.0f;
    public int MouseRangePx = 20;
    public int MouseDeadzonePx = 0;

    public List<Bind> Binds = new();

    // Accept synthetic (SendInput) keystrokes too. Needed for tests and for
    // setups where a keyboard driver/macro tool injects the input.
    public bool AllowInjected = false;

    public bool[] Consumed = new bool[256];
    public bool[] MouseConsumed = new bool[5];
}

// Input-source sentinels. >= 0x1001 is a mouse button.
public static class Src
{
    public const int None = 0;
    public const int MouseL = 0x1001;
    public const int MouseR = 0x1002;
    public const int MouseM = 0x1003;
    public const int MouseX1 = 0x1004;
    public const int MouseX2 = 0x1005;

    public static bool IsMouse(int s) => s >= MouseL && s <= MouseX2;
    public static int MouseIndex(int s) => s - MouseL;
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

public static class ConfigLoader
{
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
    private static extern uint GetPrivateProfileStringA(string section, string key, string def,
        byte[] ret, uint size, string file);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
    private static extern uint GetPrivateProfileSectionA(string section, byte[] ret, uint size, string file);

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
        if (int.TryParse(s, out int rawvk) && rawvk >= 0 && rawvk < 256) return rawvk;
        throw new Exception("unknown key name: " + raw);
    }

    public static Target ParseTarget(string raw)
    {
        string s = (raw ?? "").Trim();
        if (Targets.TryGetValue(s, out Target t)) return t;
        throw new Exception("unknown target: " + raw);
    }

    // The Win32 profile API keeps inline "; comment" text as part of the value,
    // so strip it here (a token never contains ';').
    private static string StripComment(string v)
    {
        int i = v.IndexOf(';');
        return (i < 0 ? v : v[..i]).Trim();
    }

    private static string Str(string section, string key, string def, string file)
    {
        var buf = new byte[256];
        uint n = GetPrivateProfileStringA(section, key, def, buf, (uint)buf.Length, file);
        return StripComment(Encoding.ASCII.GetString(buf, 0, (int)n));
    }

    private static int ReadKey(string section, string key, string def, string file) => ParseKey(Str(section, key, def, file));

    private static float ReadFloat(string section, string key, float def, string file)
        => float.TryParse(Str(section, key, def.ToString(System.Globalization.CultureInfo.InvariantCulture), file),
                          System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;

    private static int ReadInt(string section, string key, int def, string file)
        => int.TryParse(Str(section, key, def.ToString(), file), out var v) ? v : def;

    public static Config Load(string path)
    {
        var c = new Config();
        bool hasFile = File.Exists(path);

        c.TickMs = ReadInt("general", "tick_ms", c.TickMs, path);
        c.ToggleKey = ReadKey("general", "toggle_key", "F12", path);
        c.StopKey = ReadKey("general", "stop_key", "F11", path);

        c.LUp = ReadKey("stick_left", "up", "W", path);
        c.LDown = ReadKey("stick_left", "down", "S", path);
        c.LLeft = ReadKey("stick_left", "left", "A", path);
        c.LRight = ReadKey("stick_left", "right", "D", path);
        c.LeftDeadzone = ReadInt("stick_left", "deadzone", 0, path);
        c.WalkKey = ReadKey("stick_left", "walk_key", "", path);

        c.RUp = ReadKey("stick_right", "up", "", path);
        c.RDown = ReadKey("stick_right", "down", "", path);
        c.RLeft = ReadKey("stick_right", "left", "", path);
        c.RRight = ReadKey("stick_right", "right", "", path);

        c.MouseEnabled = ReadInt("stick_right", "mouse", 1, path) != 0;
        c.MouseAimKey = ReadKey("stick_right", "aim_key", "RMB", path);
        c.SensX = ReadFloat("stick_right", "sens_x", 1.0f, path);
        c.SensY = ReadFloat("stick_right", "sens_y", 1.0f, path);
        c.Curve = ReadFloat("stick_right", "curve", 1.0f, path);
        c.Smooth = ReadFloat("stick_right", "smooth", 1.0f, path);
        c.MouseRangePx = ReadInt("stick_right", "range_px", 20, path);
        c.MouseDeadzonePx = ReadInt("stick_right", "deadzone_px", 0, path);

        // [buttons]  target = source
        if (hasFile)
        {
            var sect = new byte[8192];
            uint n = GetPrivateProfileSectionA("buttons", sect, (uint)sect.Length, path);
            if (n > 0)
            {
                string all = Encoding.ASCII.GetString(sect, 0, (int)n);
                foreach (string line in all.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string tgt = line[..eq].Trim();
                    string src = StripComment(line[(eq + 1)..]);
                    if (src.Length == 0) continue;
                    var b = new Bind(ParseTarget(tgt), ParseKey(src));
                    if (b.Source != Src.None) c.Binds.Add(b);
                }
            }
        }

        if (c.Binds.Count == 0)
            DefaultBinds(c);

        MarkConsumed(c);
        return c;
    }

    private static void DefaultBinds(Config c)
    {
        void Add(string t, string s) => c.Binds.Add(new Bind(ParseTarget(t), ParseKey(s)));
        Add("A", "SPACE"); Add("B", "LSHIFT"); Add("X", "R"); Add("Y", "F");
        Add("LB", "Q"); Add("RB", "E"); Add("LT", "MMB"); Add("RT", "LMB");
        Add("LS", "V"); Add("RS", "B");
        Add("START", "ENTER"); Add("BACK", "BACKSPACE");
        Add("UP", "UP"); Add("DOWN", "DOWN"); Add("LEFT", "LEFT"); Add("RIGHT", "RIGHT");
    }

    private static void MarkConsumed(Config c)
    {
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

        Mark(c.ToggleKey); Mark(c.StopKey);
        Mark(c.LUp); Mark(c.LDown); Mark(c.LLeft); Mark(c.LRight);
        Mark(c.RUp); Mark(c.RDown); Mark(c.RLeft); Mark(c.RRight);
        Mark(c.WalkKey); Mark(c.MouseAimKey);
        foreach (var b in c.Binds) Mark(b.Source);
    }
}
