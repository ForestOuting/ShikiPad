using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

// Baseline replay: feeds identical seeded controller timelines through the real
// mapper and records every keyboard/mouse event, so the current source can be
// compared byte for byte with an earlier release (scripts/compare_baseline.ps1).
//
//   run <output> <scenariosPerMode> <ticks>
//   compare <baseline> <current>
//
// Modes:
//   0  every module random, action presses 3-40 ms (decided after release, so no
//      held keys): must match the baseline unless taps themselves changed.
//   1  Base only (no shoulders or triggers), action presses up to 1.5 s, every
//      other module random: must match unless Base keys changed.
//   2  control: like mode 0 with long presses, so held letters and cross-layer
//      takeovers occur. Only reported; it differs whenever those rules changed.
//
// Optional environment, applied identically to both builds:
//   SHIKIPAD_REPLAY_WINDOW_MS     sets ActionLayerGraceMs and ModifierBindingWindowMs,
//                                 so builds with different default windows compare.
//   SHIKIPAD_REPLAY_SKIP_HOME_MUTE=1  keeps Home and Mute released, so builds whose
//                                 Home/Mute rules differ compare on everything else.
//   SHIKIPAD_REPLAY_SKIP_STICK_CHORD=1  keeps R3 up while L3 is down, so builds whose
//                                 L3+R3 chord rules differ compare on everything else.
static class Replay {
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Type MapperType = typeof(MapperForm);
    private static readonly MethodInfo TickMethod = MapperType.GetMethod("ProcessTick", PrivateInstance);

    private static int Main(string[] args) {
        if (args.Length == 4 && args[0] == "run") {
            RunAll(args[1], int.Parse(args[2]), int.Parse(args[3]));
            return 0;
        }
        if (args.Length == 3 && args[0] == "compare") return Compare(args[1], args[2]);
        Console.Error.WriteLine("usage: run <output> <scenariosPerMode> <ticks> | compare <baseline> <current>");
        return 2;
    }

    private static void RunAll(string outputPath, int perMode, int ticks) {
        using var writer = new StreamWriter(outputPath, false, new UTF8Encoding(false));
        long events = 0;
        for (int mode = 0; mode < 3; mode++) {
            for (int scenario = 0; scenario < perMode; scenario++) {
                var generator = new Generator(new Random(1000003 * (mode + 1) + scenario), mode);
                var log = new StringBuilder();
                double now = 0;
                object mapper = NewMapper(input => {
                    if (input.type == 1) {
                        log.Append(now).Append(" K ").Append(input.ki.wScan).Append(' ').Append(input.ki.dwFlags).Append(' ').Append(input.ki.wVk).Append('\n');
                    } else {
                        log.Append(now).Append(" M ").Append(input.mi.dwFlags).Append(' ').Append(input.mi.dx).Append(' ').Append(input.mi.dy).Append(' ').Append(input.mi.mouseData).Append('\n');
                    }
                    events++;
                    return true;
                });
                for (int t = 1; t <= ticks; t++) {
                    now = t;
                    Set(mapper, "_lastTickMs", (double)(t - 1));
                    TickMethod.Invoke(mapper, new object[] { generator.At(t), (double)t });
                }
                writer.Write("=== mode " + mode + " scenario " + scenario + "\n");
                writer.Write(log.ToString());
            }
        }
        Console.WriteLine("Recorded " + events + " events: " + perMode + " scenarios x 3 modes x " + ticks + " ms.");
    }

    private static int Compare(string baselinePath, string currentPath) {
        var baseline = Load(baselinePath);
        var current = Load(currentPath);
        bool failed = false;
        for (int mode = 0; mode < 3; mode++) {
            int same = 0, differ = 0;
            long events = 0;
            string first = null;
            foreach (var entry in baseline) {
                if (!entry.Key.StartsWith("mode " + mode + " ")) continue;
                events += entry.Value.Length;
                current.TryGetValue(entry.Key, out string[] other);
                other ??= Array.Empty<string>();
                if (entry.Value.SequenceEqual(other)) { same++; continue; }
                differ++;
                if (first != null) continue;
                for (int i = 0; i < Math.Max(entry.Value.Length, other.Length); i++) {
                    string a = i < entry.Value.Length ? entry.Value[i] : "<none>";
                    string b = i < other.Length ? other[i] : "<none>";
                    if (a != b) { first = entry.Key + " event " + i + ": baseline [" + a + "] current [" + b + "]"; break; }
                }
            }
            string label = mode == 2 ? " (control, differences expected when hold rules changed)" : "";
            Console.WriteLine("mode " + mode + label + ": " + same + " identical, " + differ + " differ, " + events + " baseline events");
            if (first != null) Console.WriteLine("  first difference: " + first);
            if (mode != 2 && differ != 0) failed = true;
        }
        Console.WriteLine(failed ? "Baseline replay: behaviour changed in modes that must match." : "Baseline replay: modes 0 and 1 match the baseline.");
        return failed ? 1 : 0;
    }

