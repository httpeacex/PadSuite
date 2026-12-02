# PadSuite Input Timing Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Correct report pacing and quantized mouse velocity while preserving user configuration.

**Architecture:** Integrate displacement on the Stopwatch feeder timeline, with an adaptive trailing window and independent activity metadata. Schedule reports with a cancelable Windows high-resolution waitable timer and skip missed deadlines.

**Tech Stack:** C# / .NET8 Windows, Win32, ViGEm.

**Spec:** docs/superpowers/specs/2026-11-10-input-timing.md

## Global Constraints

- Preserve config.ini, profile.json, ADS and button mappings; no sensitivity retuning.
- Window=max(40ms, twice learned inter-motion gap), capped250ms; timeout=max(neutral_ms, window), capped250ms.
- No Git metadata exists; keep backups and verification logs instead of commits/worktrees.
- Execute inline as requested through published EXE verification.

## Review Focus

- Irregular ticks preserve integer-count gain.
- Sparse20/60ms gaps retain movement including Smooth=1.
- Opposite packets remain activity; empty/button packets do not.
- Scheduler50ms stalls skip catch-up bursts.
- Stop wakes waits and joins before pad disposal.

### Task1: Motion estimation

Files: suite/MouseVelocity.cs, suite/KbToPad.cs, tests/PadSuite.InputTests/*.
Interfaces: MouseDelta(Dx,Dy,DtMs,Timestamp,HadMotion); MouseVelocity.Update(long,long,float,bool,KbConfig), Reset(), X/Y and IdleMs.

- [x] Write quantized200pps and sparse50pps mapper regressions; run dotnet run --project tests/PadSuite.InputTests -c Release. Old code failed at150.60..239.49pps and sparse movement.
- [x] Implement per-tick time-weighted window including zeros, independent raw/cursor activity and adaptive idle timeout.
- [x] Verify irregular time mean, stop, reversal, zero-net activity, axis independence and reset. Update old curve tests to use settled stimulus.

### Task2: Timer and lifecycle

Files: suite/FeedTimer.cs, suite/KbToPad.cs, suite/KeysToGamepadTab.cs, tests/PadSuite.InputTests/Program.cs.
Interfaces: FeedTimer.WaitUntil(long,WaitHandle?) returns bool, IDisposable. KbEngine exposes actual report count/mean/max and drain interval.

- [x] Old feeder cadence selftest fails; add4ms cadence and cancellation regressions.
- [x] Implement high-resolution waitable timer and QPC deadlines; skip late periods; cancel and join on Stop.
- [x] Run actual background feeder and actual50ms State.Lock stall regression. No catch-up burst.

### Task3: Verification and delivery

Files: README.md, PadSuite.exe/PadSuite.pdb, artifacts/input-fix/*.

- [x] Independent review; fix important sparse60ms/Smooth1 bug via RED/GREEN test. Adaptive observation window replaces fixed window for rare counts.
- [x] Run full selftest and UI-test; source build0 warnings/errors; selftest OK and UI-test OK.
- [x] Publish framework-dependent single-file win-x64 EXE into artifacts/input-fix/publish.
- [x] Validate published artifact, back up and replace stopped root EXE/PDB, verify output and original config/profile hashes.

## Execution ledger and rulings

- Task1/2: regression runner11/11 PASS. Latest actual background run501 reports/2s, mean4.001ms, max5.494ms; an earlier run had21.05ms scheduler outlier.
- Final review Important sparse-gap bug fixed: learned60ms gaps with Smooth1 now maintain16.67pps rather than alternating25/0; RED/GREEN evidence in session.
- Review deadline-test gap treated as required verification: actual50ms feeder lock stall now exercised, PASS.
- Ruling: no Git repository; source/binary rollback artifacts substitute for commits. Cost: no commit history for this change.
- Ruling: the first extremely slow gap is unknown until another count; document40ms baseline and adaptive learned latency. Cost: first ultra-slow movement may still pulse.
- Earlier pad-to-key A/F13 and LRight/F14 checks intermittently failed including baseline; latest full run passed. Added failure diagnostics, no production pad-to-key edit.
- Hardware mouse delivery and CoD deadzone/game feel remain unmeasured. No claim of perfect Windows scheduling or game calibration.
- Published validation and final hashes: artifacts/input-fix/ledger.md.

- Task3 artifact validation complete: root EXE/PDB replaced with rollback saved, executable SHA256 equals published build, config/profile hashes unchanged. Published selftest and UI-test passed. Root recheck reproduces the known intermittent pad-to-key F13/F14 failure; all root mouse/layer/timer checks pass. This legacy failure is reported, not counted as a green whole-suite result.
- User follow-up layer verification:16/16 regressions PASS, including current ADS and4 extra layer scenarios. No production layer-mapping edits.
