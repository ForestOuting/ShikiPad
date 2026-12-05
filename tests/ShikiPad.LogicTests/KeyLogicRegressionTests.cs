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
        VerifyHeldLettersRepeatLikeAKeyboard();
        VerifyModifiersStayIndependentOfHeldLetters();
        VerifyBaseKeysRepeatAndYieldToOtherLayers();
        VerifyTouchpadDeleteAndBackspaceRepeat();
        VerifyKeyRepeatFollowsWindows();
        Console.WriteLine("Key logic: Mute pause/disable, R3 freeze, left-stick hysteresis, Home lock ownership, held letters and Base keys passed.");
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

    private static void VerifyHeldLettersRepeatLikeAKeyboard() {
        int w = Harness.Scan(PhysicalKey.W), d = Harness.Scan(PhysicalKey.D), p = Harness.Scan(PhysicalKey.P), o = Harness.Scan(PhysicalKey.O);

        // L1 layer: Up = w, Right = d. Hold W, then add D: same layer, so neither interrupts the other.
        var h = new Harness();
        h.Run(1, 49, _ => S(l1: true));
        h.Run(50, 1400, t => S(l1: true, up: true, right: t >= 700));
        var wd = h.KeyDownTimes(w);
        Check(wd.Count >= 3 && wd[0] >= 95 && wd[0] <= 96, "W goes down at its 45 ms decision");
        Check(wd[1] - wd[0] == 500 && wd[2] - wd[1] >= 33 && wd[2] - wd[1] <= 34, "W repeats like a keyboard: after 500 ms, then every 33.3 ms");
        Check(wd.Count >= 26 && wd[25] - wd[1] >= 799 && wd[25] - wd[1] <= 801,
            "the repeat runs on a fixed schedule: 24 repeats take 800 ms (30 per second), tick jitter does not add up");
        var dd = h.KeyDownTimes(d);
        Check(dd.Count >= 2 && dd[0] >= 745 && dd[0] <= 746 && dd[1] - dd[0] == 500, "D goes down at its decision and repeats");
        var wAfter = wd.Where(x => x >= dd[0]).ToList();
        Check(wAfter.Count >= 15 && wAfter.Zip(wAfter.Skip(1), (a, b) => b - a).All(gap => gap == 33 || gap == 34),
            "pressing D does not interrupt W: W keeps repeating every 33.3 ms");
        Check(h.KeyDowns(w, 1250, 1400) >= 4 && h.KeyDowns(d, 1250, 1400) >= 4, "W and D both repeat at the same time");
        Check(h.KeyUps(w, 1, 1400) == 0 && h.IsHeld(w) && h.IsHeld(d), "W and D are both held down together");
        h.Run(1401, 1500, _ => S(l1: true, right: true));
        Check(h.KeyUps(w, 1401, 1401) == 1 && !h.IsHeld(w), "releasing Up releases W at once");
        Check(h.IsHeld(d) && h.KeyDowns(d, 1401, 1500) >= 2, "D keeps going on its own");
        h.Run(1501, 1550, _ => S());
        Check(!h.IsHeld(d), "releasing Right releases D");

        // Hold W in L1, switch to R1, then press Right (p in R1).
        var s = new Harness();
        s.Run(1, 49, _ => S(l1: true));
        s.Run(50, 800, _ => S(l1: true, up: true));
        s.Run(801, 1000, _ => S(up: true));
        s.Run(1001, 1100, _ => S(r1: true, up: true));
        Check(s.KeyDowns(w, 801, 1100) >= 8 && s.KeyUps(w, 1, 1100) == 0,
            "switching shoulders alone neither releases W nor stops its repeat: the layer was decided at the press");
        s.Run(1101, 1800, _ => S(r1: true, up: true, right: true));
        var pd = s.KeyDownTimes(p);
        Check(pd.Count >= 2 && pd[0] >= 1146 && pd[0] <= 1147 && pd[1] - pd[0] == 500, "P goes down and repeats");
        Check(s.KeyUps(w, 1, pd[0] - 1) == 0 && s.KeyUps(w, pd[0], pd[0]) == 1 && !s.KeyDownWhileHeld(p, w),
            "the R1 key cancels W: W goes up at P's decision, before P goes down");
        Check(!s.IsHeld(w) && s.IsHeld(p) && s.KeyDowns(w, pd[0], 1800) == 0, "W is released and no longer repeats");
        s.Run(1801, 2200, _ => S(r1: true, up: true));
        Check(!s.IsHeld(p) && !s.IsHeld(w) && s.KeyDowns(w, 1801, 2200) == 0 && s.KeyDowns(o, 1801, 2200) == 0,
            "releasing P brings nothing back while Up is still held");
        s.Run(2201, 2250, _ => S(r1: true));
        Check(s.KeyUps(w, 2201, 2250) == 0 && s.KeyDowns(o, 2201, 2250) == 0, "releasing Up after the cancel sends nothing");
        s.Run(2251, 2400, _ => S(r1: true, up: true));
        Check(s.KeyDowns(o, 2296, 2297) == 1 && s.IsHeld(o) && s.KeyDowns(w, 2201, 2400) == 0, "pressing Up again in R1 is a new O");

        // A Base key is another layer too: Right arrow cancels W from L1.
        var b = new Harness();
        int arrowRight = Harness.Scan(PhysicalKey.ArrowRight);
        b.Run(1, 49, _ => S(l1: true));
        b.Run(50, 800, _ => S(l1: true, up: true));
        b.Run(801, 900, _ => S(up: true));
        Check(b.IsHeld(w) && b.KeyDowns(w, 801, 900) >= 3, "releasing L1 alone keeps W held and repeating");
        b.Run(901, 1100, _ => S(up: true, right: true));
        var rd = b.KeyDownTimes(arrowRight);
        Check(rd.Count >= 1 && rd[0] >= 946 && rd[0] <= 947 && b.KeyUps(w, rd[0], rd[0]) == 1, "the Base Right arrow cancels W at its decision");
        Check(!b.IsHeld(w) && b.IsHeld(arrowRight) && b.KeyDowns(w, rd[0], 1100) == 0, "W stays released while the arrow is held");

        // Punctuation from another layer cancels too. R1 + L1: Right = ','.
        var pc = new Harness();
        int comma = Harness.Scan(PhysicalKey.Comma);
        pc.Run(1, 49, _ => S(l1: true));
        pc.Run(50, 800, _ => S(l1: true, up: true));
        pc.Run(801, 900, _ => S(up: true));
        pc.Run(901, 949, _ => S(l1: true, r1: true, up: true));
        pc.Run(950, 1200, _ => S(l1: true, r1: true, up: true, right: true));
        Check(pc.KeyDowns(comma, 950, 1200) == 1 && pc.KeyUps(w, 995, 996) == 1 && !pc.IsHeld(w) && pc.KeyDowns(w, 997, 1200) == 0,
            "the R1+L1 comma taps once and cancels W");

        // Same-layer keys never cancel, and neither do sticks or the touchpad.
        var n = new Harness();
        var (wx, wy) = At(270, 0.9);
        n.Run(1, 49, _ => S(l1: true));
        n.Run(50, 700, _ => S(l1: true, up: true));
        n.Run(701, 800, t => S(l1: true, up: true, rx: 0.8, touchClick: t <= 740, lx: t > 750 ? wx : 0, ly: t > 750 ? wy : 0));
        n.Run(801, 1000, _ => S(l1: true, up: true));
        Check(n.KeyUps(w, 1, 1000) == 0 && n.IsHeld(w) && n.KeyDowns(w, 801, 1000) >= 5,
            "the right stick, the left-stick wheel and a touchpad click leave W held and repeating");

        // A quick tap of a same-layer letter does not interrupt W either.
        var tap = new Harness();
        int q = Harness.Scan(PhysicalKey.Q);
        tap.Run(1, 49, _ => S(l1: true));
        tap.Run(50, 700, _ => S(l1: true, up: true));
        tap.Run(701, 710, _ => S(l1: true, up: true, square: true));
        tap.Run(711, 1200, _ => S(l1: true, up: true));
        Check(tap.KeyDowns(q, 746, 746) == 1 && tap.KeyUps(q, 746, 746) == 1, "a quick letter press stays one complete tap");
        Check(tap.KeyDowns(w, 747, 1200) >= 12 && tap.KeyUps(w, 1, 1200) == 0 && tap.IsHeld(w), "W keeps repeating through the tapped q");

        // Punctuation keeps its single virtual tap. R1 + L1: Right = ','.
        var c = new Harness();
        c.Run(1, 49, _ => S(l1: true, r1: true));
        c.Run(50, 900, _ => S(l1: true, r1: true, right: true));
        Check(c.KeyDowns(comma, 1, 900) == 1 && c.KeyUps(comma, 1, 900) == 1 && !c.IsHeld(comma),
            "punctuation stays one virtual tap however long it is held");

        // Disabling with Mute releases a held letter and stops its repeat.
        var m = new Harness();
        m.Run(1, 49, _ => S(l1: true));
        m.Run(50, 200, _ => S(l1: true, up: true));
        m.Run(201, 3300, _ => S(l1: true, up: true, mute: true));
        Check(!m.Enabled && !m.IsHeld(w), "disabling with Mute releases a held letter");
        Check(m.KeyDowns(w, m.KeyUpTime(w), 3300) == 0, "no repeat follows while disabled");
    }

    private static void VerifyModifiersStayIndependentOfHeldLetters() {
        int w = Harness.Scan(PhysicalKey.W), shift = Harness.Scan(PhysicalKey.LShift), ctrl = Harness.Scan(PhysicalKey.LCtrl);
        var (sx, sy) = At(135, 0.8);

        // Left-stick Shift + held W, then let go of Shift, then push it again.
        var g = new Harness();
        g.Run(1, 49, _ => S(l1: true, lx: sx, ly: sy));
        g.Run(50, 800, _ => S(l1: true, up: true, lx: sx, ly: sy));
        int under = g.KeyDownsUnder(w, shift, true, 1, 800);
        Check(under >= 3 && under == g.KeyDowns(w, 1, 800) && g.IsHeld(w) && g.IsHeld(shift) && g.KeyUps(shift, 1, 800) == 0,
            "Shift+W: both stay down and every W repeat is under Shift");
        g.Run(801, 1200, _ => S(l1: true, up: true));
        Check(g.KeyUps(shift, 801, 810) == 1 && !g.IsHeld(shift), "letting go of the stick releases Shift at once, although W is held");
        Check(g.KeyUps(w, 801, 1200) == 0 && g.IsHeld(w), "W is not interrupted");
        Check(g.KeyDownsUnder(w, shift, false, 801, 1200) >= 10 && g.KeyDownsUnder(w, shift, true, 801, 1200) == 0,
            "W keeps repeating, now lowercase");
        g.Run(1201, 1400, _ => S(l1: true, up: true, lx: sx, ly: sy));
        Check(g.IsHeld(shift) && g.KeyDownsUnder(w, shift, true, 1211, 1400) >= 5, "pushing Shift again makes the repeat uppercase again");
        g.Run(1401, 1450, _ => S(l1: true, lx: sx, ly: sy));
        Check(!g.IsHeld(w) && g.IsHeld(shift), "releasing W leaves the stick's Shift down");
        g.Run(1451, 1500, _ => S(l1: true));
        Check(!g.IsHeld(shift), "releasing the stick releases Shift");

        // A Shift flicked within the 45 ms window still applies to the first W only.
        var f = new Harness();
        f.Run(1, 19, _ => S(l1: true, lx: sx, ly: sy));
        f.Run(20, 30, _ => S(l1: true, up: true, lx: sx, ly: sy));
        f.Run(31, 700, _ => S(l1: true, up: true));
        var fw = f.KeyDownTimes(w);
        Check(fw.Count >= 2 && fw[0] >= 65 && fw[0] <= 66 && f.KeyDownsUnder(w, shift, true, fw[0], fw[0]) == 1,
            "a Shift bound in the 45 ms window still applies to the first W");
        Check(!f.IsHeld(shift) && f.IsHeld(w) && f.KeyDownsUnder(w, shift, true, fw[0] + 1, 700) == 0,
            "after the first W the bound Shift is up again and W repeats lowercase");

        // Caps/Fn: the first W is uppercase, Caps/Fn ends, and the held W repeats lowercase.
        var c = new Harness();
        c.Run(1, 30, _ => S(l1: true, mute: true));
        c.Run(31, 49, _ => S(l1: true));
        Check(c.CapsFn, "a short Mute press arms Caps/Fn");
        c.Run(50, 700, _ => S(l1: true, up: true));
        var cw = c.KeyDownTimes(w);
        Check(!c.CapsFn && cw.Count >= 2 && c.KeyDownsUnder(w, shift, true, cw[0], cw[0]) == 1,
            "Caps/Fn: the first W is uppercase and Caps/Fn then ends");
        Check(!c.IsHeld(shift) && c.IsHeld(w) && c.KeyDownsUnder(w, shift, true, cw[0] + 1, 700) == 0, "the held W then repeats lowercase");

        // Home lock: the locked Ctrl wraps only the first W and is then released.
        var (cx, cy) = At(212, 0.8);
        var k = new Harness();
        k.Run(1, 50, _ => S(lx: cx, ly: cy));
        k.Run(51, 100, _ => S(lx: cx, ly: cy, home: true));
        k.Run(101, 119, _ => S(lx: cx, ly: cy));
        k.Run(120, 199, _ => S());
        Check(k.IsHeld(ctrl), "a short Home press locks the collected Ctrl");
        k.Run(200, 219, _ => S(l1: true));
        k.Run(220, 900, _ => S(l1: true, up: true));
        var kw = k.KeyDownTimes(w);
        Check(kw.Count >= 2 && k.KeyDownsUnder(w, ctrl, true, kw[0], kw[0]) == 1, "the locked Ctrl applies to the first W");
        Check(!k.IsHeld(ctrl) && k.IsHeld(w) && k.KeyDownsUnder(w, ctrl, true, kw[0] + 1, 900) == 0,
            "the lock is consumed: Ctrl is released and the held W repeats plain");

        // A persistent Home lock (Home tapped with nothing collected) stays down:
        // every W press and repeat is under Ctrl until Home is tapped again.
        var pk = new Harness();
        pk.Run(1, 49, _ => S());
        pk.Run(50, 100, _ => S(home: true));
        pk.Run(101, 149, _ => S());
        pk.Run(150, 200, _ => S(lx: cx, ly: cy));
        pk.Run(201, 249, _ => S());
        pk.Run(250, 299, _ => S(l1: true));
        pk.Run(300, 1300, _ => S(l1: true, up: true));
        int pw = pk.KeyDowns(w, 1, 1300);
        Check(pw >= 10 && pk.KeyDownsUnder(w, ctrl, true, 1, 1300) == pw && pk.IsHeld(ctrl) && pk.IsHeld(w) && pk.KeyUps(ctrl, 1, 1300) == 0,
            "a persistent lock: every W press and repeat is under Ctrl and Ctrl stays down");
        pk.Run(1301, 1350, _ => S(l1: true, up: true, home: true));
        pk.Run(1351, 1650, _ => S(l1: true, up: true));
        Check(!pk.IsHeld(ctrl) && pk.IsHeld(w) && pk.KeyDownsUnder(w, ctrl, false, 1361, 1650) >= 5,
            "tapping Home again unlocks Ctrl and W keeps repeating plain");
    }

    private static void VerifyBaseKeysRepeatAndYieldToOtherLayers() {
        int w = Harness.Scan(PhysicalKey.W), d = Harness.Scan(PhysicalKey.D), p = Harness.Scan(PhysicalKey.P), q = Harness.Scan(PhysicalKey.Q);
        int arrowUp = Harness.Scan(PhysicalKey.ArrowUp), space = Harness.Scan(PhysicalKey.Space), tab = Harness.Scan(PhysicalKey.Tab);
        int shift = Harness.Scan(PhysicalKey.LShift), ctrl = Harness.Scan(PhysicalKey.LCtrl);
        var (sx, sy) = At(135, 0.8);

        // The eight Base keys (four arrows, four face buttons) follow one rule,
        // exactly like letters: down at the decision, held while the button is
        // held, repeating like a keyboard key. Modifiers stay their own modules.
        var (cx, cy) = At(212, 0.8);
        var baseKeys = new (PhysicalKey Key, Func<ControllerState, ControllerState> Press)[] {
            (PhysicalKey.ArrowUp, st => { st.Up = true; return st; }), (PhysicalKey.ArrowRight, st => { st.Right = true; return st; }),
            (PhysicalKey.ArrowDown, st => { st.Down = true; return st; }), (PhysicalKey.ArrowLeft, st => { st.Left = true; return st; }),
            (PhysicalKey.Tab, st => { st.Square = true; return st; }), (PhysicalKey.Escape, st => { st.Triangle = true; return st; }),
            (PhysicalKey.Space, st => { st.Cross = true; return st; }), (PhysicalKey.Enter, st => { st.Circle = true; return st; }),
        };
        foreach (var bk in baseKeys) {
            int scan = Harness.Scan(bk.Key);
            string name = "Base " + bk.Key;

            var f = new Harness();
            f.Run(1, 49, _ => S());
            f.Run(50, 1500, _ => bk.Press(S()));
            var fd = f.KeyDownTimes(scan);
            Check(fd.Count >= 20 && fd[0] >= 95 && fd[0] <= 96 && fd[1] - fd[0] == 500 &&
                fd.Skip(1).Zip(fd.Skip(2), (x, y) => y - x).All(gap => gap == 33 || gap == 34),
                $"{name} goes down at its decision and repeats like a keyboard key");
            Check(f.KeyUps(scan, 1, 1500) == 0 && f.IsHeld(scan), $"{name} stays down while held");
            f.Run(1501, 1550, _ => S());
            Check(f.KeyUps(scan, 1501, 1501) == 1 && !f.IsHeld(scan) && f.KeyDowns(scan, 1501, 1550) == 0, $"releasing {name} ends it");

            // A quick press released before its decision is still one press and release.
            var qt = new Harness();
            qt.Run(1, 49, _ => S());
            qt.Run(50, 70, _ => bk.Press(S()));
            qt.Run(71, 400, _ => S());
            Check(qt.KeyDowns(scan, 1, 400) == 1 && qt.KeyUps(scan, 1, 400) == 1 && !qt.IsHeld(scan), $"a quick press is one {name}");

            // Live stick modifier: the stick's Shift is its own module, so every repeat is under it while it is held.
            var sh = new Harness();
            sh.Run(1, 49, _ => S(lx: sx, ly: sy));
            sh.Run(50, 1000, _ => bk.Press(S(lx: sx, ly: sy)));
            int shifted = sh.KeyDowns(scan, 1, 1000);
            Check(shifted >= 10 && sh.KeyDownsUnder(scan, shift, true, 1, 1000) == shifted && sh.IsHeld(scan) && sh.IsHeld(shift),
                $"stick Shift + {name}: every press and repeat is under the stick's Shift");
            sh.Run(1001, 1300, _ => bk.Press(S()));
            Check(!sh.IsHeld(shift) && sh.KeyDownsUnder(scan, shift, false, 1011, 1300) >= 5 && sh.IsHeld(scan),
                $"letting go of the stick releases Shift and {name} keeps repeating plain");
            sh.Run(1301, 1350, _ => S());
            Check(!sh.IsHeld(scan) && sh.KeyUps(scan, 1301, 1301) == 1 && sh.KeyUps(shift, 1301, 1350) == 0, $"releasing the button releases {name} only");

            // A Shift flicked within the 45 ms window is a one-time trigger: it wraps the first press only.
            var fl = new Harness();
            fl.Run(1, 19, _ => S(lx: sx, ly: sy));
            fl.Run(20, 30, _ => bk.Press(S(lx: sx, ly: sy)));
            fl.Run(31, 900, _ => bk.Press(S()));
            var fld = fl.KeyDownTimes(scan);
            Check(fld.Count >= 2 && fl.KeyDownsUnder(scan, shift, true, fld[0], fld[0]) == 1, $"a Shift bound in the 45 ms window applies to the first {name}");
            Check(!fl.IsHeld(shift) && fl.IsHeld(scan) && fl.KeyDownsUnder(scan, shift, true, fld[0] + 1, 900) == 0,
                $"after the first {name} the bound Shift is up again and the repeats are plain");

            // A one-shot Home lock (Ctrl collected, then Home tapped) triggers once: it wraps the first press and is released.
            var lk = new Harness();
            lk.Run(1, 50, _ => S(lx: cx, ly: cy));
            lk.Run(51, 100, _ => S(lx: cx, ly: cy, home: true));
            lk.Run(101, 119, _ => S(lx: cx, ly: cy));
            lk.Run(120, 199, _ => S());
            lk.Run(200, 1200, _ => bk.Press(S()));
            var td = lk.KeyDownTimes(scan);
            Check(td.Count >= 10 && lk.KeyDownsUnder(scan, ctrl, true, td[0], td[0]) == 1, $"the one-shot locked Ctrl applies to the first {name}");
            Check(!lk.IsHeld(ctrl) && lk.IsHeld(scan) && lk.KeyDownsUnder(scan, ctrl, true, td[0] + 1, 1200) == 0,
                $"the one-shot lock is consumed: Ctrl is released and the held {name} repeats plain");
            lk.Run(1201, 1250, _ => S());
            Check(!lk.IsHeld(scan) && !lk.IsHeld(ctrl), $"releasing the button releases {name}");

            // A persistent Home lock (Home tapped with nothing collected, then Ctrl collected) stays
            // down: every press and repeat is under it until Home is tapped again.
            var pl = new Harness();
            pl.Run(1, 49, _ => S());
            pl.Run(50, 100, _ => S(home: true));
            pl.Run(101, 149, _ => S());
            pl.Run(150, 200, _ => S(lx: cx, ly: cy));
            pl.Run(201, 249, _ => S());
            Check(pl.IsHeld(ctrl), "a persistent Home lock keeps the collected Ctrl down");
            pl.Run(250, 1250, _ => bk.Press(S()));
            int locked = pl.KeyDowns(scan, 1, 1250);
            Check(locked >= 10 && pl.KeyDownsUnder(scan, ctrl, true, 1, 1250) == locked && pl.IsHeld(ctrl) && pl.IsHeld(scan) && pl.KeyUps(ctrl, 1, 1250) == 0,
                $"a persistent lock: every {name} press and repeat is under Ctrl and Ctrl stays down");
            pl.Run(1251, 1300, _ => bk.Press(S(home: true)));
            pl.Run(1301, 1600, _ => bk.Press(S()));
            Check(!pl.IsHeld(ctrl) && pl.IsHeld(scan) && pl.KeyDownsUnder(scan, ctrl, false, 1311, 1600) >= 5,
                $"tapping Home again unlocks Ctrl and {name} keeps repeating plain");
            pl.Run(1601, 1650, _ => S());
            Check(!pl.IsHeld(scan) && !pl.IsHeld(ctrl), $"releasing the button releases {name}");

            // Holding Home keeps the collected Ctrl down for as long as Home is held.
            var mh = new Harness();
            mh.Run(1, 49, _ => S());
            mh.Run(50, 100, _ => S(home: true));
            mh.Run(101, 150, _ => S(home: true, lx: cx, ly: cy));
            mh.Run(151, 199, _ => S(home: true));
            Check(mh.IsHeld(ctrl), "holding Home keeps the collected Ctrl down");
            mh.Run(200, 1200, _ => bk.Press(S(home: true)));
            int held = mh.KeyDowns(scan, 1, 1200);
            Check(held >= 10 && mh.KeyDownsUnder(scan, ctrl, true, 1, 1200) == held && mh.IsHeld(ctrl),
                $"while Home is held every {name} press and repeat is under Ctrl");
            mh.Run(1201, 1500, _ => bk.Press(S()));
            Check(!mh.IsHeld(ctrl) && mh.IsHeld(scan) && mh.KeyDownsUnder(scan, ctrl, false, 1211, 1500) >= 5,
                $"letting go of Home releases Ctrl and {name} keeps repeating plain");
        }

        // A held Base arrow is cancelled by a key from another layer (L1 Right = d).
        var a = new Harness();
        a.Run(1, 49, _ => S());
        a.Run(50, 800, _ => S(up: true));
        a.Run(801, 900, _ => S(l1: true, up: true));
        Check(a.IsHeld(arrowUp) && a.KeyDowns(arrowUp, 801, 900) >= 1, "pressing L1 alone keeps the arrow held and repeating");
        a.Run(901, 1100, _ => S(l1: true, up: true, right: true));
        var dd = a.KeyDownTimes(d);
        Check(dd.Count == 1 && dd[0] >= 946 && dd[0] <= 947 && a.KeyUps(arrowUp, dd[0], dd[0]) == 1 && !a.KeyDownWhileHeld(d, arrowUp),
            "the L1 key cancels the arrow: ArrowUp goes up at D's decision, before D goes down");
        Check(!a.IsHeld(arrowUp) && a.IsHeld(d) && a.KeyDowns(arrowUp, dd[0], 1100) == 0, "the arrow stops repeating and stays up");
        a.Run(1101, 1300, _ => S(l1: true, up: true));
        Check(!a.IsHeld(d) && a.KeyDowns(arrowUp, 1101, 1300) == 0 && a.KeyDowns(w, 1101, 1300) == 0, "with Up still held nothing comes back");
        a.Run(1301, 1350, _ => S(l1: true));
        a.Run(1351, 1500, _ => S(l1: true, up: true));
        Check(a.KeyDowns(w, 1396, 1397) == 1 && a.KeyDowns(arrowUp, 1301, 1500) == 0, "pressing Up again in L1 is a new W");

        // A repeating face button is cancelled the same way (R1 Right = p).
        var sp = new Harness();
        sp.Run(1, 49, _ => S());
        sp.Run(50, 700, _ => S(cross: true));
        sp.Run(701, 800, _ => S(r1: true, cross: true));
        Check(sp.IsHeld(space) && sp.KeyDowns(space, 701, 800) >= 2, "pressing R1 alone keeps Space held and repeating");
        sp.Run(801, 1100, _ => S(r1: true, cross: true, right: true));
        var pd = sp.KeyDownTimes(p);
        Check(pd.Count == 1 && sp.KeyUps(space, pd[0], pd[0]) == 1 && !sp.KeyDownWhileHeld(p, space) && !sp.IsHeld(space) &&
            sp.KeyDowns(space, pd[0], 1100) == 0, "the R1 key cancels the repeating Space before P goes down");
        sp.Run(1101, 1200, _ => S(r1: true, cross: true));
        Check(sp.KeyDowns(space, 1101, 1200) == 0, "with Cross still held Space does not come back");

        // A held arrow under the stick's Shift is cancelled like any held key; the stick's Shift stays down.
        var bp = new Harness();
        bp.Run(1, 49, _ => S(lx: sx, ly: sy));
        bp.Run(50, 800, _ => S(lx: sx, ly: sy, up: true));
        Check(bp.IsHeld(arrowUp) && bp.IsHeld(shift) && bp.KeyUps(arrowUp, 1, 800) == 0, "stick Shift + Up: Up is held under the stick's Shift");
        bp.Run(801, 900, _ => S(lx: sx, ly: sy, l1: true, up: true));
        bp.Run(901, 1400, _ => S(lx: sx, ly: sy, l1: true, up: true, square: true));
        var qd = bp.KeyDownTimes(q);
        Check(qd.Count >= 1 && qd[0] >= 946 && qd[0] <= 947 && bp.KeyUps(arrowUp, qd[0], qd[0]) == 1 &&
            bp.KeyDowns(arrowUp, qd[0], 1400) == 0 && !bp.IsHeld(arrowUp), "the L1 key cancels the held Up");
        Check(bp.IsHeld(shift) && bp.KeyUps(shift, qd[0], 1400) == 0, "cancelling releases Up only: the stick's Shift stays down");

        // Cancelling a Shift + Space hold releases Space only: the stick's Shift is its own module.
        var kh = new Harness();
        kh.Run(1, 49, _ => S(lx: sx, ly: sy));
        kh.Run(50, 700, _ => S(lx: sx, ly: sy, cross: true));
        kh.Run(701, 800, _ => S(lx: sx, ly: sy, l1: true, cross: true));
        kh.Run(801, 1100, _ => S(lx: sx, ly: sy, l1: true, cross: true, right: true));
        var kd = kh.KeyDownTimes(d);
        Check(kd.Count >= 1 && kh.KeyUps(space, kd[0], kd[0]) == 1 && !kh.IsHeld(space) && kh.IsHeld(shift) && kh.KeyUps(shift, 1, 1100) == 0,
            "an L1 key cancels Space while the stick's Shift stays down");
    }

    // Touchpad left-zone Delete and right-zone Backspace repeat like keyboard keys; Caps Lock never repeats.
    private static void VerifyTouchpadDeleteAndBackspaceRepeat() {
        static ControllerState Touch(int x, bool click) => new ControllerState {
            Connected = true, Touch1Active = true, Touch1Id = 5, Touch1X = x, Touch1Y = 500, TouchCount = 1, TouchClick = click
        };
        foreach (var (x, key) in new[] { (100, PhysicalKey.Delete), (1800, PhysicalKey.Backspace) }) {
            var h = new Harness();
            int scan = Harness.Scan(key);
            h.Run(1, 49, _ => S());
            h.Run(50, 60, _ => Touch(x, false));
            h.Run(61, 1300, _ => Touch(x, true));
            var kd = h.KeyDownTimes(scan);
            Check(kd.Count >= 20 && kd[0] == 61 && kd[1] - kd[0] == 500 && kd.Skip(1).Zip(kd.Skip(2), (a, b) => b - a).All(gap => gap == 33 || gap == 34),
                $"touchpad {key} goes down on the press and repeats like a keyboard key");
            h.Run(1301, 1350, _ => S());
            Check(!h.IsHeld(scan) && h.KeyUps(scan, 1301, 1301) == 1, $"releasing the touchpad releases {key}");
        }
        var c = new Harness();
        int caps = Harness.Scan(PhysicalKey.CapsLock);
        c.Run(1, 49, _ => S());
        c.Run(50, 60, _ => Touch(960, false));
        c.Run(61, 1300, _ => Touch(960, true));
        Check(c.KeyDowns(caps, 1, 1300) == 1, "touchpad Caps Lock still never repeats");
    }

    private static void VerifyKeyRepeatFollowsWindows() {
        Check(MapperForm.WindowsKeyRepeatDelayMs(0) == 250 && MapperForm.WindowsKeyRepeatDelayMs(1) == 500 &&
            MapperForm.WindowsKeyRepeatDelayMs(3) == 1000, "Windows repeat delay 0..3 maps to 250..1000 ms");
        Check(Math.Abs(MapperForm.WindowsKeyRepeatIntervalMs(31) - 1000.0 / 30.0) < 1e-9 &&
            Math.Abs(MapperForm.WindowsKeyRepeatIntervalMs(0) - 400.0) < 1e-9, "Windows repeat rate 31 is 30 per second, 0 is 2.5 per second");

        // The default configuration follows the live Windows keyboard setting.
        uint delaySetting = 1;
        NativeMethods.SystemParametersInfo(0x0016, 0, ref delaySetting, 0);
        var h = new Harness(followWindows: true);
        int w = Harness.Scan(PhysicalKey.W);
        h.Run(1, 49, _ => S(l1: true));
        h.Run(50, 1300, _ => S(l1: true, up: true));
        var wd = h.KeyDownTimes(w);
        Check(wd.Count >= 2 && wd[1] - wd[0] == MapperForm.WindowsKeyRepeatDelayMs(delaySetting), "by default the repeat delay is the Windows keyboard delay");
    }

    private static ControllerState S(double rx = 0, double lx = 0, double ly = 0, bool mute = false, bool l1 = false,
        bool square = false, bool cross = false, bool r3 = false, bool home = false, bool touchClick = false,
        bool up = false, bool right = false, bool r1 = false, bool triangle = false, bool circle = false,
        bool down = false, bool left = false) =>
        new ControllerState {
            Connected = true, RX = rx, LX = lx, LY = ly, Mute = mute, L1 = l1, Square = square, Cross = cross,
            R3 = r3, Home = home, TouchClick = touchClick, Up = up, Right = right, R1 = r1, Triangle = triangle, Circle = circle,
            Down = down, Left = left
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

        // Tests pin the Windows default (500 ms, 30 per second) unless they check the live setting.
        internal Harness(bool followWindows = false) {
            var injector = new InputInjector(input => {
                _events.Add((_now, input));
                if (input.type == 1) _held[ScanCode(input)] = (input.ki.dwFlags & 2) == 0;
                return true;
            });
            Set("_config", followWindows ? new Config() : new Config { KeyRepeatDelayMs = 500, KeyRepeatIntervalMs = 1000.0 / 30.0 });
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
        internal List<double> KeyDownTimes(int scan) =>
            _events.Where(e => e.Input.type == 1 && ScanCode(e.Input) == scan && (e.Input.ki.dwFlags & 2) == 0).Select(e => e.Time).ToList();
        internal double KeyUpTime(int scan) =>
            _events.Where(e => e.Input.type == 1 && ScanCode(e.Input) == scan && (e.Input.ki.dwFlags & 2) != 0).Select(e => e.Time).DefaultIfEmpty(-1).First();
        // Replays the output stream: KeyDowns of `scan` in [from, to] made while `modifier` was (or was not) down.
        internal int KeyDownsUnder(int scan, int modifier, bool modifierDown, double from, double to) {
            var held = new Dictionary<int, bool>();
            int count = 0;
            foreach (var e in _events.Where(e => e.Input.type == 1)) {
                int s = ScanCode(e.Input);
                bool up = (e.Input.ki.dwFlags & 2) != 0;
                if (s == scan && !up && e.Time >= from && e.Time <= to &&
                    (held.TryGetValue(modifier, out bool m) && m) == modifierDown) count++;
                held[s] = !up;
            }
            return count;
        }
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
