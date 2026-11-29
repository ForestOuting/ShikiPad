using System.Collections.Concurrent;
using System.Threading.Channels;

internal static class FaultRegressionTests {
    internal static void Run() {
        VerifyPartialShortcutCleanup();
        VerifyCleanupRetriesOnlyOutstandingReleases();
        VerifySuccessfulOutputOrder();
        VerifyShutdownRejectsLateOutput();
        VerifyHidCancellationAndBufferReuse();
        VerifyHidDisconnect();
        VerifyHidNormalization();
        VerifyHidReportFreshness();
    }

    private static void VerifyPartialShortcutCleanup() {
        // A shortcut temporarily releases Ctrl, then presses Shift+Win+S and restores Ctrl.
        var baseline = new FakeOutput();
        var baselineInjector = new InputInjector(baseline.Send);
        baselineInjector.KeyDown(PhysicalKey.LCtrl);
        baseline.Events.Clear();
        baselineInjector.KeyTapExact(PhysicalKey.S, true, false, false, true);
        var shortcut = baseline.Events.ToArray();
        Check(shortcut.Length == 8, "the exact shortcut keeps its original eight-stroke sequence");

        for (int failingEvent = 0; failingEvent < shortcut.Length; failingEvent++) {
            var output = new FakeOutput();
            var injector = new InputInjector(output.Send);
            injector.KeyDown(PhysicalKey.LCtrl);
            output.Events.Clear();
            output.Failure = shortcut[failingEvent];
            Throws(() => injector.KeyTapExact(PhysicalKey.S, true, false, false, true));
            Check(output.FailedAttempts == 2, "a failed stroke is retried exactly once");
            Check(output.Events.SequenceEqual(shortcut.Take(failingEvent)),
                "a failed shortcut must stop before sending any of its later strokes");

            // A failed cleanup must keep the outstanding keys available for the next cleanup.
            if (output.Failure.Value.Up && output.Held.Contains(output.Failure.Value.Key)) {
                Throws(injector.ReleaseAll);
            }
            output.Failure = null;
            injector.ReleaseAll();
            Check(output.Held.Count == 0, "cleanup releases every confirmed temporary/owned key after partial failure " + failingEvent);
            Check(!injector.IsKeyHeld(PhysicalKey.LCtrl), "successful cleanup clears logical modifier ownership");
        }

        // This is the original failure: a tap's temporary key was never in _heldKeys.
        var tapOutput = new FakeOutput();
        var tap = new InputInjector(tapOutput.Send);
        tap.KeyTap(PhysicalKey.M, false, false, false, false);
        tapOutput.Failure = tapOutput.Events.Last();
        Throws(() => tap.KeyTap(PhysicalKey.M, false, false, false, false));
        Check(tapOutput.Held.Count == 1 && !tap.IsKeyHeld(PhysicalKey.M), "failed tap release leaves only a temporary physical hold");
        tapOutput.Failure = null;
        tap.ReleaseAll();
        Check(tapOutput.Held.Count == 0, "temporary tap key is released even without a logical hold");
    }

    private static void VerifyCleanupRetriesOnlyOutstandingReleases() {
        var releases = new List<InputInjector.INPUT>();
        bool blockRightUp = true;
        var injector = new InputInjector(input => {
            if (input.type == 0 && input.mi.dwFlags == 16 && blockRightUp) return false;
            releases.Add(input);
            return true;
        });
        injector.KeyDown(PhysicalKey.LCtrl);
        injector.MouseButton(0, true);
        injector.MouseButton(1, true);
        releases.Clear();
        Throws(injector.ReleaseAll);
        Check(releases.Count == 2 && releases.Any(e => e.type == 1 && (e.ki.dwFlags & 2) != 0) &&
            releases.Any(e => e.type == 0 && e.mi.dwFlags == 4), "one rejected release does not block the other confirmed releases");

        blockRightUp = false;
        releases.Clear();
        injector.ReleaseAll();
        Check(releases.Count == 1 && releases[0].type == 0 && releases[0].mi.dwFlags == 16,
            "retry releases only the input still held by the backend");
    }

