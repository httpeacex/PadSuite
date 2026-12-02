namespace PadSuite;

/// <summary>Time-weighted displacement, including empty observations and zero startup history.</summary>
public sealed class MouseVelocity
{
    internal const string AlgorithmRevision = "cadence-v7-reversal-norm";
    private const double MaximumWindowMs = 250;
    private struct Sample { public double Ms, X, Y; }
    private Sample[] _samples = new Sample[64];
    private int _sampleHead, _sampleCount;
    private double _duration, _idle, _gap, _observedGap, _previousGap, _penultimateGap;
    private bool _seenMotion;
    private bool _previousWasTiny;
    private int _shortCorrections;
    private double _predictionX, _predictionY;
    private double _deliveryGap;
    private bool _bootstrap;
    private bool _singlePacketBootstrap;
    private double _revAgeX = MaximumWindowMs, _revAgeY = MaximumWindowMs;
    private float _lastSensX, _lastSensY;
    private double _oeErrX, _oeErrY, _oeVelX, _oeVelY, _oeGapMs, _oePrevGapMs, _oeJitterGapMs;
    private int _oeFastPackets, _oeCleanFast;
    private long _oePrevDx, _oePrevDy;
    private bool _wasOneEuro;
    public float X { get; private set; }
    public float Y { get; private set; }
    public float IdleMs => (float)_idle;
    public float EffectiveWindowMs { get; private set; }

    private ref Sample SampleAt(int index) => ref _samples[(_sampleHead + index) % _samples.Length];

    private void AddSample(double ms, double x, double y)
    {
        if (_sampleCount == _samples.Length)
        {
            var larger = new Sample[_samples.Length * 2];
            for (int i = 0; i < _sampleCount; i++)
                larger[i] = _samples[(_sampleHead + i) % _samples.Length];
            _samples = larger;
            _sampleHead = 0;
        }
        _samples[(_sampleHead + _sampleCount++) % _samples.Length] = new Sample { Ms = ms, X = x, Y = y };
    }

    private void RemoveFirstSample()
    {
        if (_sampleCount == 0) return;
        _sampleHead = (_sampleHead + 1) % _samples.Length;
        _sampleCount--;
    }

    private void RemoveLastSample()
    {
        if (_sampleCount > 0) _sampleCount--;
    }

    private void ClearSamples()
    {
        _sampleHead = _sampleCount = 0;
    }

