<div align="center">

# PadSuite

**Bidirectional Gamepad ⇄ Keyboard & Mouse Remapper for Windows**

[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-18181D?style=flat-square&logo=windows&logoColor=F43F5E)](https://github.com/httpeacex/PadSuite)
[![Runtime](https://img.shields.io/badge/.NET-8.0-18181D?style=flat-square&logo=dotnet&logoColor=F43F5E)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![Driver](https://img.shields.io/badge/Driver-ViGEmBus-18181D?style=flat-square&logoColor=F43F5E)](https://github.com/nefarius/ViGEmBus)
[![UI](https://img.shields.io/badge/UI-Native%20WinForms%20GDI+-E11D48?style=flat-square)](https://github.com/httpeacex/PadSuite)

High-frequency Raw Input mouse-to-stick engine, virtual Xbox 360 output via ViGEmBus, shift layers, reWASD preset import, and a native carbon-crimson 3D console UI with zero web/Electron overhead.

<br/>

![PadSuite Main Console](docs/screenshots/overview.png)

</div>

---

## Highlights

- **Two-Way Remapping in One App**
  - **Mouse & Keyboard → Virtual Xbox 360 (`ViGEmBus`)**: Raw Input (`RIDEV_INPUTSINK`) relative mouse motion, low-latency waitable timer feeder (up to 500–1000 Hz), global hooks on a dedicated STA thread, and automatic cursor-delta fallback.
  - **Physical Gamepad → Keyboard & Mouse (`XInput` → `SendInput`)**: bind any button, D-pad, trigger threshold, or stick axis to keys/mouse buttons, plus analog left/right stick mouse emulation.
- **Precision Mouse-to-Stick Pipeline**
  - **7-Point Custom Response Curve** with monotone **PCHIP spline** smoothing and one-click inverse presets (`Linear`, `Standard⁻¹`, `Dynamic⁻¹`, `Precise`).
  - **Anti-Deadzone Compensation**: `Radial`, `Axial`, and `Hybrid` shapes with independent X/Y start offsets, soft ramp-in, and post-curve Y/X game ratio.
  - **Adaptive Filtering**: configurable trailing velocity window (`8–250 ms`), **One Euro Filter**, finite transition smoothing, bounded flick carry, and cadence memory for 2.4 GHz / batched mice.
- **Shift Layers & `.rewasd` Import**
  - Hold or toggle shift layers (`config.ini` `[layer.<name>]`) with per-layer bindings, cleared keys, sensitivity/curve overrides, smooth layer transitions, and smart LMB vertical recoil offset.
  - One-click import of `.rewasd` (`schemaVersion 3`) presets across both directions, including shift layers and mouse curves.
- **Native 3D Carbon-Crimson UI**
  - Owner-drawn WinForms GDI+ with Windows 11 DWM dark chrome, dark native scrollbars, interactive 3D controller surfaces (click any button to bind), rotary encoders, live stick radar, and a dual-mode response/telemetry area chart.

---

## Interface Gallery

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/gamepad-to-keys.png" alt="Gamepad to Keys" />
      <p align="center"><b>Gamepad → Keys</b> · Interactive 3D diagram, live XInput highlights & analog telemetry strip</p>
    </td>
    <td width="50%">
      <img src="docs/screenshots/curve.png" alt="Response Curve & Deadzone" />
      <p align="center"><b>Curves & Deadzone</b> · 7-point PCHIP curve, Radial/Axial/Hybrid compensation & live preview</p>
    </td>
  </tr>
  <tr>
    <td colspan="2">
      <img src="docs/screenshots/layers.png" alt="Shift Layers & Bindings" />
      <p align="center"><b>Shift Layers & Bindings</b> · Multi-source keybinds, hold/toggle activation, per-layer sens & recoil</p>
    </td>
  </tr>
</table>

---

## Requirements

- **Windows 10 / 11 (x64)**
- **[.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)** (or .NET 8 SDK to build from source)
- **[ViGEmBus Driver](https://github.com/nefarius/ViGEmBus/releases)** (required for *Mouse → Gamepad* virtual Xbox 360 emulation)

---

## Build & Run

```powershell
# Build Release
dotnet build suite\PadSuite.csproj -c Release

# Publish single-file executable into repo root
dotnet publish suite\PadSuite.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .

# Run
.\PadSuite.exe
```

### Verification & Tests

```powershell
# Full input pipeline regression suite (cadence, One Euro, PCHIP, layers, flicks, PadEngine)
dotnet run --project tests\PadSuite.InputTests\PadSuite.InputTests.csproj -c Release

# Automated UI paint, hit-testing, capture & layout checks
.\PadSuite.exe --ui-test --log ui.log --shot shot

# Replay a recorded 20s diagnostic trace offline without creating a virtual pad
dotnet run --project tests\PadSuite.InputTests -c Release -- --replay diagnostics\input-latest.json replay.csv
```

---

## Repository Layout

| Path | Description |
| :--- | :--- |
| `suite/` | Main **PadSuite** .NET 8 WinForms app (engines, hooks, reWASD importer, custom GDI+ UI, embedded 3D controller asset) |
| `tests/PadSuite.InputTests/` | Automated regression suite & offline trace replay CLI |
| `docs/` | Input timing review, design specs, and UI screenshots |
| `padmap/`, `dotnet/`, `feedpad/`, `src/` | Earlier standalone prototypes and virtual pad test helper |
| `config.ini` / `profile.json` | Default profiles for *Keys → Gamepad* and *Gamepad → Keys* |
