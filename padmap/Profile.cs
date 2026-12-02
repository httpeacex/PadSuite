using System.Text.Json;
using System.Text.Json.Serialization;

namespace PadMap;

/// <summary>A gamepad control that can be remapped.</summary>
public enum Gp
{
    A, B, X, Y, LB, RB, LS, RS, Start, Back, Guide,
    DpadUp, DpadDown, DpadLeft, DpadRight,
    LT, RT,
    LUp, LDown, LLeft, LRight,
    RUp, RDown, RLeft, RRight
}

/// <summary>What a control emits.</summary>
public enum Act { None, Key, MouseBtn }

public sealed class Binding
{
    public Gp Input { get; set; }
    public Act Action { get; set; }
    public int Code { get; set; }   // VK for Key, button id (0..4) for MouseBtn

    public string Describe() => Action switch
    {
        Act.Key => "Key " + KeyName(Code),
        Act.MouseBtn => "Mouse " + (Code switch { 0 => "L", 1 => "R", 2 => "M", 3 => "X1", 4 => "X2", _ => "?" }),
        _ => "-"
    };

    private static string KeyName(int vk) => vk switch
    {
        0x20 => "Space", 0x0D => "Enter", 0x1B => "Esc", 0x09 => "Tab", 0x08 => "Backspace",
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
        0xA0 => "LShift", 0xA1 => "RShift", 0xA2 => "LCtrl", 0xA3 => "RCtrl", 0xA4 => "LAlt", 0xA5 => "RAlt",
        0x10 => "Shift", 0x11 => "Ctrl", 0x12 => "Alt",
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x70 + 1),
        _ => "0x" + vk.ToString("X2")
    };
}

public sealed class Profile
{
    public int Slot { get; set; } = -1;          // -1 = first connected
    public int TriggerThreshold { get; set; } = 30;
    public int StickDeadzone { get; set; } = 7849;

    public bool RightStickToMouse { get; set; } = true;
    public float RightStickSens { get; set; } = 12f;   // px per tick at full deflection
    public bool LeftStickToMouse { get; set; } = false;
    public float LeftStickSens { get; set; } = 12f;

    public List<Binding> Binds { get; set; } = new();

    public Binding? For(Gp g) => Binds.FirstOrDefault(b => b.Input == g);

    public void Set(Gp g, Act act, int code)
    {
        var b = For(g);
        if (b is null) { b = new Binding { Input = g }; Binds.Add(b); }
        b.Action = act;
        b.Code = code;
    }

    public void Clear(Gp g) => Binds.RemoveAll(b => b.Input == g);

    internal Profile Snapshot()
    {
        var copy = (Profile)MemberwiseClone();
        copy.Binds = Binds.Select(b => new Binding { Input = b.Input, Action = b.Action, Code = b.Code }).ToList();
        return copy;
    }

    private static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ToJson() => JsonSerializer.Serialize(this, Opts);
    public static Profile FromJson(string json) => JsonSerializer.Deserialize<Profile>(json, Opts) ?? Default();

    public void Save(string path) => File.WriteAllText(path, ToJson());
    public static Profile Load(string path) => File.Exists(path) ? FromJson(File.ReadAllText(path)) : Default();

    public static Profile Default()
    {
        var p = new Profile();
        p.Set(Gp.A, Act.Key, 0x20);   // Space
        p.Set(Gp.B, Act.Key, 0xA0);   // LShift
        p.Set(Gp.X, Act.Key, 0x52);   // R
        p.Set(Gp.Y, Act.Key, 0x46);   // F
        p.Set(Gp.LB, Act.Key, 0x51);  // Q
        p.Set(Gp.RB, Act.Key, 0x45);  // E
        p.Set(Gp.LT, Act.MouseBtn, 1); // right mouse
        p.Set(Gp.RT, Act.MouseBtn, 0); // left mouse
        p.Set(Gp.Start, Act.Key, 0x0D);
        p.Set(Gp.Back, Act.Key, 0x1B);
        p.Set(Gp.LUp, Act.Key, 0x57);    // W
        p.Set(Gp.LDown, Act.Key, 0x53);  // S
        p.Set(Gp.LLeft, Act.Key, 0x41);  // A
        p.Set(Gp.LRight, Act.Key, 0x44); // D
        return p;
    }
}