    public void Update(long dx, long dy, float dtMs, bool motionReceived, KbConfig config,
        float? smooth = null, float? sensX = null, float? sensY = null, float rawGapMs = 0f)
    {
        if (_wasOneEuro != config.OneEuroFilter)
        {
            Reset();
            _wasOneEuro = config.OneEuroFilter;
        }

        float sx = sensX ?? config.SensX;
        float sy = sensY ?? config.SensY;
        if (_lastSensX > 0 && sx != _lastSensX) X *= sx / _lastSensX;
        if (_lastSensY > 0 && sy != _lastSensY) Y *= sy / _lastSensY;
        _lastSensX = sx;
        _lastSensY = sy;

        if (config.OneEuroFilter)
        {
            UpdateOneEuro(dx, dy, dtMs, motionReceived, config, smooth, sx, sy, rawGapMs);
            return;
        }

        double dt = float.IsFinite(dtMs) && dtMs > 0 ? dtMs : 4;
        double minimumWindowMs = Math.Clamp(config.MouseVelocityWindowMs, 8, 250);
        double packetSpanMs = dt;
        _gap += dt;
        if (motionReceived)
        {
            // A gap outside the current window only counts as slow motion if it repeats.
            double previousWindow = Math.Clamp(2 * _observedGap, minimumWindowMs, MaximumWindowMs);
            // A device may deliver a main packet followed by a tiny correction. Recognize
            // the repeating long/short cadence instead of treating each long gap as a stop.
            bool repeatingGap = (_previousGap > 0 && Math.Abs(_gap - _previousGap) <= dt)
                || (_penultimateGap > 0 && _gap <= 60 && Math.Abs(_gap - _penultimateGap) <= dt);
            bool continuous = _seenMotion && _gap <= MaximumWindowMs
                && (_gap <= Math.Max(previousWindow, Math.Min(32, 2 * minimumWindowMs)) || repeatingGap);
            if (continuous) packetSpanMs = _gap;
            bool tiny = Math.Abs((double)dx) + Math.Abs((double)dy) <= 1;
            // A 20ms main-packet cadence can look like 2ms + 18ms when a one-count
            // correction follows each main packet. Measure the whole cycle in that case.
            double cadenceGap = _gap;
            if (!tiny && _previousWasTiny && _previousGap is > 0 and <= 4 && _gap >= 8)
                cadenceGap += _previousGap;
            bool shortCorrection = continuous && tiny && _observedGap > 0 && _gap < _observedGap * .5;
            _shortCorrections = shortCorrection ? _shortCorrections + 1 : 0;
            bool fastStream = _observedGap < 4 && _previousGap is > 0 and <= 4 && _penultimateGap is > 0 and <= 4;
            bool substantial = Math.Abs((double)dx) + Math.Abs((double)dy) >= 3;
            bool sustainedFastFlick = substantial && !_previousWasTiny && cadenceGap <= 4
                && _previousGap is > 0 and <= 4 && _penultimateGap is > 0 and <= 4;
            // Ignore isolated corrections, but allow a genuinely faster sustained stream
            // (including one-count packets) to shorten the window gradually again.
            // Collapse stale slow windows immediately on sustained fast multi-count flicks,
            // and do not blow up an active fast stream on a single 2.4 GHz RF glitch.
            if (!continuous) _observedGap = 0;
            else if (sustainedFastFlick)
                _observedGap = cadenceGap;
            else if (!shortCorrection || _shortCorrections > 2)
            {
                double nextGap = cadenceGap >= _observedGap && (!fastStream || repeatingGap)
                    ? cadenceGap
                    : _observedGap + (cadenceGap - _observedGap) * .25;
                _observedGap = Math.Min(nextGap, MaximumWindowMs / 2);
            }
            // Learn delivery timing from repeating substantial packets, not sparse
            // one-count motion. A gesture pause must not erase that device evidence.
            if (continuous && !tiny && repeatingGap && _observedGap is >= 8 and <= 32)
                _deliveryGap = _observedGap;
            else if (continuous && _observedGap < 4 && !shortCorrection)
                _deliveryGap = 0;
            _previousWasTiny = tiny;
            _penultimateGap = _previousGap;
            _previousGap = _seenMotion && _gap <= MaximumWindowMs ? _gap : 0;
            if (!continuous)
            {
                ClearSamples();
                _duration = 0;
                X = Y = 0;
                _predictionX = _predictionY = 0;
                _revAgeX = _revAgeY = MaximumWindowMs;
                _bootstrap = _deliveryGap >= 8;
                _singlePacketBootstrap = _bootstrap;
                if (_bootstrap)
                {
                    _observedGap = _deliveryGap;
                    packetSpanMs = _deliveryGap;
                }
            }
            else
            {
                _singlePacketBootstrap = false;
            }
            _seenMotion = true;
            _gap = _idle = 0;
        }
        else _idle += dt;

        // Sparse counts need enough history to cover their learned interval, including
        // Smooth=1 where there is no filter tail to bridge a gap between counts.
        double windowMs = Math.Clamp(2 * _observedGap, minimumWindowMs, MaximumWindowMs);

        _revAgeX = Math.Min(MaximumWindowMs, _revAgeX + dt);
        _revAgeY = Math.Min(MaximumWindowMs, _revAgeY + dt);

        // Empty feeder reports between mouse samples do not break reversal confirmation.
        // Reversal is tracked per-axis so horizontal strafing never clears vertical recoil hold.
        float vx = X, vy = Y;
        bool confirmedRevX = ConfirmAxisReversal(dx, sx, windowMs, ref vx, ref _predictionX, isX: true, out double revSpanX);
        bool confirmedRevY = ConfirmAxisReversal(dy, sy, windowMs, ref vy, ref _predictionY, isX: false, out double revSpanY);
        X = vx;
        Y = vy;

        // A batched packet describes displacement over its inter-packet interval,
        // not an impulse over the last feeder tick. Replace the empty observations
        // in that interval with one uniform segment, preserving its total counts.
        // This changes only history already received: the current packet is still
        // applied immediately, with no additional output interpolation.
        double span = _bootstrap && _sampleCount == 0 ? packetSpanMs : dt;
        double replace = packetSpanMs - span;
        while (replace > 1e-9 && _sampleCount > 0)
        {
            ref var s = ref SampleAt(_sampleCount - 1);
            double trim = Math.Min(replace, s.Ms);
            span += trim; replace -= trim; _duration -= trim;
            if (trim >= s.Ms) RemoveLastSample();
            else
            {
                double keep = 1 - trim / s.Ms;
                s.Ms -= trim;
                s.X *= keep;
                s.Y *= keep;
            }
        }
        AddSample(span, dx, dy);
        _duration += span;
        if (confirmedRevX) _revAgeX = revSpanX + dt;
        if (confirmedRevY) _revAgeY = revSpanY + dt;
        if (_duration >= windowMs - 1e-6) _bootstrap = false;
        // Retain enough history for a future adaptive-window expansion. Discarding
        // at the old (shorter) window made the next packet divide incomplete history
        // by a larger denominator, producing an artificial speed drop.
        while (_duration > MaximumWindowMs && _sampleCount > 0)
        {
            ref var s = ref SampleAt(0);
            double trim = Math.Min(s.Ms, _duration - MaximumWindowMs);
            double fraction = trim / s.Ms;
            _duration -= trim;
            if (trim >= s.Ms) RemoveFirstSample();
            else
            {
                s.Ms -= trim;
                s.X *= 1 - fraction;
                s.Y *= 1 - fraction;
            }
        }

        double remaining = windowMs, sumX = 0, sumY = 0;
        for (int i = _sampleCount - 1; i >= 0 && remaining > 0; i--)
        {
            var s = SampleAt(i);
            double fraction = Math.Min(remaining / s.Ms, 1);
            sumX += s.X * fraction; sumY += s.Y * fraction;
            remaining -= s.Ms;
        }
        if (motionReceived)
        {
            _predictionX = _predictionY = 0;
            if (_observedGap >= 8 && (_bootstrap || _duration >= windowMs - 1e-6))
            {
                // Average a complete delivery cycle so a tiny correction packet
                // does not replace the main packet's velocity estimate.
                double horizon = windowMs / 2, left = horizon;
                for (int i = _sampleCount - 1; i >= 0 && left > 0; i--)
                {
                    var s = SampleAt(i);
                    double fraction = Math.Min(left / s.Ms, 1);
                    _predictionX += s.X * fraction / horizon;
                    _predictionY += s.Y * fraction / horizon;
                    left -= s.Ms;
                }
            }
        }
        // Fill the undelivered part of a slow packet stream. After half a window
        // without another packet, withdraw that estimate linearly. It is zero at
        // the existing stop deadline; neither a new delay nor a longer tail is added.
        // For an isolated resumed packet, decay faster past half-window to curb overshoot.
        double predictedMs = _singlePacketBootstrap && _idle > windowMs / 2
            ? Math.Max(0, 1.5 * windowMs - 2 * _idle)
            : Math.Max(0, Math.Min(_idle, windowMs - _idle));
        sumX += _predictionX * predictedMs;
        sumY += _predictionY * predictedMs;
        // On a remembered slow delivery cadence, the first packet covers one
        // cycle. Normalize by covered time until the full window is available,
        // so bootstrapping does not halve the first packet's velocity.
        double baseNormMs = _bootstrap ? Math.Clamp(_duration, windowMs / 2, windowMs) : windowMs;
        double normX = Math.Min(baseNormMs, Math.Max(dt, _revAgeX));
        double normY = Math.Min(baseNormMs, Math.Max(dt, _revAgeY));
        EffectiveWindowMs = (float)windowMs;
        float a = 1 - MathF.Pow(1 - Math.Clamp(smooth ?? config.Smooth, 0, 1), (float)dt / 16);
        X += ((float)((Math.Abs(sumX) < 1e-9 ? 0 : sumX) * 1000 / normX) * sx - X) * a;
        Y += ((float)((Math.Abs(sumY) < 1e-9 ? 0 : sumY) * 1000 / normY) * sy - Y) * a;
        double timeout = Math.Min(MaximumWindowMs, Math.Max(config.MouseNeutralMs, windowMs));
        if (_idle >= timeout)
        {
            // Output stops on time. Retained samples stay bounded at 250ms and are
            // available only if subsequent packets establish a continuous cadence.
            X = Y = 0;
        }
    }

