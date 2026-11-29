using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class IdleInputRegressionTests {
    internal static void Run() {
        int silentTicks = 0;
        VerifyUsbCenters(ref silentTicks);
        int radialBytePositions = VerifyAllRadialBytePositions(ref silentTicks);
        VerifyBoundaryAndLongJitter(ref silentTicks);
        VerifyMovementThenCenter(ref silentTicks);
        VerifyEmptyCleanupAndDisconnect(ref silentTicks);
        VerifyExpiredReportCannotReplayMovement(ref silentTicks);
        VerifyRecoveryCannotReplayPendingClick();
        VerifyMapperWaitsForFailedCleanup();
        VerifyFormerDriftSamplesAreSilent(ref silentTicks);
        var outside = VerifySmallAxesOutsideCircularDeadzone();
        Console.WriteLine($"Idle input: {radialBytePositions} USB positions inside the 5% circle; {silentTicks} complete mapper ticks emitted no input. " +
            $"Old 3% comparison, outside-circle sample 131/130: first event at simulated tick {outside.FirstTick}, total ({outside.X}, {outside.Y}) over 5000 ticks.");
    }

    private static void VerifyUsbCenters(ref int silentTicks) {
        var h = new Harness();
        foreach (byte lx in new byte[] { 127, 128 })
        foreach (byte ly in new byte[] { 127, 128 })
        foreach (byte rx in new byte[] { 127, 128 })
        foreach (byte ry in new byte[] { 127, 128 }) {
            ControllerState state = ParseReport(lx, ly, rx, ry);
            for (int tick = 0; tick < 500; tick++) {
                h.SilentTick(state);
                silentTicks++;
            }
        }
        Check(h.Events.Count == 0, "127/128 center quantization produces no keyboard, button, wheel or pointer events");
    }

    private static int VerifyAllRadialBytePositions(ref int silentTicks) {
        var h = new Harness();
        int positions = 0;
        for (int x = 0; x < 256; x++)
        for (int y = 0; y < 256; y++) {
            double normalizedX = (x - 127.5) / 127.5;
            double normalizedY = (y - 127.5) / 127.5;
            if (Math.Sqrt(normalizedX * normalizedX + normalizedY * normalizedY) > .05) continue;
            positions++;
            ControllerState state = ParseReport(128, 128, (byte)x, (byte)y);
            for (int tick = 0; tick < 5000; tick++) {
                h.SilentTick(state);
                silentTicks++;
            }
        }
        Check(positions > 0 && h.Events.Count == 0, "every USB byte pair within the circular deadzone stays completely silent");
        return positions;
    }

    private static void VerifyBoundaryAndLongJitter(ref int silentTicks) {
        var h = new Harness();
        foreach (var (x, y) in new[] { (.05, 0.0), (-.05, 0.0), (0.0, .05), (0.0, -.05),
            (.03, .04), (-.03, .04), (.03, -.04), (-.03, -.04) }) {
            Check(Math.Sqrt(x * x + y * y) <= .05, "the synthetic boundary point is actually inside or on the configured circle");
            var state = new ControllerState { Connected = true, RX = x, RY = y };
            for (int tick = 0; tick < 500; tick++) {
                h.SilentTick(state);
                silentTicks++;
            }
        }

        var random = new Random(82419);
        for (int tick = 0; tick < 100_000; tick++) {
            double rightAngle = random.NextDouble() * Math.PI * 2;
            double rightRadius = .05 * random.NextDouble();
            double leftAngle = random.NextDouble() * Math.PI * 2;
            double leftRadius = .29 * random.NextDouble();
            h.SilentTick(new ControllerState {
                Connected = true,
                RX = Math.Cos(rightAngle) * rightRadius,
                RY = Math.Sin(rightAngle) * rightRadius,
                LX = Math.Cos(leftAngle) * leftRadius,
                LY = Math.Sin(leftAngle) * leftRadius
            });
            silentTicks++;
        }
        Check(h.Events.Count == 0, "long random motion confined to both deadzones never reaches the native-output delegate");
    }

    private static void VerifyMovementThenCenter(ref int silentTicks) {
        var h = new Harness();
        for (int tick = 0; tick < 20; tick++)
            h.Tick(new ControllerState { Connected = true, RX = 1, LY = -1 });
        Check(h.Events.Any(input => input.type == 0 && input.mi.dwFlags == 1), "setup actually moved the pointer");
        Check(h.Events.Any(input => input.type == 0 && input.mi.dwFlags == 0x800), "setup actually emitted wheel input");
        h.Events.Clear();
        for (int tick = 0; tick < 2000; tick++) {
            h.SilentTick(new ControllerState { Connected = true, RX = .05, LX = .29 });
            silentTicks++;
        }
        Check(h.Events.Count == 0, "returning inside the deadzones immediately clears prior smoothing and pending movement");

        h = new Harness();
        h.PointerStep(1, 0, .0001);
        Check(h.Events.Count == 0, "subpixel setup has a pending fraction but no native event");
        h.SilentTick(new ControllerState { Connected = true });
        silentTicks++;
        h.PointerStep(1, 0, .0001);
        Check(h.Events.Count == 0, "a fresh subpixel sample cannot reuse the fraction from before recentering");
        h.PointerStep(1, 0, .0001);
        Check(h.Events.Count == 1 && h.Events[0].mi.dx == 1, "fresh active samples still accumulate normally after recentering");
        h.Events.Clear();
        for (int tick = 0; tick < 2000; tick++) {
            h.SilentTick(ParseReport(127, 128, 128, 127));
            silentTicks++;
        }
    }

    private static void VerifyEmptyCleanupAndDisconnect(ref int silentTicks) {
        var h = new Harness();
        h.SilentTick(new ControllerState { Connected = true });
        silentTicks++;
        for (int cleanup = 0; cleanup < 1000; cleanup++) h.Cleanup();
        Check(h.Events.Count == 0, "empty runtime cleanup does not send neutral mouse events");
        for (int tick = 0; tick < 2000; tick++) {
            h.SilentTick(new ControllerState());
            silentTicks++;
        }

        h = new Harness();
        h.SilentTick(new ControllerState { Connected = true });
        silentTicks++;
        h.Injector.MouseButton(0, true);
        h.Tick(new ControllerState());
        Check(h.Events.Count == 2 && h.Events[0].mi.dwFlags == 2 && h.Events[1].mi.dwFlags == 4,
            "disconnect releases a genuinely held mouse button exactly once");
        for (int tick = 0; tick < 2000; tick++) {
            h.SilentTick(new ControllerState());
            silentTicks++;
        }
        for (int cleanup = 0; cleanup < 1000; cleanup++) h.Cleanup();
        Check(h.Events.Count == 2, "subsequent disconnected ticks and cleanup do not repeat the release");

        h.Enabled = false;
        for (int tick = 0; tick < 2000; tick++) {
            h.SilentTick(new ControllerState { Connected = true, RX = 1, LY = -1 });
            silentTicks++;
        }
    }

    private static void VerifyExpiredReportCannotReplayMovement(ref int silentTicks) {
        var h = new Harness();
        for (int tick = 0; tick < 20; tick++) h.Tick(new ControllerState { Connected = true, RX = 1 });
        Check(h.Events.Count > 0, "setup produces actual pointer output before the report expires");
        h.Events.Clear();
        var expired = new ControllerState {
            Connected = true, RX = 1, RawRX = 255,
            ReportReceivedTicks = Stopwatch.GetTimestamp() - DirectHidController.ReportTimeoutTicks * 2
        };
        for (int tick = 0; tick < 2000; tick++) {
            h.SilentTick(expired);
            silentTicks++;
        }
        h.SilentTick(new ControllerState {
            Connected = true, RX = .005, RY = -.005, RawRX = 128, RawRY = 127,
            ReportReceivedTicks = Stopwatch.GetTimestamp()
        });
        silentTicks++;
        Check(h.Events.Count == 0, "the complete mapper rejects an expired displaced sample and resumes silently at center");
    }

    private static void VerifyFormerDriftSamplesAreSilent(ref int silentTicks) {
        var h = new Harness();
        foreach (var (rawX, rawY) in new[] { ((byte)131, (byte)130), ((byte)131, (byte)131) }) {
            ControllerState state = ParseReport(128, 128, rawX, rawY);
            double radius = Math.Sqrt(state.RX * state.RX + state.RY * state.RY);
            Check(radius > .03 && radius < .05, "the former drift example is outside 3% but inside the default 5% deadzone");
            for (int tick = 0; tick < 5000; tick++) {
                h.SilentTick(state);
                silentTicks++;
                h.PointerStep(state.RX, state.RY, .001);
            }
        }
        Check(h.Events.Count == 0, "former drift byte values produce no input throughout five simulated seconds each with the 5% deadzone");
    }

    private static (int FirstTick, int X, int Y) VerifySmallAxesOutsideCircularDeadzone() {
        var h = new Harness(new Config { RightStickDeadzone = .03 });
        ControllerState state = ParseReport(128, 128, 131, 130);
        Check(Math.Abs(state.RX) < .03 && Math.Abs(state.RY) < .03,
            "the example has less than 3% deviation on each individual axis");
        Check(Math.Sqrt(state.RX * state.RX + state.RY * state.RY) > .03,
            "the example is outside the old 3% circular deadzone, not a deadzone violation");
        int firstTick = 0;
        for (int tick = 1; tick <= 5000; tick++) {
            h.PointerStep(state.RX, state.RY, .001);
            if (firstTick == 0 && h.Events.Count > 0) firstTick = tick;
        }
        Check(firstTick > 500 && firstTick < 2000, "the small outside-circle bias eventually produces a real one-unit event");
        Check(h.Events.All(input => input.type == 0 && input.mi.dwFlags == 1 && (input.mi.dx != 0 || input.mi.dy != 0)),
            "the outside-circle case emits only genuine nonzero movement, never empty input");
        int x = h.Events.Sum(input => input.mi.dx), y = h.Events.Sum(input => input.mi.dy);
        Check(x == 3 && y == 2, "five simulated seconds preserve the configured small outside-deadzone movement");
        return (firstTick, x, y);
    }

    private static void VerifyRecoveryCannotReplayPendingClick() {
        foreach (bool invalidPacket in new[] { true, false }) {
            var h = new Harness(new Config { ModifierBindingWindowMs = 1 });
            byte[] report = NeutralReport(128, 128, 128, 128);
            report[9] = 0x40; // L3 enters the existing modifier binding window.
            h.ReadReport(report);
            h.Tick(h.HidState);
            Check(h.Events.Count == 0, "the initial L3 press is still pending");

            if (invalidPacket) h.ReadReport(report[..10]);
            else h.HidState.ReportReceivedTicks -= 2 * DirectHidController.ReportTimeoutTicks;

            report[9] = 0;
            h.ReadReport(report);
            // No mapper tick observed the broken input between the valid reports.
            Thread.Sleep(5);
            h.SilentTick(h.HidState);
            h.SilentTick(h.HidState);
        }
    }

    private static void VerifyMapperWaitsForFailedCleanup() {
        bool rejectRelease = false;
        var h = new Harness(accept: input => !rejectRelease || input.type != 0 || input.mi.dwFlags != 4);
        h.Tick(new ControllerState { Connected = true });
        h.Injector.MouseButton(0, true);
        rejectRelease = true;
        h.SafeTick(new ControllerState()); // Disconnect while the native button-up is rejected.
        h.Events.Clear();
        var recovered = new ControllerState { Connected = true, RX = 1 };
        h.SafeTick(recovered);
        Check(h.Events.Count == 0, "new motion waits while the preceding mouse release is still rejected");

        rejectRelease = false;
        h.SafeTick(recovered);
        Check(h.Events.Count == 1 && h.Events[0].type == 0 && h.Events[0].mi.dwFlags == 4,
            "the successful cleanup tick sends only the outstanding button-up");
        h.SafeTick(recovered);
        Check(h.Events.Count == 2 && h.Events[1].type == 0 && h.Events[1].mi.dwFlags == 1,
            "mapping resumes once the preceding input is released");
    }

    private static ControllerState ParseReport(byte lx, byte ly, byte rx, byte ry) {
        Check(DirectHidController.TryParseDualSenseReportSpan(NeutralReport(lx, ly, rx, ry), out ControllerState state), "synthetic USB report parses");
        return state;
    }

    private static byte[] NeutralReport(byte lx, byte ly, byte rx, byte ry) {
        byte[] report = new byte[64];
        report[0] = 1;
        report[1] = lx; report[2] = ly; report[3] = rx; report[4] = ry;
        report[8] = 8; // Neutral hat; zero would mean D-pad up.
        report[33] = report[37] = 0x80; // Both touch points inactive.
        return report;
    }

    private sealed class Harness {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type MapperType = typeof(MapperForm);
        private static readonly MethodInfo TickMethod = MapperType.GetMethod("OnTick", PrivateInstance);
        private static readonly MethodInfo SafeTickMethod = MapperType.GetMethod("RunTickSafely", PrivateInstance);
        private static readonly MethodInfo PointerMethod = MapperType.GetMethod("UpdateRightStick", PrivateInstance);
        private static readonly MethodInfo SendMethod = MapperType.GetMethod("SendContinuousMouseOutputs", PrivateInstance);
        private static readonly MethodInfo CleanupMethod = MapperType.GetMethod("ReleaseRuntimeHolds", PrivateInstance);
        private delegate bool ReadInputReport(ReadOnlySpan<byte> report);
        private static readonly MethodInfo ReadMethod = typeof(DirectHidController).GetMethod("ParseReport", PrivateInstance);
        private readonly object _mapper = RuntimeHelpers.GetUninitializedObject(MapperType);
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly DirectHidController _hid = new(() => throw new Exception("Idle-input tests must never open a device."));
        internal readonly List<InputInjector.INPUT> Events = new();
        internal readonly InputInjector Injector;

        internal Harness(Config config = null, Func<InputInjector.INPUT, bool> accept = null) {
            Injector = new InputInjector(input => {
                if (accept != null && !accept(input)) return false;
                Events.Add(input);
                return true;
            });
            Set("_config", config ?? new Config());
            Set("_enabled", true);
            Set("_injector", Injector);
            Set("_hid", _hid);
            Set("_clock", _clock);
            Set("_consolePageLock", new object());
            Set("_mapping", new MappingEngine());
            Set("_runtimeReleased", true);
            Set("_holds", Array.CreateInstance(MapperType.GetNestedType("ButtonHold", BindingFlags.NonPublic), 8));
            Set("_prevDown", new bool[8]);
            foreach (string name in new[] { "_desiredLeftStickKeys", "_pressedLeftStickKeys", "_pendingLeftStickModifierTaps", "_accumulatedModifiers" })
                Set(name, new List<PhysicalKey>());
            foreach (string name in new[] { "_leftStickScroll", "_rightStickMouse", "_clutchButton", "_touchGesture" }) {
                FieldInfo field = MapperType.GetField(name, PrivateInstance);
                field.SetValue(_mapper, Activator.CreateInstance(field.FieldType, true));
            }
        }

        internal bool Enabled { set => Set("_enabled", value); }
        internal ControllerState HidState => _hid.State;
        internal void ReadReport(byte[] report) => ReadMethod.CreateDelegate<ReadInputReport>(_hid)(report);

        internal void Tick(ControllerState state) => TickWith(TickMethod, state);
        internal void SafeTick(ControllerState state) => TickWith(SafeTickMethod, state);

        private void TickWith(MethodInfo method, ControllerState state) {
            _hid.State = state;
            Set("_printedConnectedGuide", true); // Avoid console/UI paths; the actual mapping cycle is unchanged.
            Set("_lastTickMs", _clock.Elapsed.TotalMilliseconds - 1.0);
            method.Invoke(_mapper, null);
        }

        internal void SilentTick(ControllerState state) {
            int count = Events.Count;
            Tick(state);
            Check(Events.Count == count, "a complete idle/disabled/disconnected mapper tick must emit no native input event");
        }

        internal void PointerStep(double x, double y, double deltaSec) {
            object[] args = { new ControllerState { Connected = true, RX = x, RY = y }, 1000.0, deltaSec, 0, 0 };
            PointerMethod.Invoke(_mapper, args);
            SendMethod.Invoke(_mapper, new object[] { args[3], args[4], 0 });
        }

        internal void Cleanup() => CleanupMethod.Invoke(_mapper, null);
        private void Set(string name, object value) => MapperType.GetField(name, PrivateInstance).SetValue(_mapper, value);
    }

    private static void Check(bool condition, string message) {
        if (!condition) throw new Exception("Idle-input regression: " + message);
    }
}