    private static void VerifySuccessfulOutputOrder() {
        var output = new FakeOutput();
        var injector = new InputInjector(output.Send);
        injector.KeyDown(PhysicalKey.LShift);
        injector.KeyDown(PhysicalKey.LShift);
        injector.KeyUp(PhysicalKey.LShift);
        Check(output.Events.Count == 1 && output.Held.Count == 1, "modifier reference counting sends one down");
        injector.KeyUp(PhysicalKey.LShift);
        Check(output.Events.Count == 2 && output.Held.Count == 0, "last modifier owner sends one up");
        output.Events.Clear();
        injector.KeyTap(PhysicalKey.S, true, false, false, true);
        Check(output.Events.Select(e => e.Up).SequenceEqual(new[] { false, false, false, true, true, true }), "successful chord keeps press/release order");
        Check(output.Events[0].Key == output.Events[5].Key && output.Events[1].Key == output.Events[4].Key && output.Events[2].Key == output.Events[3].Key, "shortcut releases in reverse order");
        int count = output.Events.Count;
        injector.ReleaseAll();
        Check(output.Events.Count == count, "successful taps add no duplicate cleanup events");
    }

    private static void VerifyHidCancellationAndBufferReuse() {
        var streams = new ConcurrentQueue<ReportStream>();
        int opened = 0;
        var controller = new DirectHidController(() => {
            Interlocked.Increment(ref opened);
            return streams.TryDequeue(out var stream) ? stream : null;
        });
        for (int cycle = 0; cycle < 10; cycle++) {
            var stream = new ReportStream();
            streams.Enqueue(stream);
            controller.Start();
            try {
                Check(stream.ReadStarted.Wait(2000), "reader begins without a physical controller");
                controller.Start();
                Check(opened == cycle + 1, "duplicate Start does not create a second reader");
                var full = NeutralReport();
                full[8] = 0x28;
                stream.Reports.Writer.TryWrite(full);
                Wait(() => controller.State.Cross, "full report is published");
                var shortReport = new byte[] { 1, 0, 255, 127, 128, 0x48, 0, 0, 64, 128 };
                stream.Reports.Writer.TryWrite(shortReport);
                Wait(() => !controller.State.Connected, "a short USB report is rejected immediately instead of selecting a compact layout");
                var snapshot = controller.State;
                Check(!snapshot.Cross && !snapshot.Circle && !snapshot.Up && !snapshot.L3 && snapshot.LX == 0 && snapshot.LY == 0 && snapshot.L2 == 0,
                    "a rejected report publishes only neutral input and cannot reuse the previous buffer or compact offsets");
                var recoveredReport = NeutralReport();
                recoveredReport[1] = 0; recoveredReport[2] = 255;
                recoveredReport[5] = 64; recoveredReport[8] = 0x48;
                stream.Reports.Writer.TryWrite(recoveredReport);
                Wait(() => controller.State.Connected && controller.State.Circle, "a complete USB report recovers on the same reader after invalid input");
                snapshot = controller.State;
                Check(!snapshot.Cross && snapshot.LX == -1.0 && snapshot.LY == 1.0, "the recovered state uses only the new complete report");
                Check(Math.Abs(snapshot.L2 - 64.0 / 255.0) < 1e-12, "complete-report trigger normalization remains unchanged");
                Check(stream.ReadBufferLengths.All(length => length == 64), "every device read requests exactly one 64-byte USB report");
            } finally {
                controller.Stop();
                controller.Stop();
            }
            Check(stream.DisposeCount == 1 && stream.PendingReads == 0, "read cancellation completes before the one owning thread disposes the stream");
            Check(!stream.DisposedWhileReading && !controller.State.Connected, "stop neither closes an active read nor publishes a stale connected state");
            stream.ReadStarted.Dispose();
        }
    }

    private static void VerifyShutdownRejectsLateOutput() {
        var output = new FakeOutput();
        var injector = new InputInjector(output.Send);
        injector.KeyDown(PhysicalKey.M);
        injector.Shutdown();
        int count = output.Events.Count;
        Throws(() => injector.KeyDown(PhysicalKey.M));
        Throws(() => injector.KeyTap(PhysicalKey.S, true, false, false, true));
        injector.Shutdown();
        Check(output.Held.Count == 0 && output.Events.Count == count, "shutdown prevents late mapper output from re-pressing a released key");
    }

    private static void VerifyHidDisconnect() {
        var stream = new ReportStream();
        var controller = new DirectHidController(() => stream);
        controller.Start();
        try {
            var held = NeutralReport();
            held[8] = 0x18;
            stream.Reports.Writer.TryWrite(held);
            Wait(() => controller.State.Square, "held button is published before disconnect");
            stream.Reports.Writer.TryWrite(Array.Empty<byte>());
            Wait(() => !controller.State.Connected && stream.DisposeCount == 1, "end of device input publishes neutral state and closes once");
            Check(!controller.State.Square, "disconnect clears the held controller button");
        } finally {
            controller.Stop();
            stream.ReadStarted.Dispose();
        }
    }

