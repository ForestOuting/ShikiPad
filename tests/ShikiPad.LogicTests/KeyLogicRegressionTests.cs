using System.Reflection;
using System.Runtime.CompilerServices;

// Full mapper cycles (ProcessTick) at explicit millisecond timestamps with a fake
// output sink, for rules that span several modules and timing windows.
internal static class KeyLogicRegressionTests {
    private const uint MouseMove = 0x0001, MouseRightDown = 0x0008, MouseWheel = 0x0800;

    internal static void Run() {
        VerifyCapsFnPausesOnlyTheRightStick();
        VerifyLongMuteDisablesEverythingAndAnyPressRestores();
        VerifyR3FreezeStartsAtPhysicalPress();
        VerifyLeftStickSectorHysteresis();
        VerifyHomeLockGoesOnlyToFirstAction();
        Console.WriteLine("Key logic: Mute pause/disable, R3 freeze, left-stick hysteresis and Home lock ownership passed.");
    }

    private static void VerifyCapsFnPausesOnlyTheRightStick() {
        var h = new Harness();
        h.Run(1, 100, _ => S(rx: 0.8));
        Check(h.PointerMoves(1, 100) > 0, "the right stick moves the pointer before Caps/Fn");

        h.Run(101, 150, _ => S(rx: 0.8, mute: true));
        h.Run(151, 151, _ => S(rx: 0.8));
        Check(h.CapsFn, "a short Mute press arms Caps/Fn");
        h.Run(152, 400, _ => S(rx: 0.8));
        Check(h.PointerMoves(151, 400) == 0, "Caps/Fn pauses right-stick pointer movement");

        // The left stick keeps working: modifier sector and wheel.
        var (sx, sy) = At(135, 0.8);
        h.Run(401, 450, _ => S(rx: 0.8, lx: sx, ly: sy));
        Check(h.KeyDowns(Harness.Scan(PhysicalKey.LShift), 401, 450) == 1, "the left-stick Shift sector still works while Caps/Fn is armed");
        h.Run(451, 470, _ => S(rx: 0.8));
        h.Run(471, 520, _ => S(rx: 0.8, ly: 0.9));
        Check(h.Mouse(MouseWheel, 471, 520) > 0, "the left-stick wheel still works while Caps/Fn is armed");
        h.Run(521, 540, _ => S(rx: 0.8));

        // L1 + Square is q: Caps/Fn turns it into Q, then ends and the pointer resumes.
        h.Run(541, 560, _ => S(rx: 0.8, l1: true));
        h.Run(561, 600, _ => S(rx: 0.8, l1: true, square: true));
        h.Run(601, 650, _ => S(rx: 0.8, l1: true));
        h.Run(651, 700, _ => S(rx: 0.8));
        Check(h.KeyDownWhileHeld(Harness.Scan(PhysicalKey.Q), Harness.Scan(PhysicalKey.LShift)), "Caps/Fn still converts the next letter to uppercase");
        Check(!h.CapsFn, "the converted letter ends Caps/Fn");
        Check(h.PointerMoves(651, 700) > 0, "the pointer resumes once Caps/Fn ends");

        // The next Mute press ends Caps/Fn on the press, and holding it on does not disable.
        h.Run(701, 750, _ => S(rx: 0.8, mute: true));
        h.Run(751, 800, _ => S(rx: 0.8));
        Check(h.CapsFn && h.PointerMoves(751, 800) == 0, "Caps/Fn armed again pauses the pointer again");
        h.Run(801, 801, _ => S(rx: 0.8, mute: true));
        Check(!h.CapsFn, "pressing Mute while Caps/Fn is on ends it on the press");
        h.Run(802, 4000, _ => S(rx: 0.8, mute: true));
        Check(h.Enabled && !h.CapsFn && h.PointerMoves(802, 4000) > 0,
            "holding that press past 3 s neither disables nor re-arms Caps/Fn, and the pointer moves");
        h.Run(4001, 4050, _ => S(rx: 0.8));
        Check(h.Enabled && !h.CapsFn && h.PointerMoves(4001, 4050) > 0, "releasing it leaves no Mute state");
    }

