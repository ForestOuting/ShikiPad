using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

// Opt-in, bounded recording. Formatting and disk IO never run on HID/mapping threads.
internal static class InputDiagnostics {
    private const int MaximumRawReportBytes = 128;
    private static readonly object Gate = new object();
    private static Session _active;
    private static Task _lastCompletion = Task.CompletedTask;
    internal static bool IsActive => Volatile.Read(ref _active) != null;

    internal static string Toggle(Config config = null) {
        lock (Gate) {
            Session existing = Volatile.Read(ref _active);
            if (existing != null) {
                StopSession(existing);
                return "输入诊断已停止：" + existing.Path;
            }
            string path = Start(config: config);
            return "输入诊断已开始，30 秒后自动停止：" + path;
        }
    }

    internal static string Start(string directory = null, Config config = null) {
        lock (Gate) {
            if (Volatile.Read(ref _active) != null) throw new InvalidOperationException("Input diagnostics already active.");
            directory = directory ?? System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShikiPad", "diagnostics");
            var session = new Session(directory, config ?? new Config());
            _lastCompletion = Task.WhenAll(_lastCompletion, session.Completion);
            Volatile.Write(ref _active, session);
            session.Arm();
            return session.Path;
        }
    }

    internal static Task StopAsync() {
        lock (Gate) {
            Session session = Volatile.Read(ref _active);
            if (session != null) StopSession(session);
            return _lastCompletion;
        }
    }

    private static void StopSession(Session session, string reason = "manual") {
        Interlocked.CompareExchange(ref _active, null, session);
        session.Stop(reason);
    }

    internal static void RecordReport(ControllerState state) {
        Session session = Volatile.Read(ref _active);
        session?.Enqueue(new Entry { Kind = "hid", State = state, Ticks = Stopwatch.GetTimestamp() });
    }

    internal static void RecordReport(ControllerState state, ReadOnlySpan<byte> report) {
        Session session = Volatile.Read(ref _active);
        if (session == null) return;
        session.Enqueue(new Entry {
            Kind = "hid", State = state, Ticks = Stopwatch.GetTimestamp(),
            Length = report.Length, ReportId = report.IsEmpty ? null : report[0],
            RawReport = CopyReport(report)
        });
    }

    internal static void RecordInvalidReport(int length) {
        Session session = Volatile.Read(ref _active);
        session?.Enqueue(new Entry { Kind = "invalid_hid", Length = length, Ticks = Stopwatch.GetTimestamp() });
    }

    internal static void RecordInvalidReport(ReadOnlySpan<byte> report, string devicePath) {
        Session session = Volatile.Read(ref _active);
        if (session == null) return;
        session.Enqueue(new Entry {
            Kind = "invalid_hid", Length = report.Length, Ticks = Stopwatch.GetTimestamp(),
            ReportId = report.IsEmpty ? null : report[0], DevicePath = devicePath,
            RawReport = CopyReport(report)
        });
    }

    // The HID reader reuses its buffer immediately. Copy only during an active
    // recording; hex encoding and all disk IO remain on the background writer.
    private static byte[] CopyReport(ReadOnlySpan<byte> report) =>
        report.Slice(0, Math.Min(report.Length, MaximumRawReportBytes)).ToArray();

    internal static void ObserveFrame(ControllerState state, bool enabled) {
        Session session = Volatile.Read(ref _active);
        if (session == null) return;
        bool changed = !ReferenceEquals(session.FrameState, state) || session.FrameEnabled != enabled;
        session.FrameState = state;
        session.FrameEnabled = enabled;
        if (changed) session.Enqueue(new Entry { Kind = "frame", State = state, Enabled = enabled, Ticks = Stopwatch.GetTimestamp() });
    }

    internal static void RecordPointerStep(PointerDiagnosticSample sample) {
        RecordPointerStep(CaptureOutput(), sample);
    }

    internal static void RecordPointerStep(OutputContext context, PointerDiagnosticSample sample) {
        Session session = context.Recording as Session;
        if (session == null) return;
        session.Enqueue(new Entry {
            Kind = "pointer", State = context.State, Enabled = context.Enabled,
            Ticks = Stopwatch.GetTimestamp(), StartedTicks = context.StartedTicks, PointerSample = sample
        });
    }

    internal readonly struct OutputContext {
        internal readonly object Recording;
        internal readonly ControllerState State;
        internal readonly bool Enabled;
        internal readonly long StartedTicks;
        internal OutputContext(object recording, ControllerState state, bool enabled, long startedTicks) {
            Recording = recording; State = state; Enabled = enabled; StartedTicks = startedTicks;
        }
    }