    private static void VerifyHidNormalization() {
        var report = NeutralReport();
        report[1] = 0; report[2] = 255; report[3] = 127; report[4] = 128;
        report[5] = 0; report[6] = 255; report[8] = 1;
        Check(DirectHidController.TryParseDualSenseReportSpan(report, out var state), "span parser accepts full report");
        Check(state.LX == -1 && state.LY == 1 && state.RX < 0 && state.RY > 0, "axis direction, center and extremes stay unchanged");
        Check(state.Up && state.Right && !state.Down && !state.Left && state.L2 == 0 && state.R2 == 1, "hat diagonal and trigger endpoints stay unchanged");
        Check(!DirectHidController.TryParseDualSenseReport(null, out state) && state == null, "null report is rejected");
        Check(!DirectHidController.TryParseDualSenseReportSpan(report.AsSpan(0, 7), out state), "short report is rejected without reading outside its slice");
    }

    private static void VerifyHidReportFreshness() {
        var stream = new ReportStream();
        var controller = new DirectHidController(() => stream);
        controller.Start();
        try {
            var displaced = NeutralReport();
            displaced[3] = 255;
            stream.Reports.Writer.TryWrite(displaced);
            Wait(() => controller.State.Connected && controller.State.RX == 1,
                "a fresh displaced stick report is published");
            var snapshot = controller.State;
            Check(snapshot.ReportReceivedTicks > 0 && snapshot.ReportSequence > 0,
                "reader states include monotonic freshness and sequence metadata");
            Check(snapshot.RawRX == 255 && snapshot.RawRY == 128 && snapshot.RawLX == 128 && snapshot.RawLY == 128,
                "diagnostic raw axes come from the same accepted USB report");
            Check(ReferenceEquals(snapshot, controller.GetCurrentState(snapshot.ReportReceivedTicks + DirectHidController.ReportTimeoutTicks - 1)),
                "freshness does not delay or alter a report before the timeout boundary");
            var expired = controller.GetCurrentState(snapshot.ReportReceivedTicks + DirectHidController.ReportTimeoutTicks);
            Check(!expired.Connected && expired.RX == 0 && expired.RY == 0 && !expired.L3 && !expired.R3,
                "at the timeout boundary a stalled report supplies neutral disconnected state");
            Check(ReferenceEquals(snapshot, controller.State),
                "expiry checks never overwrite concurrently published reader state");
            var pointer = new RightStickMouseIntegrator();
            var config = new Config();
            Check(pointer.TryUpdate(snapshot.RX, snapshot.RY, .001, config, out _, out _),
                "the setup can produce real pointer movement");
            Check(!pointer.TryUpdate(expired.RX, expired.RY, .001, config, out int dx, out int dy) && dx == 0 && dy == 0,
                "expired displaced input cannot continue pointer integration");

            // No new report is queued. A pending read is left untouched; the
            // mapper's timestamp lookup is sufficient to reject its old value.
            Wait(() => stream.PendingReads == 1, "the stream is waiting for a new report");
            Check(stream.DisposeCount == 0 && stream.PendingReads == 1,
                "freshness checks neither cancel nor reopen an active HID read");
            stream.Reports.Writer.TryWrite(new byte[] { 0x01, 0xff, 0xff });
            Wait(() => !controller.State.Connected,
                "an invalid report immediately invalidates the preceding displaced state");
            Check(controller.GetCurrentState(System.Diagnostics.Stopwatch.GetTimestamp()).RX == 0,
                "invalid input never falls back to the old stick value");
            var invalidated = controller.GetCurrentState(System.Diagnostics.Stopwatch.GetTimestamp());
            for (int tick = 0; tick < 5000; tick++)
                Check(!pointer.TryUpdate(invalidated.RX, invalidated.RY, .001, config, out dx, out dy) && dx == 0 && dy == 0,
                    "a rejected report immediately stops pointer integration without replaying the last displaced report");

            var compactTrap = NeutralReport().AsSpan(0, 10).ToArray();
            compactTrap[6] = 0x40; // A valid analog R2 byte would be misread as L3 by the former compact fallback.
            Wait(() => stream.PendingReads == 1, "the existing reader awaits the incomplete report");
            int readsBeforeCompactTrap = stream.ReadBufferLengths.Count;
            stream.Reports.Writer.TryWrite(compactTrap);
            Wait(() => stream.ReadBufferLengths.Count > readsBeforeCompactTrap && stream.PendingReads == 1,
                "the malformed report is consumed and the existing reader awaits its next report");
            invalidated = controller.State;
            Check(!invalidated.Connected && !invalidated.Up && !invalidated.L3 && invalidated.RX == 0 && invalidated.RY == 0,
                "an incomplete report cannot synthesize D-pad up or L3 from analog/compact byte positions");

            stream.Reports.Writer.TryWrite(NeutralReport());
            Wait(() => controller.State.Connected && controller.State.ReportSequence > snapshot.ReportSequence,
                "fresh valid input resumes on the existing read stream after invalid input");
            var recovered = controller.State;
            Check(ReferenceEquals(recovered, controller.GetCurrentState(recovered.ReportReceivedTicks)) &&
                Math.Sqrt(recovered.RX * recovered.RX + recovered.RY * recovered.RY) < config.RightStickDeadzone,
                "a recovered center sample is fresh and inside the deadzone");
            var oldExpiryTime = snapshot.ReportReceivedTicks + DirectHidController.ReportTimeoutTicks;
            Check(controller.GetCurrentState(oldExpiryTime).ReportSequence == recovered.ReportSequence,
                "an old expiry calculation cannot erase a newer report");
        } finally {
            controller.Stop();
            Check(stream.DisposeCount == 1 && stream.PendingReads == 0 && !stream.DisposedWhileReading,
                "expiry and invalid-report handling preserve read cancellation before owner disposal");
            Check(!controller.GetCurrentState(System.Diagnostics.Stopwatch.GetTimestamp()).Connected,
                "stopping clears the reader state");
            stream.ReadStarted.Dispose();
        }

        var offline = new DirectHidController(() => throw new Exception("Offline state test must not open HID."));
        var synthetic = new ControllerState { Connected = true, RX = .25 };
        offline.State = synthetic;
        Check(ReferenceEquals(synthetic, offline.GetCurrentState(long.MaxValue)),
            "untimestamped offline states remain usable without opening a reader");
    }