    private static void VerifyLongMuteDisablesEverythingAndAnyPressRestores() {
        var h = new Harness();
        h.Run(1, 3000, _ => S(rx: 0.8, mute: true));
        Check(h.Enabled, "Mute held for less than 3 s does not disable");
        h.Run(3001, 3001, _ => S(rx: 0.8, mute: true));
        Check(!h.Enabled, "Mute held for 3 s disables mapping");
        int count = h.EventCount;
        var (sx, sy) = At(135, 0.8);
        h.Run(3002, 3100, _ => S(rx: 0.8, mute: true));
        h.Run(3101, 3500, t => S(rx: 0.8, lx: sx, ly: sy, square: t < 3300, r3: t > 3200, l1: true, home: t < 3150, touchClick: t > 3400));
        Check(h.EventCount == count, "while disabled no controller input produces any keyboard or mouse output");
        Check(!h.Enabled, "releasing the 3 s hold keeps mapping disabled");

        h.Run(3501, 3600, _ => S());
        h.Run(3601, 3601, _ => S(rx: 0.8, mute: true));
        Check(h.Enabled && !h.CapsFn, "pressing Mute while disabled re-enables mapping on the press");
        h.Run(3602, 7000, _ => S(rx: 0.8, mute: true));
        Check(h.Enabled && !h.CapsFn, "holding that press past 3 s does not disable again");
        Check(h.PointerMoves(3602, 7000) > 0, "the right stick works again while Mute is still held");
        h.Run(7001, 7050, _ => S(rx: 0.8));
        Check(h.Enabled && !h.CapsFn, "releasing it does not arm Caps/Fn");

        // A short press restores the same way.
        h.Run(7051, 10100, _ => S(mute: true));
        Check(!h.Enabled, "a fresh 3 s hold disables again");
        h.Run(10101, 10200, _ => S());
        h.Run(10201, 10250, _ => S(mute: true));
        h.Run(10251, 10300, _ => S(rx: 0.8));
        Check(h.Enabled && !h.CapsFn && h.PointerMoves(10251, 10300) > 0, "a short press while disabled re-enables without arming Caps/Fn");
    }

    private static void VerifyR3FreezeStartsAtPhysicalPress() {
        var h = new Harness();
        h.Run(1, 100, _ => S(rx: 0.6));
        Check(h.PointerMoves(1, 100) > 0, "the pointer moves before R3");
        h.Run(101, 300, t => S(rx: 0.6, r3: t <= 200));
        double clickMs = h.FirstMouse(MouseRightDown);
        Check(clickMs >= 146 && clickMs <= 147, $"R3 still waits for the 45 ms binding window (click at {clickMs})");
        Check(h.PointerMoves(101, 205) == 0, "the pointer is frozen from the physical R3 press until 60 ms after the click");
        Check(h.PointerMoves(206, 300) > 0, "the pointer resumes after the freeze");
    }

    private static void VerifyLeftStickSectorHysteresis() {
        var h = new Harness();
        int shift = Harness.Scan(PhysicalKey.LShift), ctrl = Harness.Scan(PhysicalKey.LCtrl);
        var (cx, cy) = At(200, 0.8);
        h.Run(1, 20, _ => S(lx: cx, ly: cy));
        Check(h.KeyDowns(ctrl, 1, 20) == 1, "the lower-left sector presses Ctrl");

        // Pushing straight left jitters across the 180 degree Shift/Ctrl edge.
        h.Run(21, 220, t => { var (x, y) = At(t % 2 == 0 ? 179.6 : 180.4, 0.8); return S(lx: x, ly: y); });
        Check(h.KeyDowns(shift, 21, 220) == 0 && h.KeyUps(ctrl, 21, 220) == 0, "jitter on the Shift/Ctrl edge keeps Ctrl without flicker");

        var (sx, sy) = At(170, 0.8);
        h.Run(221, 240, _ => S(lx: sx, ly: sy));
        Check(h.KeyUps(ctrl, 221, 240) == 1 && h.KeyDowns(shift, 221, 240) == 1, "moving clearly into the Shift sector still switches immediately");

        // Radius jitter around the 0.50 entry threshold.
        h.Run(241, 440, t => { var (x, y) = At(150, t % 2 == 0 ? 0.49 : 0.51); return S(lx: x, ly: y); });
        Check(h.KeyUps(shift, 241, 440) == 0, "radius jitter around 0.50 keeps Shift held without chatter");
        var (lx, ly) = At(150, 0.40);
        h.Run(441, 460, _ => S(lx: lx, ly: ly));
        Check(h.KeyUps(shift, 441, 460) == 1, "dropping below the 0.45 exit radius releases Shift");
        var (ex, ey) = At(150, 0.48);
        h.Run(461, 500, _ => S(lx: ex, ly: ey));
        Check(h.KeyDowns(shift, 461, 500) == 0, "entering a modifier sector still needs the 0.50 radius");

        // The Ctrl/wheel edge at 245 degrees.
        h.Run(501, 520, _ => S(lx: cx, ly: cy));
        h.Run(521, 720, t => { var (x, y) = At(t % 2 == 0 ? 244.6 : 245.4, 0.8); return S(lx: x, ly: y); });
        Check(h.KeyUps(ctrl, 521, 720) == 0 && h.Mouse(MouseWheel, 521, 720) == 0, "jitter on the Ctrl/wheel edge neither releases Ctrl nor scrolls");
    }

