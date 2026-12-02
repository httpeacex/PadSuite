using System.Runtime.InteropServices;

namespace PadMap;

/// <summary>Keyboard / mouse synthesis via SendInput.</summary>
public static class InputSender
{
    private const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001, KEYEVENTF_KEYUP = 0x0002;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008, MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020, MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_XDOWN = 0x0080, MOUSEEVENTF_XUP = 0x0100;
    private const uint XBUTTON1 = 0x0001, XBUTTON2 = 0x0002;

    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public HARDWAREINPUT hi; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    private static bool IsExtended(int vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2D or 0x2E or // pgup pgdn end home arrows ins del
        0x5B or 0x5C or 0x5D or 0x90 or 0xA1 or 0xA3 or 0xA5;                            // win/apps/numlock/rshift/rctrl/ralt

    public static void Key(int vk, bool up)
    {
        uint flags = 0;
        if (up) flags |= KEYEVENTF_KEYUP;
        if (IsExtended(vk)) flags |= KEYEVENTF_EXTENDEDKEY;

        var inp = new INPUT[1];
        inp[0].type = INPUT_KEYBOARD;
        inp[0].u.ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)MapVirtualKey((uint)vk, 0), dwFlags = flags };
        SendInput(1, inp, Marshal.SizeOf<INPUT>());
    }

    /// <summary>button: 0=left,1=right,2=middle,3=X1,4=X2.</summary>
    public static void MouseButton(int button, bool up)
    {
        uint flag;
        switch (button)
        {
            case 0: flag = up ? MOUSEEVENTF_LEFTUP : MOUSEEVENTF_LEFTDOWN; break;
            case 1: flag = up ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_RIGHTDOWN; break;
            case 2: flag = up ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_MIDDLEDOWN; break;
            case 3: flag = up ? MOUSEEVENTF_XUP : MOUSEEVENTF_XDOWN; break;
            case 4: flag = up ? MOUSEEVENTF_XUP : MOUSEEVENTF_XDOWN; break;
            default: return;
        }

        var inp = new INPUT[1];
        inp[0].type = INPUT_MOUSE;
        inp[0].u.mi = new MOUSEINPUT
        {
            dwFlags = flag,
            mouseData = button switch { 3 => XBUTTON1, 4 => XBUTTON2, _ => 0 }
        };
        SendInput(1, inp, Marshal.SizeOf<INPUT>());
    }

    public static void MouseMove(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        var inp = new INPUT[1];
        inp[0].type = INPUT_MOUSE;
        inp[0].u.mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = MOUSEEVENTF_MOVE };
        SendInput(1, inp, Marshal.SizeOf<INPUT>());
    }
}