    private static byte[] NeutralReport() {
        var report = new byte[64];
        report[0] = 1;
        report[1] = report[2] = report[3] = report[4] = 128;
        report[8] = 8;
        report[33] = report[37] = 0x80;
        return report;
    }

    private readonly record struct KeyEvent(int Key, bool Up);

    private sealed class FakeOutput {
        internal readonly HashSet<int> Held = new();
        internal readonly List<KeyEvent> Events = new();
        internal KeyEvent? Failure;
        internal int FailedAttempts;

        internal bool Send(InputInjector.INPUT input) {
            if (input.type != 1) throw new Exception("This test must only send synthetic keyboard events.");
            int identity = input.ki.wScan | ((input.ki.dwFlags & 1) != 0 ? 0x10000 : 0);
            var key = new KeyEvent(identity, (input.ki.dwFlags & 2) != 0);
            if (Failure == key) { FailedAttempts++; return false; }
            Events.Add(key);
            if (key.Up) Held.Remove(identity);
            else Held.Add(identity);
            return true;
        }
    }

    private sealed class ReportStream : Stream {
        internal readonly Channel<byte[]> Reports = Channel.CreateUnbounded<byte[]>();
        internal readonly ManualResetEventSlim ReadStarted = new();
        internal int DisposeCount;
        internal int PendingReads;
        internal bool DisposedWhileReading;
        internal readonly ConcurrentQueue<int> ReadBufferLengths = new();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
            ReadBufferLengths.Enqueue(buffer.Length);
            Interlocked.Increment(ref PendingReads);
            ReadStarted.Set();
            try {
                var report = await Reports.Reader.ReadAsync(cancellationToken);
                report.AsMemory().CopyTo(buffer);
                return report.Length;
            } finally {
                Interlocked.Decrement(ref PendingReads);
            }
        }
        protected override void Dispose(bool disposing) {
            DisposedWhileReading |= PendingReads != 0;
            Interlocked.Increment(ref DisposeCount);
            base.Dispose(disposing);
        }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static void Wait(Func<bool> condition, string reason) => Check(SpinWait.SpinUntil(condition, 2000), reason);
    private static void Check(bool condition, string reason) { if (!condition) throw new Exception(reason); }
    private static void Throws(Action action) {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception("Expected output failure was not reported.");
    }
}
