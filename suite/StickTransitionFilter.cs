namespace PadSuite;

/// <summary>
/// A short, finite average of mouse stick targets. Packet edges become ramps while
/// constant gain and the integrated displacement of an unclipped gesture stay unchanged.
/// Relative layer commands and keyboard stick directions bypass this filter.
/// </summary>
internal sealed class StickTransitionFilter
{
    internal const string AlgorithmRevision = "finite-transition-v1";
    private struct Segment { public double Ms; public float X, Y; }
    private Segment[] _segments = new Segment[32];
    private int _head, _count, _window;
    private double _duration, _sumX, _sumY;

    internal (float X, float Y) Update(float x, float y, float dtMs, int windowMs)
    {
        int window = Math.Clamp(windowMs, 0, 16);
        if (window != _window) { Reset(); _window = window; }
        if (window == 0) return (x, y);
        double dt = float.IsFinite(dtMs) && dtMs > 0 ? dtMs : 2;
        if (dt >= window) { Reset(); _window = window; dt = window; }
        if (_count == _segments.Length)
        {
            // Normally at most 16 entries at a 1ms feed interval. Grow only for
            // callers with a finer timeline; never discard displacement history.
            var larger = new Segment[_segments.Length * 2];
            for (int i = 0; i < _count; i++) larger[i] = _segments[(_head + i) % _segments.Length];
            _segments = larger; _head = 0;
        }
        _segments[(_head + _count++) % _segments.Length] = new() { Ms = dt, X = x, Y = y };
        _duration += dt; _sumX += x * dt; _sumY += y * dt;
        while (_duration > window && _count > 0)
        {
            ref var first = ref _segments[_head];
            double trim = Math.Min(first.Ms, _duration - window);
            _sumX -= first.X * trim; _sumY -= first.Y * trim; _duration -= trim;
            first.Ms -= trim;
            if (first.Ms <= 1e-9) { _head = (_head + 1) % _segments.Length; _count--; }
        }
        return ((float)(Math.Abs(_sumX) < 1e-9 ? 0 : _sumX / window),
            (float)(Math.Abs(_sumY) < 1e-9 ? 0 : _sumY / window));
    }

    internal void Reset()
    {
        _head = _count = _window = 0;
        _duration = _sumX = _sumY = 0;
    }
}

/// <summary>
/// Bounded flick overflow carry: retains excess speed above unit stick saturation up to
/// <c>maxCarryMs</c> stick-milliseconds, drains it into spare capacity on subsequent ticks,
/// and cancels immediately on opposing motion.
/// </summary>
internal sealed class FlickCarryFilter
{
    private double _carryX, _carryY;

    internal (float X, float Y) Update(float x, float y, float dtMs, int maxCarryMs, bool radial, bool allowAccumulate = true)
    {
        int cap = Math.Clamp(maxCarryMs, 0, 60);
        if (cap == 0) { Reset(); return (x, y); }
        double dt = float.IsFinite(dtMs) && dtMs > 0 ? Math.Min(dtMs, 20) : 2;

        if (!radial)
        {
            if ((x != 0 || y != 0) && ((double)x * _carryX + (double)y * _carryY < 0))
                Reset();
            float ox = UpdateAxis(x, ref _carryX, dt, cap, allowAccumulate);
            float oy = UpdateAxis(y, ref _carryY, dt, cap, allowAccumulate);
            return (ox, oy);
        }

        double len = Math.Sqrt((double)x * x + (double)y * y);
        if (len > 0)
        {
            double dot = (double)x * _carryX + (double)y * _carryY;
            if (dot <= 0) Reset();
            else if (_carryX != 0 || _carryY != 0)
            {
                // Project remaining carry onto the active direction so prior flicks cannot skew orthogonal steers.
                double proj = dot / len;
                _carryX = (x / len) * proj;
                _carryY = (y / len) * proj;
            }
        }
        if (len > 1.0)
        {
            double ux = x / len, uy = y / len;
            if (allowAccumulate)
            {
                _carryX += ux * (len - 1.0) * dt;
                _carryY += uy * (len - 1.0) * dt;
                double cLen = Math.Sqrt(_carryX * _carryX + _carryY * _carryY);
                if (cLen > cap) { _carryX *= cap / cLen; _carryY *= cap / cLen; }
            }
            return ((float)ux, (float)uy);
        }

        double carryLen = Math.Sqrt(_carryX * _carryX + _carryY * _carryY);
        if (carryLen <= 1e-6) { Reset(); return (x, y); }
        double spare = (1.0 - len) * dt;
        double taper = carryLen < 3.0 ? Math.Max(0.35, carryLen / 3.0) : 1.0;
        double drain = Math.Min(carryLen, spare * taper);
        double cx = _carryX / carryLen, cy = _carryY / carryLen;
        double rem = carryLen - drain;
        if (rem <= 1e-6) Reset();
        else { _carryX = cx * rem; _carryY = cy * rem; }
        return ((float)(x + cx * (drain / dt)), (float)(y + cy * (drain / dt)));
    }

    private static float UpdateAxis(float v, ref double carry, double dt, int cap, bool allowAccumulate)
    {
        if (v != 0 && v * carry < 0) carry = 0;
        double abs = Math.Abs((double)v);
        if (abs > 1.0)
        {
            if (allowAccumulate)
            {
                carry += Math.CopySign((abs - 1.0) * dt, v);
                if (Math.Abs(carry) > cap) carry = Math.CopySign(cap, carry);
            }
            return MathF.CopySign(1f, v);
        }
        double rem = Math.Abs(carry);
        if (rem <= 1e-6) { carry = 0; return v; }
        double taper = rem < 3.0 ? Math.Max(0.35, rem / 3.0) : 1.0;
        double drain = Math.Min(rem, (1.0 - abs) * dt * taper);
        double next = rem - drain;
        float outVal = (float)(v + Math.CopySign(drain / dt, carry));
        carry = next <= 1e-6 ? 0 : Math.CopySign(next, carry);
        return outVal;
    }

    internal void Reset() { _carryX = _carryY = 0; }
}
