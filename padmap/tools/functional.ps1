# PadMap functional test.
# Starts FeedPad (a virtual Xbox 360 pad holding A + left-stick-right), starts
# PadMap headless with a profile mapping A->F13 and LRight->F14, and checks via
# GetAsyncKeyState (i.e. the real OS key state) that the remapper actually emitted
# those keys through SendInput. Then removes the pad and checks the keys are released.
$ErrorActionPreference = 'Stop'

$root    = Join-Path $PSScriptRoot '..'
$padMap  = Join-Path $root 'bin\Release\net8.0-windows\PadMap.exe'
$feedPad = Join-Path $root '..\feedpad\bin\Release\net8.0-windows\FeedPad.exe'

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class Keys {
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    public static bool Down(int vk) => ((int)GetAsyncKeyState(vk) & 0x8000) != 0;
}
"@

$VK_F13 = 0x7C; $VK_F14 = 0x7D

$tmp     = Join-Path $env:TEMP 'padmap_test'
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$profile = Join-Path $tmp 'profile.json'
$log     = Join-Path $tmp 'padmap.log'

@'
{
  "Slot": -1,
  "TriggerThreshold": 30,
  "StickDeadzone": 7849,
  "RightStickToMouse": false,
  "LeftStickToMouse": false,
  "Binds": [
    { "Input": "A", "Action": "Key", "Code": 124 },
    { "Input": "LRight", "Action": "Key", "Code": 125 }
  ]
}
'@ | Set-Content -Encoding UTF8 $profile

$feed = Start-Process -FilePath $feedPad -PassThru
Start-Sleep -Milliseconds 1200

$map = Start-Process -FilePath $padMap -ArgumentList @('--headless', '--profile', $profile, '--log', $log) -PassThru
Start-Sleep -Milliseconds 1800

"F13 (A -> key)      down while A held      : $([Keys]::Down($VK_F13))"
"F14 (LRight -> key) down while LRight held  : $([Keys]::Down($VK_F14))"

"--- padmap log (last 4) ---"
if (Test-Path $log) { Get-Content $log -Tail 4 }

# Unplug the virtual pad: the engine must release held keys.
$feed.Kill(); Start-Sleep -Milliseconds 700
"after unplug, F13 down : $([Keys]::Down($VK_F13))"
"after unplug, F14 down : $([Keys]::Down($VK_F14))"

if (-not $map.HasExited) { $map.Kill() }
if (-not $feed.HasExited) { $feed.Kill() }