    private static Dictionary<string, string[]> Load(string path) {
        var blocks = new Dictionary<string, string[]>();
        string key = null;
        var lines = new List<string>();
        foreach (string line in File.ReadLines(path)) {
            if (line.StartsWith("=== ")) {
                if (key != null) blocks[key] = lines.ToArray();
                key = line.Substring(4);
                lines.Clear();
            } else {
                lines.Add(line);
            }
        }
        if (key != null) blocks[key] = lines.ToArray();
        return blocks;
    }

    private static object NewMapper(Func<InputInjector.INPUT, bool> sink) {
        object mapper = RuntimeHelpers.GetUninitializedObject(MapperType);
        var config = new Config();
        string window = Environment.GetEnvironmentVariable("SHIKIPAD_REPLAY_WINDOW_MS");
        if (!string.IsNullOrEmpty(window)) {
            config.ActionLayerGraceMs = int.Parse(window);
            config.ModifierBindingWindowMs = int.Parse(window);
        }
        Set(mapper, "_config", config);
        Set(mapper, "_enabled", true);
        Set(mapper, "_injector", new InputInjector(sink));
        Set(mapper, "_hid", new DirectHidController(() => throw new Exception("Baseline replay must never open a device.")));
        Set(mapper, "_consolePageLock", new object());
        Set(mapper, "_mapping", new MappingEngine());
        Set(mapper, "_runtimeReleased", true);
        Set(mapper, "_printedConnectedGuide", true);
        Set(mapper, "_holds", Array.CreateInstance(MapperType.GetNestedType("ButtonHold", BindingFlags.NonPublic), 8));
        Set(mapper, "_prevDown", new bool[8]);
        foreach (string name in new[] { "_desiredLeftStickKeys", "_pressedLeftStickKeys", "_pendingLeftStickModifierTaps", "_accumulatedModifiers" })
            Set(mapper, name, new List<PhysicalKey>());
        foreach (string name in new[] { "_leftStickScroll", "_rightStickMouse", "_clutchButton", "_touchGesture" }) {
            FieldInfo field = MapperType.GetField(name, PrivateInstance);
            field.SetValue(mapper, Activator.CreateInstance(field.FieldType, true));
        }
        return mapper;
    }

    private static void Set(object mapper, string name, object value) => MapperType.GetField(name, PrivateInstance).SetValue(mapper, value);

    private static readonly bool SkipHomeMute = Environment.GetEnvironmentVariable("SHIKIPAD_REPLAY_SKIP_HOME_MUTE") == "1";
    private static readonly bool SkipStickChord = Environment.GetEnvironmentVariable("SHIKIPAD_REPLAY_SKIP_STICK_CHORD") == "1";

    private sealed class Generator {
        private readonly Random _random;
        private readonly Channel[] _actions = new Channel[8];
        private readonly Channel _l1, _r1, _l2, _r2, _home, _mute, _create, _options, _l3, _r3;
        private double _lx, _ly, _rx, _ry, _l2Value, _r2Value, _nextLeft, _nextRight, _nextTouch;
        private bool _touching, _secondFinger;
        private int _touchId = 1, _secondX, _secondY;
        private double _touchStart, _touchEnd, _x0, _y0, _x1, _y1, _clickFrom, _clickTo;

        internal Generator(Random random, int mode) {
            _random = random;
            bool longPresses = mode != 0;
            for (int i = 0; i < 8; i++) _actions[i] = new Channel(random, longPresses ? 5 : 3, longPresses ? 1500 : 40, 20, 900);
            bool layers = mode != 1;
            _l1 = new Channel(random, 30, 1500, 30, 1500, layers);
            _r1 = new Channel(random, 30, 1500, 30, 1500, layers);
            _l2 = new Channel(random, 30, 1200, 100, 2500, layers);
            _r2 = new Channel(random, 30, 1200, 100, 2500, layers);
            _home = new Channel(random, 20, 250, 300, 3000);
            _mute = new Channel(random, 20, 250, 800, 4000);
            _create = new Channel(random, 30, 900, 300, 3000);
            _options = new Channel(random, 30, 900, 300, 3000);
            _l3 = new Channel(random, 20, 400, 200, 2500);
            _r3 = new Channel(random, 20, 400, 200, 2500);
        }