    private static void VerifyHomeLockGoesOnlyToFirstAction() {
        var h = new Harness();
        int ctrl = Harness.Scan(PhysicalKey.LCtrl), q = Harness.Scan(PhysicalKey.Q), z = Harness.Scan(PhysicalKey.Z);
        var (cx, cy) = At(212, 0.8);
        h.Run(1, 50, _ => S(lx: cx, ly: cy));
        h.Run(51, 100, _ => S(lx: cx, ly: cy, home: true));
        h.Run(101, 119, _ => S(lx: cx, ly: cy));
        h.Run(120, 199, _ => S());
        Check(h.IsHeld(ctrl), "a short Home press locks the collected Ctrl");

        // L1 layer: Square = q, Cross = z, pressed 5 ms apart.
        h.Run(200, 219, _ => S(l1: true));
        h.Run(220, 224, _ => S(l1: true, square: true));
        h.Run(225, 239, _ => S(l1: true, square: true, cross: true));
        h.Run(240, 244, _ => S(l1: true, cross: true));
        h.Run(245, 400, _ => S(l1: true));
        Check(h.KeyDownWhileHeld(q, ctrl), "the first action after the lock consumes it as Ctrl+q");
        Check(!h.KeyDownWhileHeld(z, ctrl), "an action pressed before the first one is sent does not also receive the lock");
        Check(!h.IsHeld(ctrl), "the locked Ctrl is released once consumed");

        // Both buttons in the same HID report: both are sent in the same tick, so
        // the lock must be released between them, not on the next tick.
        var same = new Harness();
        same.Run(1, 50, _ => S(lx: cx, ly: cy));
        same.Run(51, 100, _ => S(lx: cx, ly: cy, home: true));
        same.Run(101, 119, _ => S(lx: cx, ly: cy));
        same.Run(120, 219, t => S(l1: t >= 200));
        same.Run(220, 240, _ => S(l1: true, square: true, cross: true));
        same.Run(241, 400, _ => S(l1: true));
        Check(same.KeyDownWhileHeld(q, ctrl) && !same.KeyDownWhileHeld(z, ctrl),
            "with simultaneous presses only the first position receives the locked Ctrl");
    }

    private static ControllerState S(double rx = 0, double lx = 0, double ly = 0, bool mute = false, bool l1 = false,
        bool square = false, bool cross = false, bool r3 = false, bool home = false, bool touchClick = false) =>
        new ControllerState {
            Connected = true, RX = rx, LX = lx, LY = ly, Mute = mute, L1 = l1, Square = square, Cross = cross,
            R3 = r3, Home = home, TouchClick = touchClick
        };

    // Stick coordinates for an angle measured like MapperForm.Sector (counter-clockwise from right, y down).
    private static (double X, double Y) At(double degrees, double radius) {
        double radians = degrees * Math.PI / 180.0;
        return (radius * Math.Cos(radians), -radius * Math.Sin(radians));
    }

    private static void Check(bool condition, string message) {
        if (!condition) throw new Exception("Key-logic regression: " + message);
    }

    private sealed class Harness {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type MapperType = typeof(MapperForm);
        private static readonly MethodInfo TickMethod = MapperType.GetMethod("ProcessTick", PrivateInstance);
        private readonly object _mapper = RuntimeHelpers.GetUninitializedObject(MapperType);
        private static readonly Dictionary<PhysicalKey, int> ScanCache = new();
        private readonly List<(double Time, InputInjector.INPUT Input)> _events = new();
        private readonly Dictionary<int, bool> _held = new();
        private double _now;