    private void UpdateOneEuro(long dx, long dy, float dtMs, bool motionReceived, KbConfig config,
        float? smooth, float sx, float sy, float rawGapMs)
    {
        double dt = float.IsFinite(dtMs) && dtMs > 0 ? dtMs : 4;
        double dtSec = dt / 1000.0;
        _gap += dt;
        _idle = motionReceived ? 0 : _idle + dt;
        _oeJitterGapMs *= Math.Exp(-dt / 150.0);
        if (_oeJitterGapMs < 0.1) _oeJitterGapMs = 0;

        if (motionReceived)
        {
            double g = rawGapMs > 0 ? rawGapMs : _gap;
            bool multi = Math.Abs((double)dx) + Math.Abs((double)dy) >= 2;
            if (g < 2.5)
            {
                if (multi || _oeGapMs < 8.0 || ++_oeFastPackets >= 3)
                {
                    _oeGapMs = 0;
                    _oeFastPackets = 0;
                }
                if (multi && ++_oeCleanFast >= 4) _oeJitterGapMs *= 0.65;
                _oePrevGapMs = g;
            }
            else if (g <= 60.0)
            {
                _oeFastPackets = 0;
                _oeCleanFast = 0;
                if (multi)
                {
                    if (g <= 20.0) _oeJitterGapMs = Math.Max(_oeJitterGapMs, Math.Min(g, 12.0));
                    bool repeating = _oePrevGapMs >= 2.5 && Math.Abs(g - _oePrevGapMs) <= Math.Max(2.0, g * 0.35);
                    if (_oeGapMs > 0) _oeGapMs += (g - _oeGapMs) * 0.25;
                    else if (repeating) _oeGapMs = 0.5 * (_oePrevGapMs + g);
                    _oePrevGapMs = g;
                }
                else if (_oeGapMs > 0 && g < _oeGapMs)
                {
                    _oeGapMs += (g - _oeGapMs) * 0.25;
                    if (_oeGapMs < 2.5) _oeGapMs = 0;
                }
            }
            else
            {
                _oeFastPackets = 0;
                _oeCleanFast = 0;
                _oePrevGapMs = 0;
            }
            _gap = 0;
        }

        double rawVx = dx / dtSec, rawVy = dy / dtSec;
        if (dx != 0 && _oeErrX * dx < 0 && (_oePrevDx * dx > 0 || Math.Abs(dx) >= 4))
        {
            _oeErrX = 0;
            _oeVelX = Math.Clamp(rawVx, -4000.0, 4000.0) * 0.35;
        }
        if (dy != 0 && _oeErrY * dy < 0 && (_oePrevDy * dy > 0 || Math.Abs(dy) >= 4))
        {
            _oeErrY = 0;
            _oeVelY = Math.Clamp(rawVy, -4000.0, 4000.0) * 0.35;
        }
        if (dx != 0) _oePrevDx = dx;
        if (dy != 0) _oePrevDy = dy;

        _oeErrX += dx;
        _oeErrY += dy;

        double ad = 1.0 - Math.Exp(-2.0 * Math.PI * 20.0 * dtSec);
        _oeVelX += (rawVx - _oeVelX) * ad;
        _oeVelY += (rawVy - _oeVelY) * ad;
        double speed = Math.Sqrt(_oeVelX * _oeVelX + _oeVelY * _oeVelY);

        double minCutoff = Math.Clamp(config.OneEuroMinCutoff, 2f, 60f);
        double beta = Math.Clamp(config.OneEuroBeta, 0f, 0.5f);
        double fc = Math.Min(120.0, minCutoff + beta * speed);
        double effGap = Math.Max(_oeGapMs, _oeJitterGapMs);
        if (effGap >= 2.5) fc = Math.Min(fc, 1000.0 / (2.0 * Math.PI * effGap));

        double a = 1.0 - Math.Exp(-2.0 * Math.PI * fc * dtSec);
        double stepX = _oeErrX * a, stepY = _oeErrY * a;
        _oeErrX -= stepX;
        _oeErrY -= stepY;
        double outVx = stepX / dtSec, outVy = stepY / dtSec;

        float sa = 1 - MathF.Pow(1 - Math.Clamp(smooth ?? config.Smooth, 0, 1), (float)dt / 16);
        X += ((float)outVx * sx - X) * sa;
        Y += ((float)outVy * sy - Y) * sa;
        EffectiveWindowMs = (float)(1000.0 / (2.0 * Math.PI * Math.Max(1.0, fc)));

        double neutral = Math.Clamp(config.MouseNeutralMs, 0, 250);
        double hardTimeout = Math.Max(neutral, _oeGapMs >= 6.0 ? Math.Min(MaximumWindowMs, 2.0 * _oeGapMs) : 40.0);
        if ((_idle >= neutral && Math.Sqrt(outVx * outVx + outVy * outVy) < 25.0) || _idle >= hardTimeout)
        {
            X = Y = 0;
            _oeErrX = _oeErrY = _oeVelX = _oeVelY = _oeGapMs = _oePrevGapMs = _oeJitterGapMs = 0;
            _oeFastPackets = _oeCleanFast = 0;
            _oePrevDx = _oePrevDy = 0;
        }
    }