        internal ControllerState At(int t) {
            var s = new ControllerState { Connected = true };
            if (t >= _nextLeft) { PickStick(out _lx, out _ly); _nextLeft = t + _random.Next(40, 400); }
            if (t >= _nextRight) { PickStick(out _rx, out _ry); _nextRight = t + _random.Next(40, 400); }
            s.LX = _lx; s.LY = _ly; s.RX = _rx; s.RY = _ry;
            s.Up = _actions[0].At(t); s.Right = _actions[1].At(t); s.Square = _actions[2].At(t); s.Triangle = _actions[3].At(t);
            s.Left = _actions[4].At(t); s.Down = _actions[5].At(t); s.Cross = _actions[6].At(t); s.Circle = _actions[7].At(t);
            s.L1 = _l1.At(t);
            s.R1 = _r1.At(t);
            s.L2 = Trigger(_l2.At(t), ref _l2Value);
            s.R2 = Trigger(_r2.At(t), ref _r2Value);
            s.Home = _home.At(t) && !SkipHomeMute;
            s.Mute = _mute.At(t) && !SkipHomeMute;
            s.Create = _create.At(t);
            s.Options = _options.At(t);
            s.L3 = _l3.At(t);
            s.R3 = _r3.At(t) && !(SkipStickChord && s.L3);
            Touch(t, s);
            return s;
        }

        private double Trigger(bool down, ref double value) {
            if (!down) value = 0;
            else if (value == 0) value = Pick(0.2, 0.3, 0.6, 1.0);
            return value;
        }

        private void Touch(int t, ControllerState s) {
            if (!_touching && t >= _nextTouch) {
                _touching = true;
                _touchStart = t;
                _touchEnd = t + _random.Next(60, 900);
                _x0 = _random.Next(0, 1920); _y0 = _random.Next(0, 1080);
                _x1 = Math.Clamp(_x0 + _random.Next(-700, 700), 0, 1919); _y1 = Math.Clamp(_y0 + _random.Next(-500, 500), 0, 1079);
                if (_random.Next(3) == 0) { _x1 = _x0; _y1 = _y0; }
                _clickFrom = _random.Next(2) == 0 ? _touchStart + _random.Next(0, 100) : double.MaxValue;
                _clickTo = _clickFrom + _random.Next(30, 300);
                _secondFinger = _random.Next(5) == 0;
                _secondX = _random.Next(0, 1920); _secondY = _random.Next(0, 1080);
                _touchId = (_touchId + 2) & 0x7F;
            }
            if (_touching && t > _touchEnd) { _touching = false; _nextTouch = t + _random.Next(100, 2500); }
            if (!_touching) return;
            double k = (t - _touchStart) / Math.Max(1, _touchEnd - _touchStart);
            s.Touch1Active = true; s.Touch1Id = _touchId;
            s.Touch1X = (int)(_x0 + (_x1 - _x0) * k); s.Touch1Y = (int)(_y0 + (_y1 - _y0) * k);
            s.TouchCount = 1;
            if (_secondFinger) {
                s.Touch2Active = true; s.Touch2Id = _touchId + 1; s.Touch2X = _secondX; s.Touch2Y = _secondY; s.TouchCount = 2;
            }
            s.TouchClick = t >= _clickFrom && t <= _clickTo;
        }

        private void PickStick(out double x, out double y) {
            if (_random.Next(3) == 0) { x = 0; y = 0; return; }
            double angle = _random.NextDouble() * Math.PI * 2, radius = Pick(0.2, 0.35, 0.48, 0.55, 0.8, 1.0);
            x = radius * Math.Cos(angle);
            y = -radius * Math.Sin(angle);
        }

        private double Pick(params double[] values) => values[_random.Next(values.Length)];
    }

    // A button that alternates between random-length presses and gaps.
    private sealed class Channel {
        private readonly Random _random;
        private readonly int _pressMin, _pressMax, _gapMin, _gapMax;
        private readonly bool _enabled;
        private double _from, _to;

        internal Channel(Random random, int pressMin, int pressMax, int gapMin, int gapMax, bool enabled = true) {
            _random = random; _pressMin = pressMin; _pressMax = pressMax; _gapMin = gapMin; _gapMax = gapMax; _enabled = enabled;
            _from = random.Next(gapMin, gapMax);
            _to = _from + random.Next(pressMin, pressMax + 1);
        }

        internal bool At(int t) {
            if (!_enabled) return false;
            if (t > _to) {
                _from = _to + _random.Next(_gapMin, _gapMax);
                _to = _from + _random.Next(_pressMin, _pressMax + 1);
            }
            return t >= _from && t <= _to;
        }
    }
}
