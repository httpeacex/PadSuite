# PadSuite input timing correction

Correct the keyboard/mouse feeder's timing and quantized mouse velocity. Preserve config.ini, profile.json, ADS, key/button mappings, and the pad-to-key engine.

Use a Windows high-resolution waitable timer, Stopwatch timestamps, and deadline scheduling that skips missed deadlines rather than submitting catch-up bursts. Stop must interrupt a wait before controller disposal.

Evaluate velocity on every feeder interval including zero-count intervals, using a displacement window of max(40 ms, twice the observed inter-motion gap), capped at 250 ms and the configured time-normalized smoothing. Preserve a separate received-motion flag through raw/cursor accumulation so opposite packets are activity even if their sum is zero. Button-only/zero raw packets are not activity.

Quantization requires an observation interval: center after at least max(neutral_ms, 40 ms, twice the observed inter-motion gap), bounded at 250 ms. The first isolated count has no known future interval; extremely slow motion remains ambiguous until the gap has been observed. Reset all estimator history on disabling emulation or mouse aiming.

Tests: 200 counts/s integer 1000 Hz packets, irregular feeder intervals, 50 counts/s with neutral_ms=12, stop, reversal, canceled motion, zero packets, reset; timer cadence and cancellation. Run existing hardware selftest, publish and verify hashes before replacing the root executable with a rollback copy.
