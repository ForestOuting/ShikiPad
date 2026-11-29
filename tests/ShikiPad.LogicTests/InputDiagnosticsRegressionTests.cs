using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

internal static class InputDiagnosticsRegressionTests {
    internal static void Run() {
        string directory = Path.Combine(Path.GetTempPath(), "ShikiPad-input-diagnostics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            VerifyDisabledAndStartupFailure(directory);
            VerifyReportAndOutputCorrelation(directory);
            VerifyRawReportCopiesAndPhysicalButtons(directory);
            VerifyPointerStepSnapshot(directory);
            VerifyIntegratorTracingPreservesMovement(directory);
            VerifyFailedAttemptsAndException(directory);
            VerifyAutomaticStopAndSessionIsolation(directory);
            VerifySlowSubmissionKeepsItsOriginalContext(directory);
            Console.WriteLine("Input diagnostics: report/output correlation, retry outcomes, privacy and drain checks passed with fake output.");
        } finally {
            StopAndDrain();
            foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
    }

    private static void VerifyDisabledAndStartupFailure(string directory) {
        Check(!InputDiagnostics.IsActive, "recording is opt-in");
        int attempts = 0;
        var injector = new InputInjector(_ => ++attempts % 2 == 0);
        injector.MouseMove(0, 0);
        injector.MouseWheelDelta(0);
        Check(attempts == 0, "disabled recording does not cause empty input");
        injector.MouseMove(1, -1);
        Check(attempts == 2, "disabled recording preserves one retry");
        InputDiagnostics.ObserveFrame(State(1, 128, 128), true);
        InputDiagnostics.RecordReport(State(2, 131, 130));
        InputDiagnostics.RecordInvalidReport(3);
        InputDiagnostics.RecordReport(State(3, 128, 128), new byte[] { 1, 128, 128, 128, 128 });
        InputDiagnostics.RecordInvalidReport(new byte[] { 0x31, 0xff }, "synthetic-disabled-pad");
        InputDiagnostics.RecordPointerStep(new PointerDiagnosticSample { Decision = "disabled-recording" });
        Check(Directory.GetFiles(directory).Length == 0, "disabled recording does not write any file");

        string blockedDirectory = Path.Combine(directory, "occupied-file");
        File.WriteAllText(blockedDirectory, "not a directory");
        try {
            InputDiagnostics.Start(blockedDirectory);
            throw new Exception("Expected an invalid recording directory to fail.");
        } catch (IOException) { }
        Check(!InputDiagnostics.IsActive, "failed startup cannot leave a recording active");
        string path = InputDiagnostics.Start(directory);
        StopAndDrain();
        Check(!InputDiagnostics.IsActive && File.Exists(path), "recording can start and close after a file error");
        var entries = ReadEntries(path);
        Check(entries.Length == 2 && Kind(entries[0]) == "session" && Kind(entries[1]) == "end",
            "an empty recording has a complete header and trailer");
    }

    private static void VerifyReportAndOutputCorrelation(string directory) {
        string path = InputDiagnostics.Start(directory);
        ControllerState processed = State(41, 128, 127);
        ControllerState laterReport = State(42, 131, 130);
        InputDiagnostics.RecordReport(processed);
        InputDiagnostics.ObserveFrame(processed, true);
        InputDiagnostics.ObserveFrame(processed, true);
        // A new HID report can arrive before the mapper finishes its current
        // snapshot. Output must retain the mapper's actual report, not the last
        // report seen by the independent HID thread.
        InputDiagnostics.RecordReport(laterReport);
        int attempts = 0;
        var injector = new InputInjector(_ => ++attempts > 1) {
            CurrentSource = "RightStick",
            CurrentReason = "PRIVATE_REASON_MUST_NOT_BE_RECORDED"
        };
        injector.MouseMove(2, -3);
        Check(attempts == 2, "a rejected native attempt is retried exactly once");
        injector.CurrentSource = "LeftStick";
        injector.MouseWheelDelta(-8);
        injector.CurrentSource = "StickClick";
        injector.MouseButton(0, true);
        injector.MouseButton(0, false);
        injector.CurrentSource = "FaceButton";
        injector.KeyTap(PhysicalKey.Q, false, false, false, false);
        InputDiagnostics.RecordInvalidReport(7);
        ControllerState stale = new ControllerState();
        InputDiagnostics.ObserveFrame(stale, true);
        InputDiagnostics.ObserveFrame(stale, false);
        StopAndDrain();

        JsonElement[] entries = ReadEntries(path);
        JsonElement[] hid = entries.Where(e => Kind(e) == "hid").ToArray();
        Check(hid.Length == 2 && hid[1].GetProperty("reportSequence").GetInt64() == 42,
            "raw reports remain visible independently of the processed frame");
        Check(hid[1].GetProperty("rawRX").GetInt32() == 131 && hid[1].GetProperty("rawRY").GetInt32() == 130,
            "raw byte values are preserved without reconstructing them from normalized axes");
        JsonElement[] frames = entries.Where(e => Kind(e) == "frame").ToArray();
        Check(frames.Length == 3 && frames[0].GetProperty("reportSequence").GetInt64() == 41,
            "an unchanged mapper snapshot is not redundantly recorded");
        Check(!frames[1].GetProperty("connected").GetBoolean() && !frames[2].GetProperty("enabled").GetBoolean(),
            "expired/disconnected snapshots and disabled mapping are distinguishable from raw HID input");

        JsonElement[] moves = entries.Where(e => Kind(e) == "mouse" && e.GetProperty("flags").GetUInt32() == 1).ToArray();
        Check(moves.Length == 2, "both actual movement attempts are recorded");
        Check(moves.All(e => e.GetProperty("reportSequence").GetInt64() == 41 && e.GetProperty("rawRX").GetInt32() == 128),
            "native attempts use the processed frame even after a newer report arrives");
        Check(moves[0].GetProperty("outcome").GetString() == "rejected" && moves[0].GetProperty("attempt").GetInt32() == 1 &&
              moves[1].GetProperty("outcome").GetString() == "accepted" && moves[1].GetProperty("attempt").GetInt32() == 2,
            "rejection followed by acceptance preserves attempt numbering and backend results");
        Check(moves.All(e => e.GetProperty("dx").GetInt32() == 2 && e.GetProperty("dy").GetInt32() == -3 &&
            e.GetProperty("startedQpc").GetInt64() > 0 && e.GetProperty("qpc").GetInt64() >= e.GetProperty("startedQpc").GetInt64()),
            "each attempt has its actual signed delta and completion timestamp");
        Check(entries.Any(e => Kind(e) == "mouse" && e.GetProperty("wheel").GetInt32() == -8), "signed high-resolution wheel events are recorded");
        Check(entries.Any(e => Kind(e) == "mouse" && e.GetProperty("flags").GetUInt32() == 2) &&
              entries.Any(e => Kind(e) == "mouse" && e.GetProperty("flags").GetUInt32() == 4), "mouse button down/up are distinguishable");
        Check(entries.Count(e => Kind(e) == "keyboard") == 2, "keyboard activity records only its event category and up/down");
        Check(entries.Any(e => Kind(e) == "invalid_hid" && e.GetProperty("reportLength").GetInt32() == 7),
            "metadata-only callers can still report an invalid packet length");
        Check(Kind(entries[^1]) == "end" && entries[^1].GetProperty("droppedRecords").GetInt64() == 0,
            "StopAsync drains all queued records and writes a loss summary before returning");
        VerifyPrivateDataAbsent(entries, File.ReadAllText(path));

        string closedText = File.ReadAllText(path);
        InputDiagnostics.RecordReport(State(99, 255, 255));
        injector.MouseMove(5, 0);
        StopAndDrain();
        Check(File.ReadAllText(path) == closedText, "disabled recording cannot append to the completed file");
    }

    private static void VerifyRawReportCopiesAndPhysicalButtons(string directory) {
        string path = InputDiagnostics.Start(directory);
        const string devicePath = "synthetic-physical-pad-A";
        byte[] report = new byte[64];
        report[0] = 1;
        report[1] = 128; report[2] = 127; report[3] = 130; report[4] = 129;
        report[5] = 17; report[6] = 23; report[7] = 0xa5;
        report[8] = 0xf1; report[9] = 0xf3; report[10] = 7; report[11] = 0x20;
        string expectedHex = Convert.ToHexString(report);
        ControllerState physical = State(901, 130, 129);
        physical.InputReportLength = report.Length;
        physical.InputReportId = 1;
        physical.HardwareSequence = 0xa5;
        physical.InputDevicePath = devicePath;
        physical.RawL2 = 17; physical.RawR2 = 23;
        physical.L2 = 17.0 / 255.0; physical.R2 = 23.0 / 255.0;
        physical.RawButtons0 = 0xf1; physical.RawButtons1 = 0xf3;
        physical.RawButtons2 = 7; physical.RawButtons3 = 0x20;
        physical.Up = physical.Right = true;
        physical.Square = physical.Triangle = physical.Cross = physical.Circle = true;
        physical.L1 = physical.R1 = physical.L3 = physical.R3 = true;
        physical.Create = physical.Options = physical.Home = physical.Mute = physical.TouchClick = true;
        InputDiagnostics.RecordReport(physical, report);
        // A real reader reuses its receive buffer after publication. The queued
        // diagnostic entry must own the original bytes before the writer runs.
        Array.Fill(report, (byte)0xff);
        InputDiagnostics.ObserveFrame(physical, true);
        var injector = new InputInjector(_ => true) { CurrentSource = "StickClick" };
        injector.MouseButton(0, true);
        injector.MouseButton(0, false);
        injector.CurrentSource = "DPad";
        injector.CurrentReason = "PRIVATE_REASON_MUST_NOT_BE_RECORDED";
        injector.KeyTap(PhysicalKey.Q, false, false, false, false);

        byte[] invalid = { 0x31, 0xa5, 0x7f };
        InputDiagnostics.RecordInvalidReport(invalid, devicePath);
        Array.Clear(invalid);
        byte[] oversized = Enumerable.Range(0, 200).Select(i => (byte)i).ToArray();
        string expectedPrefix = Convert.ToHexString(oversized.AsSpan(0, 128));
        InputDiagnostics.RecordInvalidReport(oversized, "synthetic-oversized-pad");
        Array.Fill(oversized, (byte)0xff);
        InputDiagnostics.RecordInvalidReport(ReadOnlySpan<byte>.Empty, devicePath);
        StopAndDrain();

        JsonElement[] entries = ReadEntries(path);
        Check(entries[0].GetProperty("schemaVersion").GetInt32() == 2 &&
            entries[0].GetProperty("rawReportCaptureLimit").GetInt32() == 128,
            "the header declares the physical-report schema and bounded capture size");
        Check(entries[0].GetProperty("programVersion").GetString() ==
            typeof(InputDiagnostics).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            "the header identifies the exact program build rather than relying on the installed filename");
        JsonElement hid = entries.Single(e => Kind(e) == "hid");
        Check(hid.GetProperty("rawReportHex").GetString() == expectedHex &&
            hid.GetProperty("rawReportCapturedLength").GetInt32() == 64 &&
            hid.GetProperty("rawReportCaptured").GetBoolean() && !hid.GetProperty("rawReportTruncated").GetBoolean(),
            "the original full HID packet survives reuse of the reader's mutable buffer");
        JsonElement[] correlated = entries.Where(e => Kind(e) is "hid" or "frame" or "mouse" or "keyboard").ToArray();
        Check(correlated.Length == 6, "the physical snapshot is available for HID, frame and all four output events");
        Check(correlated.All(e => e.GetProperty("reportSequence").GetInt64() == 901 &&
            e.GetProperty("hardwareSequence").GetInt32() == 0xa5),
            "hardware sequence and the application's report sequence remain separate on every correlated event");
        Check(correlated.All(e => e.GetProperty("reportId").GetInt32() == 1 &&
            e.GetProperty("reportLength").GetInt32() == 64 && e.GetProperty("devicePath").GetString() == devicePath),
            "report format and source device remain associated with each processed frame and output");
        Check(correlated.All(e => e.GetProperty("rawButtons0").GetInt32() == 0xf1 &&
            e.GetProperty("rawButtons1").GetInt32() == 0xf3 && e.GetProperty("rawButtons2").GetInt32() == 7 &&
            e.GetProperty("rawButtons3").GetInt32() == 0x20 && e.GetProperty("rawL2").GetInt32() == 17 &&
            e.GetProperty("rawR2").GetInt32() == 23), "physical button and trigger bytes are never reconstructed from mapped keys");
        string[] pressed = { "dpadUp", "dpadRight", "square", "triangle", "cross", "circle", "l1", "r1", "l3", "r3", "create", "options", "home", "mute", "touchClick" };
        Check(correlated.All(e => pressed.All(name => e.GetProperty(name).GetBoolean()) &&
            !e.GetProperty("dpadDown").GetBoolean() && !e.GetProperty("dpadLeft").GetBoolean()),
            "decoded physical buttons, including DPad, stick clicks and mute, survive output correlation");
        JsonElement shortInvalid = entries.Single(e => Kind(e) == "invalid_hid" && e.GetProperty("reportLength").GetInt32() == 3);
        Check(shortInvalid.GetProperty("reportId").GetInt32() == 0x31 &&
            shortInvalid.GetProperty("rawReportHex").GetString() == "31A57F" &&
            shortInvalid.GetProperty("devicePath").GetString() == devicePath &&
            !shortInvalid.GetProperty("rawReportTruncated").GetBoolean(),
            "an invalid report retains its actual ID, bytes, received length and device before buffer reuse");
        JsonElement longInvalid = entries.Single(e => Kind(e) == "invalid_hid" && e.GetProperty("reportLength").GetInt32() == 200);
        Check(longInvalid.GetProperty("rawReportHex").GetString() == expectedPrefix &&
            longInvalid.GetProperty("rawReportCapturedLength").GetInt32() == 128 && longInvalid.GetProperty("rawReportTruncated").GetBoolean(),
            "oversized invalid reports preserve actual received length while bounding the copied bytes");
        JsonElement emptyInvalid = entries.Single(e => Kind(e) == "invalid_hid" && e.GetProperty("reportLength").GetInt32() == 0);
        Check(emptyInvalid.GetProperty("reportId").ValueKind == JsonValueKind.Null &&
            emptyInvalid.GetProperty("rawReportHex").GetString() == "" && !emptyInvalid.GetProperty("rawReportTruncated").GetBoolean(),
            "an empty invalid report has no invented ID or bytes");
        VerifyPrivateDataAbsent(entries, File.ReadAllText(path));
    }

    private static void VerifyPointerStepSnapshot(string directory) {
        string path = InputDiagnostics.Start(directory);
        InputDiagnostics.RecordPointerStep(new PointerDiagnosticSample { Decision = "no-frame" });
        ControllerState processed = State(911, 133, 131);
        processed.HardwareSequence = 0x17;
        processed.L3 = true;
        InputDiagnostics.ObserveFrame(processed, true);
        var sample = new PointerDiagnosticSample {
            DeltaSeconds = .004, RawX = .043, RawY = .027, RawRadius = .051,
            SmoothedX = .042, SmoothedY = .026, SmoothedRadius = .0505,
            NormalizedRadius = .0005, CurveRatio = .000025, SpeedScale = 14.4,
            AccumulatedXBefore = .25, AccumulatedYBefore = -.125,
            AccumulatedXAfter = .2503, AccumulatedYAfter = -.1248,
            Dx = 0, Dy = 0, Decision = "subpixel"
        };
        InputDiagnostics.RecordPointerStep(sample);
        InputDiagnostics.OutputContext originalContext = InputDiagnostics.CaptureOutput();
        sample.DeltaSeconds = 999; sample.AccumulatedXAfter = 999; sample.Decision = "MUTATED_SAMPLE_MUST_NOT_BE_RECORDED";
        InputDiagnostics.ObserveFrame(State(912, 128, 128), false);
        StopAndDrain();
        JsonElement[] entries = ReadEntries(path);
        JsonElement unknownStep = entries.Single(e => Kind(e) == "pointer" && !e.GetProperty("frameKnown").GetBoolean());
        Check(unknownStep.GetProperty("pointer").GetProperty("decision").GetString() == "no-frame",
            "a recording started between mapper observations labels the missing frame instead of inventing an idle snapshot");
        JsonElement step = entries.Single(e => Kind(e) == "pointer" && e.GetProperty("frameKnown").GetBoolean());
        Check(step.GetProperty("reportSequence").GetInt64() == 911 && step.GetProperty("hardwareSequence").GetInt32() == 0x17 &&
            step.GetProperty("enabled").GetBoolean() && step.GetProperty("l3").GetBoolean(),
            "a pointer step retains its processed frame and physical buttons after the current frame changes");
        JsonElement pointer = step.GetProperty("pointer");
        Check(pointer.GetProperty("deltaSeconds").GetDouble() == .004 && pointer.GetProperty("rawX").GetDouble() == .043 &&
            pointer.GetProperty("rawY").GetDouble() == .027 && pointer.GetProperty("rawRadius").GetDouble() == .051 &&
            pointer.GetProperty("smoothedX").GetDouble() == .042 && pointer.GetProperty("smoothedY").GetDouble() == .026 &&
            pointer.GetProperty("smoothedRadius").GetDouble() == .0505 && pointer.GetProperty("normalizedRadius").GetDouble() == .0005 &&
            pointer.GetProperty("curveRatio").GetDouble() == .000025 && pointer.GetProperty("speedScale").GetDouble() == 14.4,
            "the pointer trace explicitly records normalization, smoothing, curve and frame-time values");
        Check(pointer.GetProperty("accumulatedXBefore").GetDouble() == .25 && pointer.GetProperty("accumulatedYBefore").GetDouble() == -.125 &&
            pointer.GetProperty("accumulatedXAfter").GetDouble() == .2503 && pointer.GetProperty("accumulatedYAfter").GetDouble() == -.1248 &&
            pointer.GetProperty("dx").GetInt32() == 0 && pointer.GetProperty("dy").GetInt32() == 0 &&
            pointer.GetProperty("decision").GetString() == "subpixel", "the queued value snapshot preserves remainders and the exact decision");
        Check(!File.ReadAllText(path).Contains("MUTATED_SAMPLE_MUST_NOT_BE_RECORDED", StringComparison.Ordinal),
            "later mutation of a caller's pointer sample cannot change the queued value snapshot");
        VerifyPrivateDataAbsent(entries, File.ReadAllText(path));

        string nextPath = InputDiagnostics.Start(directory);
        InputDiagnostics.ObserveFrame(State(913, 128, 128), true);
        InputDiagnostics.RecordPointerStep(originalContext, new PointerDiagnosticSample { Decision = "late-old-pointer" });
        StopAndDrain();
        Check(ReadEntries(nextPath).All(e => Kind(e) != "pointer"),
            "a pointer calculation begun in a closed session cannot leak into a newly started recording");
    }

    private static void VerifyIntegratorTracingPreservesMovement(string directory) {
        var config = new Config();
        var inputs = new List<(double X, double Y, double Delta, bool Freeze)> {
            (.02, .02, .001, false),
            (.050000001, 0, .001, false),
            (.051, 0, .001, false)
        };
        for (int i = 0; i < 100; i++) inputs.Add((1, 0, .004, false));
        inputs.Add((-1, 0, Math.Log(2) * .005, false));
        inputs.Add((1, 0, .001, false));
        inputs.Add((.1, -.2, .004, true));
        inputs.Add((0, 0, .05, false));
        for (int i = 0; i < 600; i++) {
            double x = new[] { .043137254901960784, .050980392156862744, -.4, .03, 1.0 }[i % 5];
            double y = new[] { .027450980392156862, .011764705882352941, .2, .04, -1.0 }[i % 5];
            inputs.Add((x, y, new[] { .001, .004, .05, 0.0 }[i % 4], false));
        }
        const BindingFlags privateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        FieldInfo accumulatedX = typeof(RightStickMouseIntegrator).GetField("_accumX", privateInstance);
        FieldInfo accumulatedY = typeof(RightStickMouseIntegrator).GetField("_accumY", privateInstance);
        var expected = new List<(bool Moved, int Dx, int Dy, double BeforeX, double BeforeY, double AfterX, double AfterY)>();
        var reference = new RightStickMouseIntegrator();
        Check(!InputDiagnostics.IsActive, "integrator reference simulation runs with tracing disabled");
        foreach (var input in inputs) {
            double beforeX = (double)accumulatedX.GetValue(reference), beforeY = (double)accumulatedY.GetValue(reference);
            bool moved = false;
            int dx = 0, dy = 0;
            if (input.Freeze) reference.ResetForFreeze(input.X, input.Y, input.Delta);
            else moved = reference.TryUpdate(input.X, input.Y, input.Delta, config, out dx, out dy);
            expected.Add((moved, dx, dy, beforeX, beforeY,
                (double)accumulatedX.GetValue(reference), (double)accumulatedY.GetValue(reference)));
        }

        string path = InputDiagnostics.Start(directory, config);
        var traced = new RightStickMouseIntegrator();
        for (int i = 0; i < inputs.Count; i++) {
            var input = inputs[i];
            InputDiagnostics.ObserveFrame(new ControllerState { Connected = true, ReportSequence = 10_000 + i, RX = input.X, RY = input.Y }, true);
            bool moved = false;
            int dx = 0, dy = 0;
            if (input.Freeze) traced.ResetForFreeze(input.X, input.Y, input.Delta);
            else moved = traced.TryUpdate(input.X, input.Y, input.Delta, config, out dx, out dy);
            Check((moved, dx, dy) == (expected[i].Moved, expected[i].Dx, expected[i].Dy),
                "F8 tracing never changes the actual integrator's returned movement sequence");
        }
        StopAndDrain();
        JsonElement[] entries = ReadEntries(path);
        JsonElement[] steps = entries.Where(e => Kind(e) == "pointer").ToArray();
        Check(steps.Length == inputs.Count && entries[^1].GetProperty("droppedRecords").GetInt64() == 0,
            "each real integrator update, including R3 freeze, produces one complete bounded trace");
        for (int i = 0; i < steps.Length; i++) {
            JsonElement step = steps[i], pointer = step.GetProperty("pointer");
            Check(step.GetProperty("reportSequence").GetInt64() == 10_000 + i && step.GetProperty("frameKnown").GetBoolean(),
                "real integrator decisions remain correlated with the actual processed report");
            Check(pointer.GetProperty("deltaSeconds").GetDouble() == inputs[i].Delta &&
                pointer.GetProperty("rawX").GetDouble() == inputs[i].X && pointer.GetProperty("rawY").GetDouble() == inputs[i].Y &&
                pointer.GetProperty("dx").GetInt32() == expected[i].Dx && pointer.GetProperty("dy").GetInt32() == expected[i].Dy,
                "the trace records the integrator's actual frame time, input and returned integer deltas");
            Check(pointer.GetProperty("accumulatedXBefore").GetDouble() == expected[i].BeforeX &&
                pointer.GetProperty("accumulatedYBefore").GetDouble() == expected[i].BeforeY &&
                pointer.GetProperty("accumulatedXAfter").GetDouble() == expected[i].AfterX &&
                pointer.GetProperty("accumulatedYAfter").GetDouble() == expected[i].AfterY,
                "the diagnostic fractional remainders equal the untraced integrator's actual private state");
            string decision = pointer.GetProperty("decision").GetString();
            Check(expected[i].Moved ? decision == "move" : decision is "raw-deadzone" or "smoothed-deadzone" or "below-minimum-delta" or "accumulating" or "r3-freeze",
                "the recorded decision agrees with the returned movement result");
        }
        string[] decisions = steps.Select(e => e.GetProperty("pointer").GetProperty("decision").GetString()).Distinct().ToArray();
        Check(new[] { "raw-deadzone", "smoothed-deadzone", "below-minimum-delta", "accumulating", "move", "r3-freeze" }.All(decisions.Contains),
            "pure simulation exercises every real integrator decision without creating an input injector or opening a device");
    }

    private static void VerifyFailedAttemptsAndException(string directory) {
        string path = InputDiagnostics.Start(directory);
        InputDiagnostics.ObserveFrame(State(51, 131, 131), true);
        int rejectedAttempts = 0;
        var rejected = new InputInjector(_ => { rejectedAttempts++; return false; }, () => false) { CurrentSource = "RightStick" };
        try {
            rejected.MouseMove(1, 0);
            throw new Exception("Expected both rejected attempts to report output failure.");
        } catch (InvalidOperationException) { }
        Check(rejectedAttempts == 2, "recording preserves the maximum of two failed attempts");
        int exceptionalAttempts = 0;
        var exceptional = new InputInjector(_ => { exceptionalAttempts++; throw new IOException("Synthetic backend failure"); }) { CurrentSource = "RightStick" };
        try {
            exceptional.MouseMove(1, 0);
            throw new Exception("Expected the backend exception to propagate.");
        } catch (IOException) { }
        Check(exceptionalAttempts == 1, "recording does not introduce a retry after a thrown backend exception");
        StopAndDrain();
        JsonElement[] output = ReadEntries(path).Where(e => Kind(e) == "mouse").ToArray();
        Check(output.Length == 3 && output.Count(e => e.GetProperty("outcome").GetString() == "rejected") == 2 &&
              output[^1].GetProperty("outcome").GetString() == "exception", "failed return values and thrown attempts remain distinct");
    }

    private static void VerifyPrivateDataAbsent(JsonElement[] entries, string text) {
        Check(!text.Contains("PRIVATE_REASON_MUST_NOT_BE_RECORDED", StringComparison.Ordinal), "a reason containing key names is not recorded");
        foreach (JsonElement entry in entries) {
            foreach (JsonProperty property in entry.EnumerateObject()) {
                Check(property.Name is not ("wVk" or "wScan" or "vk" or "scanCode" or "keyCode" or "actionType") &&
                      (property.Name != "reason" || Kind(entry) == "end"),
                    "keyboard values and action strings are absent from the recording format");
            }
        }
        Check(!entries[0].GetProperty("keyboardValuesRecorded").GetBoolean(), "the session header declares its keyboard-value policy");
    }

    private static void VerifyAutomaticStopAndSessionIsolation(string directory) {
        const BindingFlags privateStatic = BindingFlags.NonPublic | BindingFlags.Static;
        const BindingFlags privateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        FieldInfo active = typeof(InputDiagnostics).GetField("_active", privateStatic);
        MethodInfo stopSession = typeof(InputDiagnostics).GetMethod("StopSession", privateStatic);
        string timedPath = InputDiagnostics.Start(directory, new Config { RightStickDeadzone = .04 });
        object timedSession = active.GetValue(null);
        InputDiagnostics.RecordReport(State(61, 128, 128));
        // Expedite the existing deadline timer instead of sleeping for 30 s.
        var timer = (Timer)timedSession.GetType().GetField("_timer", privateInstance).GetValue(timedSession);
        timer.Change(0, Timeout.Infinite);
        Check(SpinWait.SpinUntil(() => !InputDiagnostics.IsActive, TimeSpan.FromSeconds(5)),
            "the recording stops at its own duration deadline even with no more HID traffic");
        StopAndDrain();
        JsonElement[] timed = ReadEntries(timedPath);
        Check(Kind(timed[^1]) == "end" && timed[^1].GetProperty("reason").GetString() == "duration",
            "StopAsync still waits for a timed-out session's queued records and footer");
        Check(timed[0].GetProperty("rightStickDeadzone").GetDouble() == .04,
            "the diagnostic header records the actual supplied configuration");

        string newerPath = InputDiagnostics.Start(directory);
        // A callback queued before the previous timer was disposed must never
        // close the session that the user subsequently started.
        stopSession.Invoke(null, new[] { timedSession, "duration" });
        Check(InputDiagnostics.IsActive, "an old session's late stop cannot clear a new active recording");
        InputDiagnostics.RecordReport(State(62, 131, 130));
        StopAndDrain();
        Check(ReadEntries(newerPath).Any(e => Kind(e) == "hid" && e.GetProperty("reportSequence").GetInt64() == 62),
            "a new recording remains writable after an old timer callback");

        string limitedPath = InputDiagnostics.Start(directory);
        object limitedSession = active.GetValue(null);
        FieldInfo maximum = limitedSession.GetType().GetField("MaximumRecords", privateStatic);
        int limit = (int)maximum.GetRawConstantValue();
        limitedSession.GetType().GetField("_records", privateInstance).SetValue(limitedSession, limit);
        InputDiagnostics.RecordReport(State(63, 131, 130));
        Check(!InputDiagnostics.IsActive, "the bounded record budget disables further diagnostic collection");
        StopAndDrain();
        JsonElement footer = ReadEntries(limitedPath)[^1];
        Check(Kind(footer) == "end" && footer.GetProperty("reason").GetString() == "record_limit" &&
              footer.GetProperty("droppedRecords").GetInt64() >= 1,
            "budget exhaustion produces a drained footer that declares lost data");
    }

    private static void VerifySlowSubmissionKeepsItsOriginalContext(string directory) {
        string sameSessionPath = InputDiagnostics.Start(directory);
        InputDiagnostics.ObserveFrame(State(71, 128, 127), true);
        var changesFrame = new InputInjector(_ => {
            InputDiagnostics.ObserveFrame(State(72, 131, 130), false);
            return true;
        }) { CurrentSource = "RightStick" };
        changesFrame.MouseMove(1, -1);
        StopAndDrain();
        JsonElement originalOutput = ReadEntries(sameSessionPath).Single(e => Kind(e) == "mouse");
        Check(originalOutput.GetProperty("reportSequence").GetInt64() == 71 && originalOutput.GetProperty("enabled").GetBoolean(),
            "an output records the frame and enabled state captured before a slow backend call");

        string originalPath = InputDiagnostics.Start(directory);
        InputDiagnostics.ObserveFrame(State(81, 128, 127), true);
        string nextPath = null;
        var changesSession = new InputInjector(_ => {
            StopAndDrain();
            nextPath = InputDiagnostics.Start(directory);
            InputDiagnostics.ObserveFrame(State(82, 131, 130), true);
            return true;
        }) { CurrentSource = "RightStick" };
        changesSession.MouseMove(2, -2);
        StopAndDrain();
        Check(nextPath != null && ReadEntries(nextPath).All(e => Kind(e) != "mouse" && Kind(e) != "keyboard"),
            "completion of an old session's in-flight native attempt cannot create output in a new recording");
        Check(Kind(ReadEntries(originalPath)[^1]) == "end", "the old recording remains fully closed after the late completion");
    }

    private static void StopAndDrain() => InputDiagnostics.StopAsync().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();

    private static ControllerState State(long sequence, byte rawX, byte rawY) => new ControllerState {
        Connected = true, ReportSequence = sequence, ReportReceivedTicks = Stopwatch.GetTimestamp(),
        RawLX = 128, RawLY = 128, RawRX = rawX, RawRY = rawY,
        LX = .5 / 127.5, LY = .5 / 127.5, RX = (rawX - 127.5) / 127.5, RY = (rawY - 127.5) / 127.5
    };

    private static JsonElement[] ReadEntries(string path) => File.ReadLines(path).Select(line => {
        using JsonDocument document = JsonDocument.Parse(line);
        return document.RootElement.Clone();
    }).ToArray();

    private static string Kind(JsonElement entry) => entry.GetProperty("kind").GetString();
    private static void Check(bool condition, string message) {
        if (!condition) throw new Exception("Input diagnostics regression: " + message);
    }
}
