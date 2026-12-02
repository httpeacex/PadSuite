using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PadSuite;

internal sealed class FeedTimer : IDisposable
{
    private readonly SafeWaitHandle _handle;
    private readonly TimerWaitHandle _wait;
    private readonly bool _periodRequested;
    private WaitHandle? _stop;
    private WaitHandle? _wake;
    private WaitHandle[]? _waitSet;

    public FeedTimer()
    {
        nint handle = CreateWaitableTimerExW(0, null, 2, 0x1F0003);
        if (handle == 0)
        {
            int error = Marshal.GetLastWin32Error();
            if (error != 87) throw new Win32Exception(error);
            handle = CreateWaitableTimerExW(0, null, 0, 0x1F0003);
            if (handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            _periodRequested = timeBeginPeriod(1) == 0;
        }
        _handle = new SafeWaitHandle(handle, true);
        _wait = new TimerWaitHandle(_handle);
    }

    public bool WaitUntil(long deadline, WaitHandle? stop = null)
        => WaitUntil(deadline, stop, null, out _);

    public bool WaitUntil(long deadline, WaitHandle? stop, WaitHandle? wake, out bool wokeEarly)
    {
        wokeEarly = false;
        if (_waitSet is null || !ReferenceEquals(_stop, stop) || !ReferenceEquals(_wake, wake))
        {
            _stop = stop;
            _wake = wake;
            _waitSet = (stop, wake) switch
            {
                (not null, not null) => new WaitHandle[] { stop, wake, _wait },
                (not null, null) => new WaitHandle[] { stop, _wait },
                (null, not null) => new WaitHandle[] { wake, _wait },
                _ => null,
            };
        }
        if (stop?.WaitOne(0) == true) return false;
        if (wake?.WaitOne(0) == true) { wokeEarly = true; return true; }
        long remaining;
        while ((remaining = deadline - Stopwatch.GetTimestamp()) > 0)
        {
            long due = -Math.Max(1, (long)Math.Ceiling(remaining * 10_000_000d / Stopwatch.Frequency));
            if (!SetWaitableTimer(_handle, ref due, 0, 0, 0, false))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            int waitMs = (int)Math.Clamp((remaining * 1000L) / Stopwatch.Frequency + 500, 50, 5000);
            int result = _waitSet is null
                ? (_wait.WaitOne(waitMs) ? 0 : WaitHandle.WaitTimeout)
                : WaitHandle.WaitAny(_waitSet, waitMs);
            if (result == WaitHandle.WaitTimeout)
            {
                if (stop?.WaitOne(0) == true) return false;
                if (wake?.WaitOne(0) == true) { wokeEarly = true; return true; }
                continue;
            }
            if (stop is not null && result == 0) return false;
            if (wake is not null && result == (stop is not null ? 1 : 0))
            {
                wokeEarly = true;
                return true;
            }
        }
        return true;
    }

    public void Dispose()
    {
        if (_handle.IsClosed) return;
        _wait.Dispose();
        if (_periodRequested) timeEndPeriod(1);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period,
        nint callback, nint argument, bool resume);
    private sealed class TimerWaitHandle : WaitHandle
    {
        public TimerWaitHandle(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);
}