        internal Harness() {
            var injector = new InputInjector(input => {
                _events.Add((_now, input));
                if (input.type == 1) _held[ScanCode(input)] = (input.ki.dwFlags & 2) == 0;
                return true;
            });
            Set("_config", new Config());
            Set("_enabled", true);
            Set("_injector", injector);
            Set("_hid", new DirectHidController(() => throw new Exception("Key-logic tests must never open a device.")));
            Set("_consolePageLock", new object());
            Set("_mapping", new MappingEngine());
            Set("_runtimeReleased", true);
            Set("_printedConnectedGuide", true);
            Set("_holds", Array.CreateInstance(MapperType.GetNestedType("ButtonHold", BindingFlags.NonPublic), 8));
            Set("_prevDown", new bool[8]);
            foreach (string name in new[] { "_desiredLeftStickKeys", "_pressedLeftStickKeys", "_pendingLeftStickModifierTaps", "_accumulatedModifiers" })
                Set(name, new List<PhysicalKey>());
            foreach (string name in new[] { "_leftStickScroll", "_rightStickMouse", "_clutchButton", "_touchGesture" }) {
                FieldInfo field = MapperType.GetField(name, PrivateInstance);
                field.SetValue(_mapper, Activator.CreateInstance(field.FieldType, true));
            }
        }

        internal void Run(double from, double to, Func<double, ControllerState> state) {
            for (double t = from; t <= to; t++) {
                Set("_lastTickMs", t - 1.0);
                _now = t;
                TickMethod.Invoke(_mapper, new object[] { state(t), t });
            }
        }

        internal bool Enabled => (bool)Get("_enabled");
        internal bool CapsFn => (bool)Get("_capsFnLayerActive");
        internal int EventCount => _events.Count;
        internal bool IsHeld(int scan) => _held.TryGetValue(scan, out bool down) && down;

        internal int PointerMoves(double from, double to) => Mouse(MouseMove, from, to);
        internal int Mouse(uint flags, double from, double to) =>
            _events.Count(e => e.Input.type == 0 && e.Time >= from && e.Time <= to && (e.Input.mi.dwFlags & flags) != 0);
        internal double FirstMouse(uint flags) =>
            _events.Where(e => e.Input.type == 0 && (e.Input.mi.dwFlags & flags) != 0).Select(e => e.Time).DefaultIfEmpty(-1).First();
        internal int KeyDowns(int scan, double from, double to) => CountKeys(scan, false, from, to);
        internal int KeyUps(int scan, double from, double to) => CountKeys(scan, true, from, to);
        // Replays the output stream: was `modifier` down when `scan` was pressed?
        internal bool KeyDownWhileHeld(int scan, int modifier) {
            var held = new Dictionary<int, bool>();
            foreach (var e in _events.Where(e => e.Input.type == 1)) {
                int s = ScanCode(e.Input);
                bool up = (e.Input.ki.dwFlags & 2) != 0;
                if (s == scan && !up && held.TryGetValue(modifier, out bool m) && m) return true;
                held[s] = !up;
            }
            return false;
        }

        private int CountKeys(int scan, bool up, double from, double to) =>
            _events.Count(e => e.Input.type == 1 && e.Time >= from && e.Time <= to && ScanCode(e.Input) == scan && ((e.Input.ki.dwFlags & 2) != 0) == up);

        internal static int Scan(PhysicalKey key) {
            if (ScanCache.TryGetValue(key, out int cached)) return cached;
            int scan = -1;
            new InputInjector(input => {
                if (scan < 0) scan = ScanCode(input);
                return true;
            }).KeyDown(key);
            ScanCache[key] = scan;
            return scan;
        }

        private static int ScanCode(InputInjector.INPUT input) => input.ki.wScan | ((input.ki.dwFlags & 1) != 0 ? 0x10000 : 0);
        private object Get(string name) => MapperType.GetField(name, PrivateInstance).GetValue(_mapper);
        private void Set(string name, object value) => MapperType.GetField(name, PrivateInstance).SetValue(_mapper, value);
    }
}
