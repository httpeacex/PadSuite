using System.Text.Json;

namespace PadSuite;

public readonly record struct RewasdCurvePoint(int Value, int Travel);

public sealed record RewasdMouseSettings(
    int ScaleX, int ScaleY, int Smoothing, int NoiseFilter,
    RewasdCurvePoint[] Horizontal, RewasdCurvePoint[] Vertical)
{
    internal RewasdMouseSettings Copy() => this with
    {
        Horizontal = (RewasdCurvePoint[])Horizontal.Clone(),
        Vertical = (RewasdCurvePoint[])Vertical.Clone()
    };

    internal static RewasdMouseSettings ReadIni(string value)
    {
        var settings = JsonSerializer.Deserialize<RewasdMouseSettings>(value);
        if (settings is null || settings.ScaleX is < 1 or > 32767 || settings.ScaleY is < 1 or > 32767
            || settings.Smoothing is < 0 or > 100 || settings.NoiseFilter is < 0 or > 20
            || !ValidCurve(settings.Horizontal) || !ValidCurve(settings.Vertical))
            throw new FormatException("Invalid imported mouse settings");
        return settings;
    }

    private static bool ValidCurve(RewasdCurvePoint[]? points)
    {
        if (points is null) return false;
        int previous = -1;
        foreach (var point in points)
        {
            if (point.Value <= previous || point.Value > 32767 || point.Travel is < 0 or > 32767)
                return false;
            previous = point.Value;
        }
        return true;
    }

    internal float Shape(float axis, bool horizontal)
    {
        if (axis == 0f) return 0f;
        // reWASD's scale units are relative here, with 400 mapped to PadSuite gain 1.
        float input = Math.Min(32767f, MathF.Abs(axis) * (horizontal ? ScaleX : ScaleY) / 400f * 32767f);
        var points = horizontal ? Horizontal : Vertical;
        int start = points.Length > 0 && points[0].Value == 0 ? 1 : 0;
        var previous = start == 1 ? points[0] : new RewasdCurvePoint(0, 0);
        for (int i = start; i < points.Length; i++)
        {
            var point = points[i];
            if (input <= point.Value) return MathF.CopySign(Interpolate(input, previous, point), axis);
            previous = point;
        }
        if (previous.Value >= 32767) return MathF.CopySign(previous.Travel / 32767f, axis);
        return MathF.CopySign(Interpolate(input, previous, new RewasdCurvePoint(32767, 32767)), axis);
    }

    private static float Interpolate(float input, RewasdCurvePoint a, RewasdCurvePoint b) =>
        (a.Travel + (b.Travel - a.Travel) * (input - a.Value) / (b.Value - a.Value)) / 32767f;
}