    internal static OutputContext CaptureOutput() {
        Session session = Volatile.Read(ref _active);
        return session == null ? default : new OutputContext(session, session.FrameState, session.FrameEnabled, Stopwatch.GetTimestamp());
    }

    internal static void RecordOutput(OutputContext context, InputInjector.INPUT input, string source, bool accepted, bool completed, int attempt) {
        // A slow backend call may finish after F8 stopped/restarted recording.
        // Never attribute that old submission to a different session or frame.
        Session session = context.Recording as Session;
        if (session == null) return;
        bool mouse = input.type == 0;
        session.Enqueue(new Entry {
            Kind = mouse ? "mouse" : "keyboard", State = context.State, Enabled = context.Enabled,
            Ticks = Stopwatch.GetTimestamp(), StartedTicks = context.StartedTicks, Source = source,
            Flags = mouse ? input.mi.dwFlags : input.ki.dwFlags & 2u,
            X = mouse ? input.mi.dx : 0, Y = mouse ? input.mi.dy : 0,
            Wheel = mouse && (input.mi.dwFlags & 0x800) != 0 ? input.mi.mouseData : 0,
            Accepted = accepted, Completed = completed, Attempt = attempt
        });
    }

    private struct Entry {
        internal string Kind, Source, DevicePath;
        internal ControllerState State;
        internal byte[] RawReport;
        internal PointerDiagnosticSample PointerSample;
        internal byte? ReportId;
        internal long Ticks, StartedTicks;
        internal bool Enabled, Accepted, Completed;
        internal uint Flags;
        internal int X, Y, Wheel, Attempt;
        internal int? Length;
    }

    private sealed class Session {
        private const int MaximumRecords = 100_000;
        private readonly Channel<Entry> _queue = Channel.CreateBounded<Entry>(new BoundedChannelOptions(8192) {
            SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });
        private readonly StreamWriter _writer;
        private Timer _timer;
        private int _stopped, _records;
        private long _dropped;
        private string _stopReason;
        internal ControllerState FrameState;
        internal bool FrameEnabled;
        internal readonly string Path;
        internal readonly Task Completion;

