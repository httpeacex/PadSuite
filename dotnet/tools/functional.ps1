# KbmPad functional smoke test.
# Starts the app, injects F12 (toggle ON) + W + SPACE, and reads the virtual
# Xbox 360 pad back through XInput to confirm the mapping reaches the pad.
# Injected input is accepted because the app is launched with --allow-injected.
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot '..\bin\Release\net8.0-windows\KbmPad.exe'

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class T {
    [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint n, INPUT[] p, int cb);
    [DllImport("xinput1_4.dll")] static extern int XInputGetState(int i, out XINPUT_STATE s);

    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }
    [StructLayout(LayoutKind.Explicit)] public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public HARDWAREINPUT hi; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Sequential)] public struct XINPUT_GAMEPAD { public ushort wButtons; public byte bLeftTrigger, bRightTrigger; public short sThumbLX, sThumbLY, sThumbRX, sThumbRY; }
    [StructLayout(LayoutKind.Sequential)] public struct XINPUT_STATE { public uint dwPacketNumber; public XINPUT_GAMEPAD Gamepad; }

    public static void Key(ushort vk, bool up) {
        var inp = new INPUT[1];
        inp[0].type = 1;
        inp[0].u.ki = new KEYBDINPUT { wVk = vk, dwFlags = (uint)(up ? 2 : 0) };
        if (SendInput(1, inp, Marshal.SizeOf(typeof(INPUT))) == 0) throw new Exception("SendInput failed: " + Marshal.GetLastWin32Error());
    }
    public static string[] ReadAll() {
        var res = new string[4];
        for (int i = 0; i < 4; i++) {
            if (XInputGetState(i, out var s) == 0)
                res[i] = string.Format("slot{0}: btn=0x{1:X4} LT={2} RT={3} LX={4} LY={5} RX={6} RY={7}",
                    i, s.Gamepad.wButtons, s.Gamepad.bLeftTrigger, s.Gamepad.bRightTrigger,
                    s.Gamepad.sThumbLX, s.Gamepad.sThumbLY, s.Gamepad.sThumbRX, s.Gamepad.sThumbRY);
            else res[i] = null;
        }
        return res;
    }
}
"@

$out = Join-Path $env:TEMP 'kbmpad_test_out.txt'
$p = Start-Process -FilePath $exe -ArgumentList '--allow-injected' -RedirectStandardOutput $out -PassThru
Start-Sleep -Milliseconds 1200
try {
    [T]::Key(0x7B, $false); [T]::Key(0x7B, $true)      # F12 -> emulation ON
    Start-Sleep -Milliseconds 150

    [T]::Key(0x57, $false)                              # hold W (left stick up)
    [T]::Key(0x20, $false)                              # hold SPACE (button A)
    Start-Sleep -Milliseconds 300

    "PAD STATE while W+SPACE held:"
    [T]::ReadAll() | Where-Object { $_ } | ForEach-Object { "  $_" }

    [T]::Key(0x57, $true); [T]::Key(0x20, $true)
    Start-Sleep -Milliseconds 200

    [T]::Key(0x7B, $false); [T]::Key(0x7B, $true)      # F12 -> emulation OFF
    Start-Sleep -Milliseconds 200
    "PAD STATE after release:"
    [T]::ReadAll() | Where-Object { $_ } | ForEach-Object { "  $_" }
}
finally {
    if (-not $p.HasExited) { $p.Kill() }
    "--- app stdout ---"; Get-Content $out
}