    private bool ConfirmAxisReversal(long delta, float sens, double windowMs,
        ref float axisVel, ref double prediction, bool isX, out double revSpan)
    {
        revSpan = 0;
        if (delta == 0) return false;
        double GetAxis(in Sample s) => isX ? s.X : s.Y;

        int prevIdx = _sampleCount - 1;
        double span = 0;
        while (prevIdx >= 0 && GetAxis(SampleAt(prevIdx)) == 0)
        {
            span += SampleAt(prevIdx).Ms;
            prevIdx--;
        }
        if (prevIdx < 0 || (double)delta * GetAxis(SampleAt(prevIdx)) <= 0) return false;
        span += SampleAt(prevIdx).Ms;

        double rem = windowMs, priorSum = 0;
        for (int i = prevIdx - 1; i >= 0 && rem > 0; i--)
        {
            var s = SampleAt(i);
            double fraction = Math.Min(rem / s.Ms, 1);
            priorSum += GetAxis(s) * fraction;
            rem -= s.Ms;
        }
        if (priorSum * delta >= 0) return false;

        for (int i = 0; i < prevIdx; i++)
        {
            ref var s = ref SampleAt(i);
            if (isX) s.X = 0;
            else s.Y = 0;
        }
        if ((double)delta * sens * axisVel < 0) axisVel = 0;
        if (prediction * delta < 0) prediction = 0;
        revSpan = span;
        return true;
    }

    public void Reset()
    {
        ClearSamples(); _duration = _idle = _gap = _observedGap = _previousGap = _penultimateGap = 0;
        _seenMotion = false; X = Y = 0;
        _previousWasTiny = false; _shortCorrections = 0;
        _predictionX = _predictionY = 0;
        _deliveryGap = 0; _bootstrap = false; _singlePacketBootstrap = false;
        _revAgeX = _revAgeY = MaximumWindowMs;
        _lastSensX = _lastSensY = 0;
        _oeErrX = _oeErrY = _oeVelX = _oeVelY = _oeGapMs = _oePrevGapMs = _oeJitterGapMs = 0;
        _oeFastPackets = _oeCleanFast = 0;
        _oePrevDx = _oePrevDy = 0;
        EffectiveWindowMs = 0;
    }
}
