using System.Runtime.InteropServices;

namespace PadSuite;

/// <summary>XInput reads, one physical gamepad.</summary>
public static class XInput
{
    public const ushort DPAD_UP = 0x0001, DPAD_DOWN = 0x0002, DPAD_LEFT = 0x0004, DPAD_RIGHT = 0x0008;
    public const ushort START = 0x0010, BACK = 0x0020, LEFT_THUMB = 0x0040, RIGHT_THUMB = 0x0080;
    public const ushort LEFT_SHOULDER = 0x0100, RIGHT_SHOULDER = 0x0200, GUIDE = 0x0400;
    public const ushort A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger, bRightTrigger;
        public short sThumbLX, sThumbLY, sThumbRX, sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [DllImport("xinput1_4.dll")]
    private static extern int XInputGetState(int dwUserIndex, out XINPUT_STATE pState);

    [DllImport("xinput1_4.dll", EntryPoint = "#100")]
    private static extern int XInputGetStateEx(int dwUserIndex, out XINPUT_STATE pState);

    private static volatile bool _useBasicGetState;

    public static bool Get(int slot, out XINPUT_STATE state)
    {
        if (!_useBasicGetState)
        {
            try { return XInputGetStateEx(slot, out state) == 0; }
            catch (EntryPointNotFoundException) { _useBasicGetState = true; }
        }
        return XInputGetState(slot, out state) == 0;
    }

    public static int FirstConnected(int skipSlot = -1) => FirstConnected(out _, skipSlot);

    public static int FirstConnected(out XINPUT_STATE state, int skipSlot = -1)
    {
        for (int i = 0; i < 4; i++)
            if (i != skipSlot && Get(i, out state)) return i;
        state = default;
        return -1;
    }
}
