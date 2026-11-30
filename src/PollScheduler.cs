using System;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// Paces the mapper thread without busy-waiting. A high-resolution waitable
// timer sleeps through most of each interval and only the final SpinLeadMs is
// spun, keeping ~1 ms ticks while using a few percent of one core instead of
// a whole one. Owned and disposed by the thread that waits on it.
internal sealed class PollScheduler : IDisposable {
    internal const double SpinLeadMs = 0.2;
    private const double MinimumTimerWaitMs = 0.05;
    private const uint CreateWaitableTimerHighResolution = 0x00000002;
    private const uint TimerModifyStateAndSynchronize = 0x00000002 | 0x00100000;
    private const uint SafetyWaitMs = 100;

    private readonly Func<double> _nowMs;
    private readonly SafeWaitHandle _timer;
    private readonly bool _raisedTimerResolution;
    private bool _disposed;

    internal PollScheduler(Func<double> nowMs) {
        if (nowMs == null) throw new ArgumentNullException(nameof(nowMs));
        _nowMs = nowMs;
        _timer = CreateTimer(CreateWaitableTimerHighResolution);
        UsesHighResolutionTimer = _timer != null;
        if (_timer == null) {
            // Windows before 10 1803 has no high-resolution timer flag. A normal
            // timer (or Sleep) then needs the 1 ms system timer resolution.
            _timer = CreateTimer(0);
            _raisedTimerResolution = NativeMethods.timeBeginPeriod(1) == 0;
        }
    }

    internal bool UsesHighResolutionTimer { get; }

    // Returns once the clock reaches deadlineMs, or early when keepRunning is false.
    internal void WaitUntil(double deadlineMs, Func<bool> keepRunning) {
        double sleepMs = deadlineMs - _nowMs() - SpinLeadMs;
        if (sleepMs >= MinimumTimerWaitMs && keepRunning()) Sleep(sleepMs);
        while (keepRunning() && _nowMs() < deadlineMs) Thread.SpinWait(20);
    }

    private void Sleep(double milliseconds) {
        if (_timer != null) {
            long dueTime = -(long)(milliseconds * 10000.0); // relative, 100 ns units
            if (NativeMethods.SetWaitableTimer(_timer, ref dueTime, 0, IntPtr.Zero, IntPtr.Zero, false)) {
                NativeMethods.WaitForSingleObject(_timer, SafetyWaitMs);
                return;
            }
        }
        Thread.Sleep(1);
    }

    private static SafeWaitHandle CreateTimer(uint flags) {
        SafeWaitHandle timer = NativeMethods.CreateWaitableTimerExW(IntPtr.Zero, null, flags, TimerModifyStateAndSynchronize);
        if (timer != null && !timer.IsInvalid) return timer;
        timer?.Dispose();
        return null;
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
        if (_raisedTimerResolution) NativeMethods.timeEndPeriod(1);
    }
}
