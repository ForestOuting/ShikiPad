using System.Diagnostics;

internal static class PollSchedulerRegressionTests {
    internal static void Run() {
        Stopwatch clock = Stopwatch.StartNew();
        Func<double> nowMs = () => clock.Elapsed.TotalMilliseconds;
        using (var scheduler = new PollScheduler(nowMs)) {
            // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION exists from Windows 10 1803 (build 17134).
            if (Environment.OSVersion.Version.Build >= 17134) {
                Check(scheduler.UsesHighResolutionTimer, "Windows 10 1803+ paces the mapper with a high-resolution waitable timer");
            }
            VerifyStopReturnsEarly(scheduler, nowMs);
            VerifyOneMillisecondPacingWithoutBusyWait(scheduler, nowMs);
        }
    }

    private static void VerifyStopReturnsEarly(PollScheduler scheduler, Func<double> nowMs) {
        double start = nowMs();
        scheduler.WaitUntil(start + 50.0, () => false);
        Check(nowMs() - start < 5.0, "a stopped mapper does not sleep or spin until the next deadline");
    }

    private static void VerifyOneMillisecondPacingWithoutBusyWait(PollScheduler scheduler, Func<double> nowMs) {
        const int ticks = 500;
        Func<bool> keepRunning = () => true;
        Process process = Process.GetCurrentProcess();
        TimeSpan cpuBefore = process.TotalProcessorTime;
        double start = nowMs();
        double next = start;
        for (int i = 0; i < ticks; i++) {
            double now = nowMs();
            if (next < now) next = now;
            next += 1.0;
            scheduler.WaitUntil(next, keepRunning);
            Check(nowMs() >= next, "the scheduler never returns before its deadline while running");
        }
        double elapsed = nowMs() - start;
        process.Refresh();
        double cpuCores = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds / elapsed;
        double meanInterval = elapsed / ticks;
        Check(meanInterval >= 1.0 && meanInterval < 2.0, $"mapper ticks stay near 1 ms (mean {meanInterval:F3} ms)");
        Check(cpuCores < 0.5, $"1 ms pacing no longer busy-waits a whole core ({cpuCores:P0} of one core)");
        Console.WriteLine($"Poll scheduler: {ticks} ticks, mean {meanInterval:F3} ms, CPU {cpuCores:P1} of one core.");
    }

    private static void Check(bool condition, string message) {
        if (!condition) throw new Exception(message);
    }
}