        internal Session(string directory, Config config) {
            Directory.CreateDirectory(directory);
            Path = System.IO.Path.Combine(directory, "input-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".jsonl");
            _writer = new StreamWriter(new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            _writer.WriteLine(JsonSerializer.Serialize(new {
                kind = "session", schemaVersion = 2, startedUtc = DateTime.UtcNow, qpcFrequency = Stopwatch.Frequency,
                programVersion = typeof(InputDiagnostics).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                    ?? typeof(InputDiagnostics).Assembly.GetName().Version?.ToString(),
                backend = InputInjector.BackendName, maximumSeconds = 30, maximumRecords = MaximumRecords,
                rawReportCaptureLimit = MaximumRawReportBytes,
                keyboardValuesRecorded = false, rightStickDeadzone = config.RightStickDeadzone,
                rightStickCurve = config.RightStickCurve, rightStickCurveExponent = config.RightStickCurveExponent,
                rightStickLowSpeedAssist = config.RightStickLowSpeedAssist, rightStickSmoothingMs = config.RightStickSmoothingMs
            }));
            Completion = Task.Run(WriteLoop);
        }

        internal void Arm() => _timer = new Timer(_ => StopSession(this, "duration"), null, 30_000, Timeout.Infinite);

        internal void Stop(string reason) {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
            _stopReason = reason;
            _timer?.Dispose();
            _queue.Writer.TryComplete();
        }

        internal void Enqueue(Entry entry) {
            if (Volatile.Read(ref _stopped) != 0) return;
            if (Interlocked.Increment(ref _records) > MaximumRecords) {
                Interlocked.Increment(ref _dropped);
                StopSession(this, "record_limit");
                return;
            }
            if (!_queue.Writer.TryWrite(entry)) Interlocked.Increment(ref _dropped);
        }

        private async Task WriteLoop() {
            try {
                await foreach (Entry entry in _queue.Reader.ReadAllAsync().ConfigureAwait(false)) {
                    ControllerState state = entry.State;
                    _writer.WriteLine(JsonSerializer.Serialize(new {
                        kind = entry.Kind, qpc = entry.Ticks, startedQpc = entry.StartedTicks, frameKnown = state != null,
                        inputGeneration = state?.InputGeneration,
                        reportSequence = state?.ReportSequence ?? 0, receivedQpc = state?.ReportReceivedTicks ?? 0,
                        hardwareSequence = state?.HardwareSequence ?? 0,
                        reportId = entry.ReportId ?? state?.InputReportId,
                        reportLength = entry.Length ?? state?.InputReportLength ?? 0,
                        devicePath = entry.DevicePath ?? state?.InputDevicePath,
                        rawReportHex = entry.RawReport == null ? null : Convert.ToHexString(entry.RawReport),
                        rawReportCaptured = entry.RawReport != null,
                        rawReportCapturedLength = entry.RawReport?.Length ?? 0,
                        rawReportTruncated = entry.RawReport != null && entry.Length.GetValueOrDefault() > entry.RawReport.Length,
                        rawLX = state?.RawLX ?? 0, rawLY = state?.RawLY ?? 0,
                        rawRX = state?.RawRX ?? 0, rawRY = state?.RawRY ?? 0,
                        rawL2 = state?.RawL2 ?? 0, rawR2 = state?.RawR2 ?? 0,
                        rawButtons0 = state?.RawButtons0 ?? 0, rawButtons1 = state?.RawButtons1 ?? 0,
                        rawButtons2 = state?.RawButtons2 ?? 0, rawButtons3 = state?.RawButtons3 ?? 0,
                        lx = state?.LX ?? 0, ly = state?.LY ?? 0, rx = state?.RX ?? 0, ry = state?.RY ?? 0,
                        l2 = state?.L2 ?? 0, r2 = state?.R2 ?? 0,
                        dpadUp = state?.Up ?? false, dpadRight = state?.Right ?? false,
                        dpadDown = state?.Down ?? false, dpadLeft = state?.Left ?? false,
                        square = state?.Square ?? false, triangle = state?.Triangle ?? false,
                        cross = state?.Cross ?? false, circle = state?.Circle ?? false,
                        l1 = state?.L1 ?? false, r1 = state?.R1 ?? false,
                        l3 = state?.L3 ?? false, r3 = state?.R3 ?? false,
                        create = state?.Create ?? false, options = state?.Options ?? false,
                        home = state?.Home ?? false, mute = state?.Mute ?? false,
                        touchClick = state?.TouchClick ?? false,
                        pointer = entry.Kind == "pointer" ? new {
                            deltaSeconds = entry.PointerSample.DeltaSeconds,
                            rawX = entry.PointerSample.RawX, rawY = entry.PointerSample.RawY,
                            rawRadius = entry.PointerSample.RawRadius,
                            smoothedX = entry.PointerSample.SmoothedX, smoothedY = entry.PointerSample.SmoothedY,
                            smoothedRadius = entry.PointerSample.SmoothedRadius,
                            normalizedRadius = entry.PointerSample.NormalizedRadius,
                            curveRatio = entry.PointerSample.CurveRatio, speedScale = entry.PointerSample.SpeedScale,
                            accumulatedXBefore = entry.PointerSample.AccumulatedXBefore,
                            accumulatedYBefore = entry.PointerSample.AccumulatedYBefore,
                            accumulatedXAfter = entry.PointerSample.AccumulatedXAfter,
                            accumulatedYAfter = entry.PointerSample.AccumulatedYAfter,
                            dx = entry.PointerSample.Dx, dy = entry.PointerSample.Dy,
                            decision = entry.PointerSample.Decision
                        } : null,
                        rightRadius = state == null ? 0 : Math.Sqrt(state.RX * state.RX + state.RY * state.RY),
                        connected = state?.Connected ?? false, enabled = entry.Enabled,
                        source = entry.Source, flags = entry.Flags, dx = entry.X, dy = entry.Y,
                        wheel = entry.Wheel, backendAccepted = entry.Accepted,
                        outcome = entry.Kind == "mouse" || entry.Kind == "keyboard"
                            ? (!entry.Completed ? "exception" : entry.Accepted ? "accepted" : "rejected") : null,
                        attempt = entry.Attempt
                    }));
                }
                _writer.WriteLine(JsonSerializer.Serialize(new { kind = "end", endedUtc = DateTime.UtcNow, reason = _stopReason, droppedRecords = Interlocked.Read(ref _dropped) }));
            } catch (Exception ex) {
                try { Console.Error.WriteLine("[warn] 输入诊断记录停止：" + ex.Message); } catch { }
            } finally {
                StopSession(this, "writer_closed");
                try { _writer.Dispose(); } catch { }
            }
        }
    }
}
