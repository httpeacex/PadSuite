using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PadSuite;

/// <summary>Bounded mouse/report trace. The feed thread records; a worker writes the files.</summary>
internal sealed class InputTrace
{
    private readonly record struct Sample(double Ms, float DrainMs, bool Enabled, bool Raw,
        bool Motion, long Packets, long Dx, long Dy, float X, float Y, float Ratio, float WorkMs,
        float RawGapMs, float WindowMs);
    private readonly Sample[] _samples = new Sample[32768];
    private readonly long _start, _end;
    private readonly string _directory;
    private readonly object _config;
    private readonly long _measurementStart;
    private readonly double _cpuStartMs;
    private readonly int[] _gcStart = new int[3];
    private double _measurementMs, _cpuUsedMs;
    private readonly int[] _gcCollections = new int[3];
    private int _count;
    private long _previousPackets = -1;
    private volatile Task? _save;
    public string? Error { get; private set; }
    public string? SummaryPath { get; private set; }
    public bool Busy => _save is null || !_save.IsCompleted;
    public string Status {
        get {
            if (_save is { IsCompleted: true }) return Error is null ? "Запись сохранена" : "Ошибка сохранения записи";
            if (_save is not null) return "Сохраняем запись…";
            long now = Stopwatch.GetTimestamp();
            return now < _start ? $"До записи {Math.Ceiling((_start-now)/(double)Stopwatch.Frequency):F0} с — вернитесь в игру"
                : $"Идёт запись · {Math.Max(0, Math.Ceiling((_end-now)/(double)Stopwatch.Frequency)):F0} с";
        }
    }
    public InputTrace(string directory, KbConfig config, int delayMs, int durationMs)
    {
        _directory = directory;
        long now = Stopwatch.GetTimestamp();
        _measurementStart = now;
        _cpuStartMs = ReadCpuMs();
        for (int i = 0; i < 3; i++) _gcStart[i] = GC.CollectionCount(i);
        _start = now + (long)(delayMs * Stopwatch.Frequency / 1000d);
        _end = _start + (long)(durationMs * Stopwatch.Frequency / 1000d);
        _config = new { config.TickMs, config.MouseVelocityWindowMs, config.MouseNeutralMs,
            config.Smooth, config.SensX, config.SensY, config.MouseFullPps,
            config.Curve, config.CustomMouseCurve, config.SmoothMouseCurve,
            config.MouseCurve10, config.MouseCurve25, config.MouseCurve40, config.MouseCurve50,
            config.MouseCurve65, config.MouseCurve75, config.MouseCurve90,
            config.GameDeadzone, config.GameDeadzoneY, config.GameDeadzoneSoft,
            GameDeadzoneShape = config.GameDeadzoneShape.ToString(), config.GameYRatio,
            config.MouseMaxDeflection, config.MouseNoisePx,
            config.UseImportedMouse, config.RadialMouseCurve, config.MouseTransitionMs,
            config.MouseFlickCarryMs, config.OneEuroFilter, config.OneEuroMinCutoff, config.OneEuroBeta };
    }
    public void Observe(long timestamp, float drainMs, bool enabled, bool raw, bool motion,
        long packets, long dx, long dy, float x, float y, float ratio, float workMs = 0,
        float rawGapMs = 0, float windowMs = 0)
    {
        if (_save is not null) return;
        if (timestamp < _start) { _previousPackets = packets; return; }
        if (timestamp >= _end || _count == _samples.Length) { Finish(); return; }
        long accepted = _previousPackets < 0 ? 0 : Math.Max(0, packets - _previousPackets);
        _previousPackets = packets;
        _samples[_count++] = new((timestamp-_start)*1000d/Stopwatch.Frequency, drainMs, enabled,
            raw, motion, accepted, dx, dy, x, y, ratio, workMs, rawGapMs, windowMs);
    }
    public void Finish()
    {
        if (_save is not null) return;
        int count = _count; // Single producer; the buffer is immutable after this point.
        _measurementMs = (Stopwatch.GetTimestamp()-_measurementStart)*1000d/Stopwatch.Frequency;
        _cpuUsedMs = Math.Max(0, ReadCpuMs()-_cpuStartMs);
        for (int i = 0; i < 3; i++) _gcCollections[i] = GC.CollectionCount(i)-_gcStart[i];
        _save = Task.Run(() => {
            try { Save(count); }
            catch (Exception error) { Error = error.Message; }
        });
    }
    public void WaitForSave() => _save?.GetAwaiter().GetResult();
    private static double ReadCpuMs()
    {
        using var process = Process.GetCurrentProcess();
        return process.TotalProcessorTime.TotalMilliseconds;
    }
    private void Save(int count)
    {
        Directory.CreateDirectory(_directory);
        string stem = "input-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        string csvPath = Path.Combine(_directory, stem + ".csv");
        using (var writer = new StreamWriter(csvPath, false, new UTF8Encoding(false))) {
            writer.WriteLine("ms,drain_ms,emulating,raw_source,motion,raw_packets,dx,dy,stick_x,stick_y,input_ratio,work_ms,raw_gap_ms,window_ms");
            for (int i = 0; i < count; i++) {
                var s = _samples[i];
                writer.WriteLine(FormattableString.Invariant($"{s.Ms:F3},{s.DrainMs:F3},{(s.Enabled?1:0)},{(s.Raw?1:0)},{(s.Motion?1:0)},{s.Packets},{s.Dx},{s.Dy},{s.X:F5},{s.Y:F5},{s.Ratio:F4},{s.WorkMs:F3},{s.RawGapMs:F3},{s.WindowMs:F2}"));
            }
        }
        var rows = _samples.Take(count).ToArray();
        var enabled = rows.Where(s => s.Enabled).ToArray();
        var moving = enabled.Where(s => s.Motion).ToArray();
        var intervals = enabled.Select(s => s.DrainMs).Order().ToArray();
        var work = enabled.Select(s => s.WorkMs).Order().ToArray();
        var rawGaps = moving.Where(s => s.RawGapMs > 0).Select(s => s.RawGapMs).Order().ToArray();
        var windows = moving.Where(s => s.WindowMs > 0).Select(s => (double)s.WindowMs).ToArray();
        int clipped = enabled.Count(s => s.Ratio > 1.001f);
        var summary = new {
            csv_path = csvPath, filter_revision = MouseVelocity.AlgorithmRevision,
            output_filter_revision = StickTransitionFilter.AlgorithmRevision, profile = _config, samples = count,
            emulating_samples = enabled.Length, motion_reports = moving.Length,
            accepted_raw_packets = rows.Sum(s => s.Packets),
            raw_motion_reports = moving.Count(s => s.Raw), fallback_motion_reports = moving.Count(s => !s.Raw),
            clipped_reports = clipped,
            clipped_percent = enabled.Length == 0 ? 0 : 100d * clipped / enabled.Length,
            peak_input_ratio = enabled.Select(s => s.Ratio).DefaultIfEmpty(0).Max(),
            max_drain_ms = intervals.DefaultIfEmpty(0).Max(),
            p99_drain_ms = intervals.Length == 0 ? 0 : intervals[(int)Math.Ceiling(intervals.Length*.99)-1],
            drain_gaps_over_8ms = intervals.Count(ms => ms > 8),
            median_raw_gap_ms = rawGaps.Length == 0 ? 0 : rawGaps[rawGaps.Length / 2],
            p99_raw_gap_ms = rawGaps.Length == 0 ? 0 : rawGaps[(int)Math.Ceiling(rawGaps.Length * .99) - 1],
            mean_window_ms = windows.Length == 0 ? 0 : windows.Average(),
            max_window_ms = windows.Length == 0 ? 0 : windows.Max(),
            max_work_ms = work.DefaultIfEmpty(0).Max(),
            p99_work_ms = work.Length == 0 ? 0 : work[(int)Math.Ceiling(work.Length*.99)-1],
            process_measurement_ms = _measurementMs,
            process_cpu_ms = _cpuUsedMs,
            process_cpu_percent_of_one_core = _measurementMs <= 0 ? 0 : 100*_cpuUsedMs/_measurementMs,
            process_gc_collections = _gcCollections,
            zero_output_with_motion_reports = moving.Count(s => s.X == 0 && s.Y == 0),
            note = "Mouse input and virtual output; no keyboard keys, game-camera or game FPS measurements. Process CPU/GC interval includes countdown and ends before trace file writing."
        };
        string json = JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true });
        string archivePath = Path.Combine(_directory, stem + ".json");
        File.WriteAllText(archivePath, json, new UTF8Encoding(false));
        string latestPath = Path.Combine(_directory, "input-latest.json");
        string temporaryPath = latestPath + ".tmp";
        File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
        File.Move(temporaryPath, latestPath, true);
        SummaryPath = latestPath;
    }
}
