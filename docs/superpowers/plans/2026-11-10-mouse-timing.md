> Superseded by 2026-11-10-input-timing.md (sparse movement and adaptive-window verification).

# Mouse timing and count estimation implementation plan

> **For agentic workers:** Use executing-plans; isolated timer and estimator files may be implemented in parallel. Follow RED/GREEN checks before integrating.

**Goal:** Remove scheduling stalls and count-timing-dependent gain without changing ADS or button mappings.

**Architecture:** Use a native high-resolution waitable timer and QPC deadlines. Drain mouse counts with a QPC timestamp and an explicit motion-presence flag. Estimate velocity from a bounded 24 ms observation window including empty bins, then apply the existing elapsed-time smoothing and separate idle timeout.

**Tech stack:** .NET 8, WinForms, Win32, existing ViGEm binding; no new dependencies.

**Spec:** User-approved fixes in this conversation: accurate feeder timing, uniform time-based velocity estimation, distinguish zero net movement from no observed motion.

## Global constraints
- Preserve config.ini mappings, ADS activation, curve and sensitivity values.
- No busy spinning or realtime thread priority.
- Release native resources and any fallback timer-resolution request.
- Hardware timestamps cannot be recovered from RAWMOUSE; expose acquisition boundary times honestly.

## Review focus
- First motion after a pause must not inherit a stale interval or invent a speed spike.
- Quantized 1,1,0 and 1,1,1,1,0 patterns must preserve average gain.
- X estimation must not depend on simultaneous Y movement.
- Cancelled net displacement must age the estimator, not hold stale velocity.
- Idle timeout, aim-gate resets and engine stop must clear estimator state.

## Task 1: Timing
Files: suite/FeedTimer.cs, suite/KbToPad.cs, suite/Program.cs.
Interface: FeedTimer.WaitUntil(long qpcDeadline), IDisposable; MouseDelta.Timestamp and HadMotion.
- [ ] Record current Thread.Sleep(4) timing and add monotonic acquisition-boundary regression.
- [ ] Implement high-resolution waitable timer; supported fallback must restore timeBeginPeriod.
- [ ] Compute dt from consecutive QPC drain boundaries; wait to deadlines rather than sleeping after work.
- [ ] Add measured feeder interval to live diagnostics and verify stop/resource cleanup.

## Task 2: Estimation
Files: suite/MouseVelocityWindow.cs, suite/KbToPad.cs, suite/Program.cs.
Interface: MouseVelocityWindow.Update(double dx, double dy, float dtMs) returns (float X, float Y); Reset().
- [ ] Add failing actual-mapper regressions for quantized patterns, zero intervals, independent axes and startup.
- [ ] Implement fixed 24 ms displacement window with proportional trimming of the oldest interval and implicit zero startup history.
- [ ] Apply existing smoothing on every elapsed observation; keep physical-motion idle policy separate.
- [ ] Reset window alongside derived velocity; adapt curve tests to settled input, keeping their numerical expectations.
- [ ] Run full --selftest and --ui-test, then replay irregular traces and report remaining limits.

## Delivery
- [ ] Publish root PadSuite.exe and document actual timing/window behavior in README.md.
- [ ] Fresh review; no claim of native-mouse equivalence or measured CoD deadzone.
- [ ] Keep sensitivity calibration separate from this algorithm correction.

No git commits/worktree: this workspace is not a git repository.
