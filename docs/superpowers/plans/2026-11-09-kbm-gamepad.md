# KbmPad — keyboard+mouse → virtual Xbox 360 pad. Implementation Plan

> **Status:** the design below was implemented twice — native C++ in `src/` (not compiled
> here: no C++ toolchain) and the verified .NET 8 build in `dotnet/` (built + run on this
> machine, ViGEmBus driver live). The task list describes the design; both trees follow it.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** A native Windows console app that turns keyboard + mouse into a ViGEmBus virtual Xbox 360 controller, with no physical gamepad and no writes to any game's memory.

**Architecture:** One process. Main thread installs `WH_KEYBOARD_LL` / `WH_MOUSE_LL` hooks and pumps messages. A worker thread runs a `tickMs` loop that reads the hook-maintained `InputState`, builds an `XUSB_REPORT`, and feeds it to the pad via `vigem_target_x360_update`. Config is read from `config.ini` with the Win32 profile API (no INI dependency). Emulation starts OFF and is toggled with a hotkey.

**Tech Stack:** C++17, CMake, MSVC, ViGEmClient (C SDK) + ViGEmBus driver, Win32 low-level hooks.

**Spec:** `docs/superpowers/plans/2026-11-09-kbm-gamepad.md` (this file; single-system project).

## Global Constraints

- Target: Windows 10/11 x64. Compiler: MSVC (VS 2019/2022).
- Dependency: ViGEmBus driver installed; ViGEmClient SDK placed in `deps/ViGEmClient`.
- C++17. No third-party libraries beyond ViGEmClient. INI via `GetPrivateProfileStringA`/`GetPrivateProfileSectionA`.
- No writes to any game process memory. Output is a virtual HID device only.
- Emulation is OFF at start; toggled by `toggle_key` (default F12); `stop_key` (default F11) exits.
- Every input used as a source is swallowed while emulating, so the game sees only the pad.

## Review Focus

- Keys held across an emulation toggle (down while ON, released while OFF) must not stick — `InputState.key[]` is updated on every event regardless of the toggle.
- Aim key / right-stick gating: mouse deltas must reset when aiming is inactive so the stick does not drift on the next aim.
- Mouse deltas when the cursor is clamped at a screen edge under-report travel; documented limit, Raw Input is the upgrade.
- Unknown key/target token in `config.ini` must fail loudly (throw) rather than silently drop a bind.
- Missing `config.ini` must fall back to built-in defaults, not crash.

---

### Task 1: ViGEm RAII wrapper

**Files:** Create `src/vigem.hpp`

**Interfaces — Produces:**
- `class VirtualX360Pad` — ctor `()`, dtor removing target+client, `void Submit(const XUSB_REPORT&)`; non-copyable.

- [ ] **Step 1:** Implement ctor: `vigem_alloc` → `vigem_connect` → `vigem_target_x360_alloc` → `vigem_target_add`, throwing `std::runtime_error` with hex code on any `!VIGEM_SUCCESS`.
- [ ] **Step 2:** Dtor: `vigem_target_remove` + `vigem_target_free`, then `vigem_disconnect` + `vigem_free`. `Submit` calls `vigem_target_x360_update`.
- [ ] **Step 3:** Delete copy ctor/assign.

### Task 2: Config (INI + key/target parsing)

**Files:** Create `src/config.hpp`, `src/config.cpp`

**Interfaces — Produces:**
- `struct Config` (fields below), `struct Bind{Target;int source;}`.
- `int ParseKeyName(const std::string&)`, `Target ParseTarget(const std::string&)`.
- `Config LoadConfig(const std::string& path)` — never throws on missing file; throws on unknown token.

- [ ] **Step 1:** Define `SRC_MOUSE_*` sentinels (0x1001..0x1005), `IsMouseSource`, `MouseIndex`.
- [ ] **Step 2:** `ParseKeyName`: single A-Z/0-9, F1–F24, named map (arrows, modifiers, SPACE/ENTER/ESC/…), LMB/RMB/MMB/X1/X2.
- [ ] **Step 3:** `ParseTarget`: A B X Y LB RB LT RT LS RS START BACK GUIDE UP DOWN LEFT RIGHT (+L3/R3, DPAD_ aliases).
- [ ] **Step 4:** `LoadConfig`: `[general]`, `[stick_left]`, `[stick_right]` via `GetPrivateProfileStringA`; `[buttons]` via `GetPrivateProfileSectionA` (defaults if section absent).
- [ ] **Step 5:** Compute `consumed[256]` (keyboard) and `mouseConsumed[5]` from all sources.

### Task 3: Input hooks + shared state

**Files:** Create `src/input.hpp`, `src/input.cpp`

**Interfaces — Produces:**
- `struct InputState{ atomic<bool> emulating, quit; atomic<bool> key[256]; atomic<bool> mouse[5]; atomic<long> dx,dy; float stickRX,stickRY; }`
- `void InstallHooks(Config*, InputState*, DWORD)`, `void RemoveHooks()`.

- [ ] **Step 1:** `KbProc`: toggle/stop keys; update `key[vk]` on every event; swallow `consumed[vk]` while emulating.
- [ ] **Step 2:** `MsProc`: accumulate `dx/dy` from `MSLLHOOKSTRUCT.pt` deltas; set `mouse[idx]`; swallow mapped buttons while emulating.
- [ ] **Step 3:** `InstallHooks` returns error via `exit(3)` if `SetWindowsHookExA` fails (WH_KEYBOARD_LL / WH_MOUSE_LL, global).

### Task 4: Mapping (state → XUSB_REPORT)

**Files:** Create `src/mapping.hpp`, `src/mapping.cpp`

**Interfaces — Consumes:** `Config`, `InputState`. **Produces:** `XUSB_REPORT BuildReport(const Config&, InputState&)`.

- [ ] **Step 1:** Left stick from 4 keys, normalize diagonals, deadzone (%), `walk_key` = ×0.5.
- [ ] **Step 2:** Right stick from mouse deltas (gated by aim key), `sens/range/curve`, screen-Y inverted, lerp smoothing; reset deltas when inactive.
- [ ] **Step 3:** Bind table → buttons/triggers/dpad bits.

### Task 5: Wiring + entry point

**Files:** Create `src/main.cpp`, `CMakeLists.txt`, `config.ini`, `README.md`

**Interfaces — Consumes:** all above.

- [ ] **Step 1:** Resolve config path (argv[1] or exe dir), `LoadConfig`, construct `VirtualX360Pad`.
- [ ] **Step 2:** `InstallHooks`; spawn feeder thread (neutral report while OFF; `BuildReport` while ON; `Sleep(tickMs)`; `PostThreadMessage(WM_QUIT)` on exit).
- [ ] **Step 3:** Message loop; on WM_QUIT set `quit`, join, `RemoveHooks`.
- [ ] **Step 4:** CMake: `find_path`/`find_library` for ViGEm, link `setupapi`, copy `ViGEmClient.dll` post-build.
- [ ] **Step 5:** `config.ini` matching built-in defaults; README with build/run/usage/limits.
