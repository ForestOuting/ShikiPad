using System.Reflection;
using System.Runtime.CompilerServices;

// Full mapper cycles (ProcessTick) at explicit millisecond timestamps with a fake
// output sink, for rules that span several modules and timing windows.
internal static class KeyLogicRegressionTests {
    private const uint MouseMove = 0x0001, MouseLeftDown = 0x0002, MouseLeftUp = 0x0004, MouseRightDown = 0x0008, MouseRightUp = 0x0010, MouseWheel = 0x0800;

    internal static void Run() {
        VerifyMuteLocksOnlyTheRightStick();
        VerifyHomeShortPressArmsCapsFnOrLocks();
        VerifyHomeTapThenModifierIsPersistentLock();
        VerifyHomeLayerLock();
        VerifyHomeLayerChanges();
        VerifyIndependentHomePresses();
        VerifyCapsFnPressOrder();
        VerifyStickChordSwitchesMouseTurbo();
        VerifyDefaultDecisionWindowIs40Ms();
        VerifyLongMuteDisablesUntilTheNextPress();
        VerifyR3FreezeStartsAtPhysicalPress();
        VerifyLeftStickSectorHysteresis();
        VerifyHomeLockGoesOnlyToFirstAction();
        VerifyHomeLockOwnerOutputsFirst();
        VerifyHeldLettersRepeatLikeAKeyboard();
        VerifyModifiersStayIndependentOfHeldLetters();
        VerifyBaseKeysRepeatAndYieldToOtherLayers();
        VerifyTouchpadDeleteAndBackspaceRepeat();
        VerifyKeyRepeatFollowsWindows();
        Console.WriteLine("Key logic: Mute short/long presses and clean re-enable, Home short press (Caps/Fn, one-shot and persistent lock), independent Home layer lock, L3+R3 turbo switch, 40 ms decision, R3 freeze, left-stick hysteresis, Home lock ownership, held letters and Base keys passed.");
    }

    private static void VerifyMuteLocksOnlyTheRightStick() {
        var h = new Harness();
        h.Run(1, 100, _ => S(rx: 0.8));
        Check(h.PointerMoves(1, 100) > 0, "the right stick moves the pointer before Mute");

        h.Run(101, 150, _ => S(rx: 0.8, mute: true));
        h.Run(151, 151, _ => S(rx: 0.8));
        Check(h.RightStickLocked && !h.CapsFn && h.Enabled, "a short Mute press locks the right stick only (no Caps/Fn)");
        h.Run(152, 400, _ => S(rx: 0.8));
        Check(h.PointerMoves(151, 400) == 0, "the locked right stick does not move the pointer");

        // Everything else keeps working: left-stick modifier and wheel, R3, keys without Caps/Fn.
        var (sx, sy) = At(135, 0.8);
        h.Run(401, 450, _ => S(rx: 0.8, lx: sx, ly: sy));
        Check(h.KeyDowns(Harness.Scan(PhysicalKey.LShift), 401, 450) == 1, "the left-stick Shift sector still works while the right stick is locked");
        h.Run(451, 470, _ => S(rx: 0.8));
        h.Run(471, 520, _ => S(rx: 0.8, ly: 0.9));
        Check(h.Mouse(MouseWheel, 471, 520) > 0, "the left-stick wheel still works while the right stick is locked");
        h.Run(521, 540, _ => S(rx: 0.8));
        h.Run(541, 600, t => S(rx: 0.8, r3: t < 560));
        Check(h.Mouse(MouseRightDown, 541, 600) == 1, "R3 still clicks while the right stick is locked");
        h.Run(601, 620, _ => S(rx: 0.8, l1: true));
        h.Run(621, 660, _ => S(rx: 0.8, l1: true, square: true));
        h.Run(661, 700, _ => S(rx: 0.8));
        int q = Harness.Scan(PhysicalKey.Q), shift = Harness.Scan(PhysicalKey.LShift);
        Check(h.KeyDowns(q, 601, 700) == 1 && !h.KeyDownWhileHeld(q, shift), "keys are plain: Mute no longer arms Caps/Fn");
        Check(h.RightStickLocked && h.PointerMoves(601, 700) == 0, "typing does not end the right-stick lock");

        // The next short press ends the lock when it is released.
        h.Run(701, 750, _ => S(rx: 0.8, mute: true));
        Check(h.RightStickLocked, "the short press that ends the lock acts on its release, not on the press");
        h.Run(751, 751, _ => S(rx: 0.8));
        Check(h.Enabled && !h.RightStickLocked, "releasing the short press ends the right-stick lock");
        h.Run(752, 800, _ => S(rx: 0.8));
        Check(h.PointerMoves(752, 800) > 0, "the pointer moves again");
    }

    private static void VerifyHomeShortPressArmsCapsFnOrLocks() {
        int q = Harness.Scan(PhysicalKey.Q), shift = Harness.Scan(PhysicalKey.LShift), ctrl = Harness.Scan(PhysicalKey.LCtrl);
        int f10 = Harness.Scan(PhysicalKey.F10), num0 = Harness.Scan(PhysicalKey.Num0), space = Harness.Scan(PhysicalKey.Space);

        // A short Home press with no left-stick modifier arms Caps/Fn when it is released; the pointer keeps moving.
        var h = new Harness();
        h.Run(1, 100, _ => S(rx: 0.8));
        h.Run(101, 150, _ => S(rx: 0.8, home: true));
        Check(!h.CapsFn, "a short Home press does nothing until it is released");
        h.Run(151, 151, _ => S(rx: 0.8));
        Check(h.CapsFn && !h.RightStickLocked && !h.MouseTurbo, "releasing a short Home press with no stick modifier arms Caps/Fn");
        h.Run(152, 1550, _ => S(rx: 0.8));
        Check(h.CapsFn && h.PointerMoves(152, 1550) > 0, "Caps/Fn does not stop the pointer");

        // Keys Caps/Fn does not convert leave it on (Base Space).
        h.Run(1551, 1600, _ => S(cross: true));
        h.Run(1601, 1650, _ => S());
        Check(h.KeyDowns(space, 1551, 1650) == 1 && !h.KeyDownWhileHeld(space, shift) && h.CapsFn, "Space is plain and Caps/Fn stays on");
        // L1 + Square is q: Caps/Fn turns it into Q, then ends.
        h.Run(1651, 1670, _ => S(l1: true));
        h.Run(1671, 1710, _ => S(l1: true, square: true));
        h.Run(1711, 1760, _ => S());
        Check(h.KeyDownWhileHeld(q, shift) && !h.CapsFn, "Caps/Fn converts the next letter to uppercase and then ends");

        // A digit becomes F1..F12 (R2 + Up is 0 -> F10), then Caps/Fn ends.
        h.Run(1761, 1761, _ => S(home: true));
        h.Run(1762, 1800, _ => S());
        Check(h.CapsFn, "Home arms Caps/Fn again");
        h.Run(1801, 1820, _ => S(r2: 1));
        h.Run(1821, 1860, _ => S(r2: 1, up: true));
        h.Run(1861, 1900, _ => S());
        Check(h.KeyDowns(f10, 1801, 1900) == 1 && h.KeyDowns(num0, 1801, 1900) == 0 && !h.CapsFn, "Caps/Fn turns 0 into F10 and then ends");

        // Pressing Home while Caps/Fn is on only ends it.
        var (cx, cy) = At(212, 0.8);
        h.Run(1901, 1901, _ => S(home: true));
        h.Run(1902, 1950, _ => S());
        Check(h.CapsFn, "Home arms Caps/Fn");
        h.Run(1951, 1951, _ => S(home: true));
        h.Run(1952, 2000, _ => S());
        h.Run(2001, 2050, _ => S(lx: cx, ly: cy));
        h.Run(2051, 2100, _ => S());
        Check(!h.CapsFn && !h.IsHeld(ctrl), "a short Home press while Caps/Fn is on ends it; a stick Ctrl afterwards is plain");

        // With a stick modifier pushed when Home goes down, the short press locks it on release.
        var k = new Harness();
        k.Run(1, 50, _ => S(lx: cx, ly: cy));
        k.Run(51, 80, _ => S(lx: cx, ly: cy, home: true));
        k.Run(81, 81, _ => S(lx: cx, ly: cy));
        k.Run(82, 300, _ => S());
        Check(k.IsHeld(ctrl) && !k.CapsFn, "a short Home press with the stick's Ctrl pushed locks Ctrl, which stays held after the stick is let go");
        k.Run(301, 320, _ => S(l1: true));
        k.Run(321, 360, _ => S(l1: true, square: true));
        k.Run(361, 400, _ => S());
        Check(k.KeyDownWhileHeld(q, ctrl) && !k.IsHeld(ctrl), "the next action uses the lock once (Ctrl+q) and Ctrl is released");

        // What counts is the stick modifier pushed when Home went down, even if the stick is let go before Home.
        var r = new Harness();
        r.Run(1, 50, _ => S(lx: cx, ly: cy));
        r.Run(51, 60, _ => S(lx: cx, ly: cy, home: true));
        r.Run(61, 100, _ => S(home: true));
        r.Run(101, 200, _ => S());
        Check(r.IsHeld(ctrl) && !r.CapsFn, "the Ctrl pushed when Home went down is locked when Home is released");

        // Pressing Home while locked only ends the lock.
        var u = new Harness();
        u.Run(1, 50, _ => S(lx: cx, ly: cy));
        u.Run(51, 60, _ => S(lx: cx, ly: cy, home: true));
        u.Run(61, 100, _ => S());
        Check(u.IsHeld(ctrl), "the Ctrl lock holds");
        u.Run(101, 110, _ => S(home: true));
        u.Run(111, 150, _ => S());
        Check(!u.IsHeld(ctrl) && !u.CapsFn, "a second short Home press ends the lock without arming Caps/Fn");
    }

    // A short Home press with no modifier arms Caps/Fn; if a left-stick modifier comes
    // first, Home keeps its original meaning, the persistent lock: the modifiers stay
    // held through any number of actions until the next short Home press.
    private static void VerifyHomeTapThenModifierIsPersistentLock() {
        int q = Harness.Scan(PhysicalKey.Q), z = Harness.Scan(PhysicalKey.Z);
        int ctrl = Harness.Scan(PhysicalKey.LCtrl), shift = Harness.Scan(PhysicalKey.LShift);
        var (cx, cy) = At(212, 0.8);
        var (sx, sy) = At(135, 0.8);

        var h = new Harness();
        h.Run(1, 30, _ => S(home: true));
        h.Run(31, 100, _ => S());
        Check(h.CapsFn, "a short Home press arms Caps/Fn");
        h.Run(101, 150, _ => S(lx: cx, ly: cy));
        Check(!h.CapsFn && h.IsHeld(ctrl), "a stick Ctrl coming first ends Caps/Fn and starts the persistent lock");
        h.Run(151, 200, _ => S());
        Check(h.IsHeld(ctrl), "Ctrl stays held after the stick is let go");
        h.Run(201, 250, _ => S(lx: sx, ly: sy));
        h.Run(251, 300, _ => S());
        Check(h.IsHeld(ctrl) && h.IsHeld(shift), "a Shift pushed later joins the lock: Ctrl and Shift stay held");

        // L1 layer: Square = q, Cross = z. Every action gets the lock; none uses it up.
        h.Run(301, 320, _ => S(l1: true));
        h.Run(321, 360, _ => S(l1: true, square: true));
        h.Run(361, 380, _ => S(l1: true));
        h.Run(381, 420, _ => S(l1: true, cross: true));
        h.Run(421, 500, _ => S());
        Check(h.KeyDownWhileHeld(q, ctrl) && h.KeyDownWhileHeld(q, shift) && h.KeyDownWhileHeld(z, ctrl) && h.KeyDownWhileHeld(z, shift),
            "every action is sent with the locked Ctrl + Shift");
        Check(h.IsHeld(ctrl) && h.IsHeld(shift), "actions do not use the persistent lock up");
        h.Run(501, 600, _ => S(l3: true));
        h.Run(601, 650, _ => S());
        Check(h.IsHeld(ctrl) && h.IsHeld(shift) && h.Mouse(MouseLeftDown, 501, 650) == 1, "an L3 click does not use it up either");
        // Ending the lock while L3 is held: L3 keeps its bound Ctrl + Shift until it is released.
        h.Run(651, 680, _ => S(l3: true));
        h.Run(681, 700, _ => S(l3: true, home: true));
        h.Run(701, 750, _ => S(l3: true));
        Check(h.IsHeld(ctrl) && h.IsHeld(shift), "an L3 held while Home ends the lock keeps its bound Ctrl + Shift");
        h.Run(751, 770, _ => S());
        Check(!h.IsHeld(ctrl) && !h.IsHeld(shift) && !h.CapsFn, "the short Home press released the lock (without arming Caps/Fn) and L3's release lets go of the rest");

        // A one-shot lock afterwards is used up as usual.
        h.Run(771, 790, _ => S(lx: cx, ly: cy));
        h.Run(791, 800, _ => S(lx: cx, ly: cy, home: true));
        h.Run(801, 810, _ => S(lx: cx, ly: cy));
        h.Run(811, 820, _ => S());
        Check(h.IsHeld(ctrl), "a one-shot lock forms (Ctrl pushed, then Home)");
        h.Run(821, 840, _ => S(l1: true));
        h.Run(841, 880, _ => S(l1: true, square: true));
        h.Run(881, 940, _ => S());
        Check(!h.IsHeld(ctrl), "the next action uses the one-shot lock up");

        // A letter coming first keeps Caps/Fn; after that a stick modifier is plain.
        var c = new Harness();
        c.Run(1, 30, _ => S(home: true));
        c.Run(31, 49, _ => S(l1: true));
        c.Run(50, 90, _ => S(l1: true, square: true));
        c.Run(91, 120, _ => S(l1: true));
        c.Run(121, 170, _ => S(lx: cx, ly: cy));
        c.Run(171, 220, _ => S());
        Check(c.KeyDownWhileHeld(q, shift) && !c.CapsFn && !c.IsHeld(ctrl),
            "with a letter first Caps/Fn makes it Q, and a later stick Ctrl is released with the stick");

        // As in the original logic, a stick modifier pushed while Home is held counts as
        // first: the short press makes a one-shot lock, not Caps/Fn or the persistent lock.
        var d = new Harness();
        d.Run(1, 20, _ => S(home: true));
        d.Run(21, 60, _ => S(home: true, lx: cx, ly: cy));
        d.Run(61, 80, _ => S(lx: cx, ly: cy));
        d.Run(81, 150, _ => S());
        Check(d.IsHeld(ctrl) && !d.CapsFn, "Ctrl pushed while Home is held: the short press locks it, without Caps/Fn");
        d.Run(151, 170, _ => S(l1: true));
        d.Run(171, 210, _ => S(l1: true, square: true));
        d.Run(211, 260, _ => S());
        Check(d.KeyDownWhileHeld(q, ctrl) && !d.IsHeld(ctrl), "the next action uses that one-shot lock up");
    }

    private static void VerifyHomeLayerLock() {
        int arrow = Harness.Scan(PhysicalKey.ArrowUp);
        foreach (var (layer, key) in new[] {
            (Layer.L1, PhysicalKey.W), (Layer.R1, PhysicalKey.O),
            (Layer.L2, PhysicalKey.R), (Layer.R2, PhysicalKey.Num0),
            (Layer.R1L1, PhysicalKey.Num4), (Layer.R2L2, PhysicalKey.Equals),
            (Layer.L1R2, PhysicalKey.LeftBracket), (Layer.R1L2, PhysicalKey.Num9)
        }) {
            var h = new Harness();
            ControllerState Press(double _) => S(home: true,
                l1: layer is Layer.L1 or Layer.R1L1 or Layer.L1R2,
                r1: layer is Layer.R1 or Layer.R1L1 or Layer.R1L2,
                l2: layer is Layer.L2 or Layer.R2L2 or Layer.R1L2 ? 1 : 0,
                r2: layer is Layer.R2 or Layer.R2L2 or Layer.L1R2 ? 1 : 0);
            h.Run(1, 250, Press);
            Check(h.LockedLayer == Layer.Base && !h.CapsFn, "Home is undecided at 249 ms");
            h.Run(251, 251, Press);
            Check(h.LockedLayer == layer && !h.CapsFn, "250 ms locks " + layer + " without Caps/Fn");
            h.Run(252, 600, t => S(home: t < 550));
            h.Run(601, 800, t => S(up: t < 620 || (t >= 701 && t < 720)));
            Check(h.KeyDowns(Harness.Scan(key), 601, 800) == 2 && h.KeyDowns(arrow, 601, 800) == 0,
                "two presses after releasing the shoulders still use " + layer);
            h.Run(801, 1050, _ => S(home: true));
            h.Run(1051, 1110, _ => S(up: true));
            Check(h.LockedLayer == Layer.Base && !h.CapsFn && h.KeyDowns(arrow, 1051, 1110) == 1,
                "a release exactly at 250 ms unlocks and the same frame uses Base");
        }

        var b = new Harness();
        b.Run(351, 599, _ => S(home: true, l1: true));
        b.Run(600, 600, _ => S(l1: true));
        Check(b.LockedLayer == Layer.Base && b.CapsFn, "249 ms is still a tap");
        b.Run(601, 860, t => S(home: true, l1: t < 700, r1: t >= 700));
        b.Run(861, 900, _ => S());
        Check(b.LockedLayer == Layer.R1 && b.CapsFn, "lock the layer at the threshold and preserve Caps/Fn");
        b.Run(901, 920, _ => S(home: true));
        Check(b.CapsFn, "Home down alone cannot cancel a tap");
        b.Run(921, 960, _ => S());
        Check(!b.CapsFn && b.LockedLayer == Layer.R1, "a tap cancels Caps/Fn only");
        b.Run(961, 961, _ => new ControllerState { Connected = false });
        Check(b.LockedLayer == Layer.Base, "disconnect clears the locked layer");
    }

    private static void VerifyHomeLayerChanges() {
        foreach (int gap in new[] { 0, 35, 36 }) {
            var h = new Harness();
            h.Run(1, 350, t => S(home: t < 280, l1: t < 270));
            h.Run(351, 440, t => S(l1: t < 430, r1: t >= 351 + gap && t < 410));
            Layer expected = gap <= 35 ? Layer.R1L1 : Layer.R1;
            Check(h.LockedLayer == expected, "a new physical pair " + gap + " ms apart selects " + expected);
            h.Run(441, 550, t => S(up: t < 460));
            Check(h.KeyDowns(Harness.Scan(gap <= 35 ? PhysicalKey.Num4 : PhysicalKey.O), 441, 550) == 1,
                "releasing the newer shoulder first cannot restore the old L1");
            h.Run(551, 650, t => S(r2: t < 570 ? 1 : 0));
            h.Run(651, 750, t => S(up: t < 670));
            Check(h.LockedLayer == Layer.R2 && h.KeyDowns(Harness.Scan(PhysicalKey.Num0), 651, 750) == 1,
                "a later trigger replaces the lock and survives its release");
            h.Run(751, 1001, t => S(home: true, l1: t >= 995 && t < 1000));
            h.Run(1002, 1100, t => S(up: t < 1010));
            Check(h.KeyDowns(Harness.Scan(PhysicalKey.ArrowUp), 1002, 1100) == 1,
                "unlock does not leak a recently released layer into post-grace");
        }

        var off = new Harness();
        off.Run(1, 650, t => S(home: t < 260 || (t >= 300 && t < 560), l1: t >= 580 && t < 600));
        off.Run(651, 750, t => S(up: t < 670));
        Check(off.KeyDowns(Harness.Scan(PhysicalKey.ArrowUp), 651, 750) == 1 && !off.CapsFn,
            "a second long press cancels even while waiting on Base");

        var armed = new Harness();
        armed.Run(1, 300, t => S(home: true, l1: t < 245));
        armed.Run(301, 400, t => S(up: t < 320));
        Check(armed.KeyDowns(Harness.Scan(PhysicalKey.ArrowUp), 301, 400) == 1 && !armed.CapsFn,
            "long Home with no real shoulder uses Base, ignoring post-grace");
        armed.Run(401, 500, t => S(l1: t < 420));
        armed.Run(501, 600, t => S(up: t < 520));
        Check(armed.LockedLayer == Layer.L1 && armed.KeyDowns(Harness.Scan(PhysicalKey.W), 501, 600) == 1,
            "Base waits for the next non-Base layer and keeps it");

        var single = new Harness();
        single.Run(1, 350, t => S(home: t < 280, l1: t < 270));
        single.Run(351, 450, t => S(r1: t < 365));
        Check(single.LockedLayer == Layer.R1, "a remembered L1 cannot form a virtual pair with R1");
        single.Run(451, 550, t => S(up: t < 460, l1: t >= 465 && t < 510, r1: t >= 480 && t < 500));
        Check(single.LockedLayer == Layer.R1L1 && single.KeyDowns(Harness.Scan(PhysicalKey.Num4), 451, 550) == 1,
            "a real combo takes over an action inside the normal decision window");
    }

    private static void VerifyCapsFnPressOrder() {
        var (ax, ay) = At(315, 0.8);
        int alt = Harness.Scan(PhysicalKey.LAlt), four = Harness.Scan(PhysicalKey.Num4), f4 = Harness.Scan(PhysicalKey.F4);
        foreach (int gap in new[] { 1, 20, 40, 41 }) {
            var h = new Harness();
            h.Run(1, 60, t => S(home: t < 20));
            h.Run(61, 99, _ => S(l1: true, r1: true));
            h.Run(100, 200, t => {
                bool stick = t >= 100 + gap && t < 105 + gap;
                return S(l1: true, r1: true, up: t < 110, lx: stick ? ax : 0, ly: stick ? ay : 0);
            });
            Check(h.KeyDownsUnder(f4, alt, gap <= 40, 100, 200) == 1 && h.KeyDowns(four, 100, 200) == 0 &&
                !h.IsHeld(alt) && !h.CapsFn && h.KeyDowns(alt, 100, 200) == 1 && h.KeyUps(alt, 100, 200) == 1,
                "4 first, Alt after " + gap + " ms: F4 binds Alt through 40 ms without locking it");
        }

        var same = new Harness();
        same.Run(1, 99, t => S(home: t < 20, l1: t >= 30, r1: t >= 30));
        same.Run(100, 200, t => S(l1: true, r1: true, up: t < 110,
            lx: t == 100 ? ax : 0, ly: t == 100 ? ay : 0));
        Check(same.KeyDownsUnder(four, alt, true, 100, 200) == 1 && same.IsHeld(alt) && !same.CapsFn,
            "stick modifiers retain priority on a simultaneous press");

        var quick = new Harness();
        quick.Run(1, 99, t => S(home: t < 20, l1: t >= 30, r1: t >= 30));
        quick.Run(100, 200, t => S(l1: true, r1: true, up: t < 110, left: t >= 120 && t < 130,
            lx: t == 115 ? ax : 0, ly: t == 115 ? ay : 0));
        Check(quick.KeyDownsUnder(f4, alt, true, 100, 200) == 1 &&
            quick.KeyDownsUnder(Harness.Scan(PhysicalKey.Num5), alt, false, 100, 200) == 1,
            "a released Alt bound to F4 cannot leak into the following 5");

        var a = new Harness();
        int shift = Harness.Scan(PhysicalKey.LShift), k = Harness.Scan(PhysicalKey.K), j = Harness.Scan(PhysicalKey.J);
        a.Run(1, 99, t => S(home: t < 20));
        a.Run(100, 200, t => S(cross: t < 130, square: t >= 105 && t < 130, r1: t >= 110));
        Check(a.KeyDownsUnder(k, shift, true, 100, 200) == 1 && a.KeyDownsUnder(j, shift, false, 100, 200) == 1 &&
            a.KeyDownIndex(k) < a.KeyDownIndex(j), "the first physical press gets Caps/Fn when both decisions land together");

        var b = new Harness();
        b.Run(1, 100, t => S(l1: true, up: t < 10, home: t >= 10 && t < 20));
        Check(b.CapsFn && b.KeyDownsUnder(Harness.Scan(PhysicalKey.W), shift, false, 1, 100) == 1,
            "a press before the Home tap cannot use the new conversion");
        b.Run(101, 200, _ => S());
        b.Run(201, 300, t => S(cross: t < 211, lx: t == 220 ? ax : 0, ly: t == 220 ? ay : 0));
        Check(!b.CapsFn && b.IsHeld(alt), "Space cannot convert, so the following Alt stays locked");
    }

    private static void VerifyIndependentHomePresses() {
        var (ax, ay) = At(315, 0.8);
        int alt = Harness.Scan(PhysicalKey.LAlt), four = Harness.Scan(PhysicalKey.Num4), f4 = Harness.Scan(PhysicalKey.F4);
        var h = new Harness();
        h.Run(1, 1, _ => S(home: true, lx: ax, ly: ay));
        h.Run(2, 60, _ => S());
        Check(h.IsHeld(alt) && !h.CapsFn, "a one-frame Alt + Home tap locks Alt once");
        h.Run(61, 320, _ => S(home: true, r1: true, l1: true));
        h.Run(321, 399, _ => S());
        Check(h.IsHeld(alt) && h.LockedLayer == Layer.R1L1, "a long press preserves a one-shot lock");
        h.Run(400, 500, t => S(up: t < 420));
        Check(h.KeyDownsUnder(four, alt, true, 400, 500) == 1 && h.KeyDowns(f4, 400, 500) == 0 &&
            h.KeyDowns(alt, 1, 500) == 1 && h.KeyUps(alt, 1, 500) == 1 && !h.IsHeld(alt),
            "Alt before a tap gives Alt+4 exactly once and releases Alt");
        h.Run(501, 560, t => S(home: t < 520));
        h.Run(561, 760, t => S(up: t < 580 || (t >= 661 && t < 680)));
        Check(h.KeyDowns(f4, 561, 660) == 1 && h.KeyDowns(four, 661, 760) == 1 && !h.CapsFn,
            "a tap on the locked combo layer gives F4 once and then 4");
        h.Run(761, 800, t => S(home: t < 780));
        h.Run(801, 850, t => S(lx: t < 820 ? ax : 0, ly: t < 820 ? ay : 0));
        h.Run(851, 950, t => S(up: t < 870));
        Check(h.KeyDownsUnder(four, alt, true, 851, 950) == 1 && h.IsHeld(alt) && !h.CapsFn,
            "Alt after a tap gives Alt+4 and stays locked");
        h.Run(951, 1250, t => S(home: t < 1220));
        Check(h.IsHeld(alt) && h.LockedLayer == Layer.Base, "long press unlocks only the layer");
        h.Run(1251, 1280, t => S(home: t < 1270));
        Check(!h.IsHeld(alt) && !h.CapsFn, "the next tap releases persistent Alt");

        var m = new Harness();
        m.Run(1, 50, _ => S(home: true, lx: ax, ly: ay));
        m.Run(51, 250, _ => S(home: true));
        Check(m.IsHeld(alt), "Alt stays down until the press is classified");
        m.Run(251, 400, _ => S(home: true));
        m.Run(401, 450, _ => S());
        Check(!m.IsHeld(alt) && !m.CapsFn && m.KeyUps(alt, 251, 251) == 1 && m.KeyDowns(alt, 1, 450) == 1,
            "long Home on Base discards temporary modifiers and does not re-arm on release");
    }

    // L3 and R3 are independent mouse buttons. Held together for 250 ms they
    // switch turbo once: what they already sent stands, the buttons go up then
    // and stay silent until released, and only a new press uses the new setting.
    private static void VerifyStickChordSwitchesMouseTurbo() {
        int shift = Harness.Scan(PhysicalKey.LShift);
        var (sx, sy) = At(135, 0.8);
        const uint AnyButton = MouseLeftDown | MouseLeftUp | MouseRightDown | MouseRightUp;

        var h = new Harness();
        h.Run(1, 50, _ => S());
        h.Run(51, 300, _ => S(l3: true, r3: true));
        Check(!h.MouseTurbo && h.MouseTimes(MouseLeftDown, 51, 300).SequenceEqual(new double[] { 91 }) &&
            h.MouseTimes(MouseRightDown, 51, 300).SequenceEqual(new double[] { 91 }) && h.Mouse(MouseLeftUp | MouseRightUp, 51, 300) == 0,
            "pressed together, L3 and R3 still click as usual and stay down");
        h.Run(301, 301, _ => S(l3: true, r3: true));
        Check(h.MouseTurbo && h.Mouse(MouseLeftUp, 301, 301) == 1 && h.Mouse(MouseRightUp, 301, 301) == 1,
            "held together for 250 ms they switch turbo on, and both buttons go up");
        h.Run(302, 600, _ => S(l3: true, r3: true));
        h.Run(601, 700, _ => S());
        Check(h.Mouse(AnyButton, 302, 700) == 0, "after the switch both stay silent until released; turbo does not start on the held buttons");

        // A new L3 hold clicks every 200 ms (100 ms down, 100 ms up), the first after the 40 ms
        // binding window; a Shift bound in that window stays held for the whole burst.
        h.Run(801, 809, _ => S(l3: true));
        h.Run(810, 820, _ => S(l3: true, lx: sx, ly: sy));
        h.Run(821, 1200, _ => S(l3: true));
        Check(h.IsHeld(shift), "the bound Shift is held during the turbo burst");
        h.Run(1201, 1300, _ => S(l3: true));
        h.Run(1301, 1400, _ => S());
        var downs = h.MouseTimes(MouseLeftDown, 801, 1400);
        var ups = h.MouseTimes(MouseLeftUp, 801, 1400);
        Check(downs.SequenceEqual(new double[] { 841, 1041, 1241 }), $"held L3 clicks every 200 ms from its binding window (downs at {string.Join(",", downs)})");
        Check(ups.SequenceEqual(new double[] { 941, 1141, 1301 }), $"each turbo click is up again after 100 ms, and a click still down goes up at the release (ups at {string.Join(",", ups)})");
        Check(!h.IsHeld(shift), "releasing L3 releases the bound Shift");

        // A quick press is still one click.
        h.Run(1401, 1420, _ => S(l3: true));
        h.Run(1421, 1550, _ => S());
        Check(h.Mouse(MouseLeftDown, 1401, 1550) == 1 && h.Mouse(MouseLeftUp, 1401, 1550) == 1, "a quick L3 press in turbo mode is one click");

        // R3 the same; released while the button is already up, nothing more is sent.
        h.Run(1551, 1900, _ => S(r3: true));
        h.Run(1901, 2000, _ => S());
        var rd = h.MouseTimes(MouseRightDown, 1551, 2000);
        var ru = h.MouseTimes(MouseRightUp, 1551, 2000);
        Check(rd.SequenceEqual(new double[] { 1591, 1791 }) && ru.SequenceEqual(new double[] { 1691, 1891 }),
            $"held R3 clicks every 200 ms and nothing follows a release while it is up (downs {string.Join(",", rd)}, ups {string.Join(",", ru)})");

        // Together again: both turbo-click as usual until 250 ms, then turbo is off and both go up.
        h.Run(2001, 2250, _ => S(l3: true, r3: true));
        Check(h.MouseTurbo && h.MouseTimes(MouseLeftDown, 2001, 2250).SequenceEqual(new double[] { 2041, 2241 }) &&
            h.MouseTimes(MouseRightDown, 2001, 2250).SequenceEqual(new double[] { 2041, 2241 }), "until the switch both click in turbo");
        h.Run(2251, 2251, _ => S(l3: true, r3: true));
        Check(!h.MouseTurbo && h.Mouse(MouseLeftUp, 2251, 2251) == 1 && h.Mouse(MouseRightUp, 2251, 2251) == 1,
            "250 ms together switch turbo off, and the clicks still down go up");
        h.Run(2252, 2500, _ => S(l3: true, r3: true));
        h.Run(2501, 2550, _ => S());
        Check(h.Mouse(AnyButton, 2252, 2550) == 0, "silent until released");
        h.Run(2601, 3050, _ => S(l3: true));
        h.Run(3051, 3100, _ => S());
        Check(h.MouseTimes(MouseLeftDown, 2601, 3100).SequenceEqual(new double[] { 2641 }) &&
            h.MouseTimes(MouseLeftUp, 2601, 3100).SequenceEqual(new double[] { 3051 }), "without turbo held L3 stays down until it is released");

        // Overlap is what counts: presses far apart still switch once they overlap 250 ms,
        // and a new overlap after one stick is pressed again switches again.
        var g = new Harness();
        g.Run(1, 349, t => S(l3: true, r3: t >= 100));
        Check(!g.MouseTurbo && g.MouseTimes(MouseLeftDown, 1, 349).SequenceEqual(new double[] { 41 }) &&
            g.MouseTimes(MouseRightDown, 1, 349).SequenceEqual(new double[] { 140 }), "L3 and R3 pressed 99 ms apart each click as usual");
        g.Run(350, 350, _ => S(l3: true, r3: true));
        Check(g.MouseTurbo && g.MouseTimes(MouseLeftUp, 1, 350).SequenceEqual(new double[] { 350 }) &&
            g.MouseTimes(MouseRightUp, 1, 350).SequenceEqual(new double[] { 350 }), "250 ms after they overlap turbo switches on and both go up");
        g.Run(351, 400, _ => S(l3: true, r3: true));
        g.Run(401, 449, _ => S(r3: true));
        g.Run(450, 700, _ => S(l3: true, r3: true));
        Check(!g.MouseTurbo && g.MouseTimes(MouseLeftDown, 401, 700).SequenceEqual(new double[] { 490, 690 }) &&
            g.MouseTimes(MouseLeftUp, 401, 700).SequenceEqual(new double[] { 590, 700 }) && g.Mouse(MouseRightDown | MouseRightUp, 351, 700) == 0,
            "L3 pressed again clicks in turbo; the silent R3 stays silent; 250 ms of the new overlap switch turbo off");

        // Shorter than 250 ms together changes nothing.
        var q = new Harness();
        q.Run(1, 250, _ => S(l3: true, r3: true));
        q.Run(251, 300, _ => S());
        Check(!q.MouseTurbo && q.MouseTimes(MouseLeftUp, 1, 300).SequenceEqual(new double[] { 251 }) &&
            q.MouseTimes(MouseRightUp, 1, 300).SequenceEqual(new double[] { 251 }), "249 ms together are two ordinary held clicks");

        // Home no longer switches turbo.
        var n = new Harness();
        n.Run(1, 400, _ => S(home: true));
        n.Run(401, 450, _ => S());
        Check(!n.MouseTurbo, "a long Home press does not switch turbo");

        // A disconnect ends turbo and the right-stick lock.
        var x = new Harness();
        x.Run(1, 30, _ => S(mute: true));
        x.Run(31, 60, _ => S());
        x.Run(61, 320, _ => S(l3: true, r3: true));
        x.Run(321, 350, _ => S());
        Check(x.RightStickLocked && x.MouseTurbo, "right-stick lock and turbo are on");
        x.Run(351, 400, _ => new ControllerState { Connected = false });
        x.Run(401, 450, _ => S());
        Check(x.Enabled && !x.MouseTurbo && !x.RightStickLocked, "a disconnect ends turbo and the right-stick lock");
    }

    // Shipped defaults: an action is decided 40 ms after its press (the modifier
    // window is aligned with the 40 ms layer grace), a shoulder key up to 40 ms
    // later still picks the layer, and a modifier flicked within the window
    // applies to the first press.
    private static void VerifyDefaultDecisionWindowIs40Ms() {
        int arrowUp = Harness.Scan(PhysicalKey.ArrowUp), w = Harness.Scan(PhysicalKey.W), shift = Harness.Scan(PhysicalKey.LShift);
        var h = new Harness();
        h.Run(1, 49, _ => S());
        h.Run(50, 200, _ => S(up: true));
        var ud = h.KeyDownTimes(arrowUp);
        Check(ud.Count >= 1 && ud[0] >= 90 && ud[0] <= 91, $"by default Base Up goes down 40 ms after the press (at {(ud.Count > 0 ? ud[0] : -1)})");

        var late = new Harness();
        late.Run(1, 49, _ => S());
        late.Run(50, 89, _ => S(up: true));
        late.Run(90, 300, _ => S(up: true, l1: true));
        Check(late.KeyDowns(w, 1, 300) == 1 && late.KeyDowns(arrowUp, 1, 300) == 0, "L1 pressed 40 ms after Up still makes it W");

        var tooLate = new Harness();
        tooLate.Run(1, 49, _ => S());
        tooLate.Run(50, 90, _ => S(up: true));
        tooLate.Run(91, 300, _ => S(up: true, l1: true));
        Check(tooLate.KeyDowns(arrowUp, 1, 300) >= 1 && tooLate.KeyDowns(w, 1, 300) == 0, "L1 pressed 41 ms after Up is too late: Up stays an arrow");

        var (sx, sy) = At(135, 0.8);
        var f = new Harness();
        f.Run(1, 49, _ => S());
        f.Run(50, 59, _ => S(up: true));
        f.Run(60, 70, _ => S(up: true, lx: sx, ly: sy));
        f.Run(71, 300, _ => S(up: true));
        var fd = f.KeyDownTimes(arrowUp);
        Check(fd.Count >= 1 && fd[0] >= 90 && fd[0] <= 91 && f.KeyDownsUnder(arrowUp, shift, true, fd[0], fd[0]) == 1 && !f.IsHeld(shift),
            "a Shift flicked within the 40 ms window wraps the first Up and is released again");
    }

    private static void VerifyLongMuteDisablesUntilTheNextPress() {
        var h = new Harness();
        h.Run(1, 250, _ => S(rx: 0.8, mute: true));
        Check(h.Enabled, "Mute held for less than 250 ms does not disable");
        h.Run(251, 251, _ => S(rx: 0.8, mute: true));
        Check(!h.Enabled, "Mute held for 250 ms disables mapping");
        int count = h.EventCount;
        var (sx, sy) = At(135, 0.8);
        h.Run(252, 400, _ => S(rx: 0.8, mute: true));
        h.Run(401, 800, t => S(rx: 0.8, lx: sx, ly: sy, square: t < 600, r3: t > 500, l1: true, home: t < 450, touchClick: t > 700));
        Check(h.EventCount == count, "while disabled no controller input produces any keyboard or mouse output");
        Check(!h.Enabled && !h.CapsFn, "releasing the 250 ms hold keeps mapping disabled, and Home did nothing");

        // The next press re-enables as soon as it goes down; holding it on does nothing more.
        h.Run(801, 900, _ => S());
        h.Run(901, 901, _ => S(rx: 0.8, mute: true));
        Check(h.Enabled && !h.RightStickLocked, "a Mute press while disabled re-enables mapping as soon as it goes down");
        h.Run(902, 1300, _ => S(rx: 0.8, mute: true));
        Check(h.Enabled && !h.RightStickLocked && h.PointerMoves(902, 1300) > 0, "held past 250 ms it does not disable again, and the pointer moves");
        h.Run(1301, 1350, _ => S(rx: 0.8));
        Check(h.Enabled && !h.RightStickLocked, "its release does not switch the right-stick lock");

        // Everything is cleared: right-stick lock, L3/R3 turbo, the layer lock and a persistent Home lock.
        int shift = Harness.Scan(PhysicalKey.LShift);
        var b = new Harness();
        b.Run(1, 30, _ => S(mute: true));
        b.Run(31, 60, _ => S());
        b.Run(61, 320, _ => S(l3: true, r3: true));
        b.Run(321, 350, _ => S());
        b.Run(351, 620, _ => S(home: true, l1: true));
        b.Run(621, 650, t => S(home: t >= 630 && t < 640));
        b.Run(651, 680, _ => S(lx: sx, ly: sy));
        b.Run(681, 700, _ => S());
        Check(b.RightStickLocked && b.MouseTurbo && b.LockedLayer == Layer.L1 && b.IsHeld(shift), "right-stick lock, turbo, layer and persistent Shift locks are all on");
        b.Run(701, 960, _ => S(mute: true));
        b.Run(961, 1000, _ => S());
        Check(!b.Enabled && !b.IsHeld(shift), "a long Mute press disables and releases the held Shift");
        b.Run(1001, 1030, _ => S(mute: true));
        b.Run(1031, 1100, _ => S());
        Check(b.Enabled && !b.RightStickLocked && !b.MouseTurbo && b.LockedLayer == Layer.Base && !b.CapsFn && !b.IsHeld(shift),
            "a short press re-enables with every state cleared");
        b.Run(1101, 1300, _ => S(rx: 0.8));
        Check(b.PointerMoves(1101, 1300) > 0, "the right stick moves the pointer again");
    }

    private static void VerifyR3FreezeStartsAtPhysicalPress() {
        var h = new Harness();
        h.Run(1, 100, _ => S(rx: 0.6));
        Check(h.PointerMoves(1, 100) > 0, "the pointer moves before R3");
        h.Run(101, 300, t => S(rx: 0.6, r3: t <= 200));
        double clickMs = h.FirstMouse(MouseRightDown);
        Check(clickMs >= 141 && clickMs <= 142, $"R3 still waits for the 40 ms binding window (click at {clickMs})");
        Check(h.PointerMoves(101, 200) == 0, "the pointer is frozen from the physical R3 press until 60 ms after the click");
        Check(h.PointerMoves(201, 300) > 0, "the pointer resumes after the freeze");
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

    // The one-shot lock belongs to the first press made while it is on. Later
    // presses output only after that owner, even when their own decision is due
    // first, so they never see the locked modifier. Touchpad Delete/Backspace
    // use the lock like an action; Caps Lock does not, and Caps/Fn stays apart.
    private static void VerifyHomeLockOwnerOutputsFirst() {
        int shift = Harness.Scan(PhysicalKey.LShift), win = Harness.Scan(PhysicalKey.LWin);
        int k = Harness.Scan(PhysicalKey.K), j = Harness.Scan(PhysicalKey.J), q = Harness.Scan(PhysicalKey.Q);
        int del = Harness.Scan(PhysicalKey.Delete), back = Harness.Scan(PhysicalKey.Backspace), caps = Harness.Scan(PhysicalKey.CapsLock);
        var (sx, sy) = At(135, 0.8);
        var (wx, wy) = At(32, 0.8);
        static ControllerState Touch(int x, bool click) => new ControllerState {
            Connected = true, Touch1Active = true, Touch1Id = 5, Touch1X = x, Touch1Y = 500, TouchCount = 1, TouchClick = click
        };
        Harness ShiftLocked() {
            var h = new Harness();
            h.Run(1, 50, _ => S(lx: sx, ly: sy));
            h.Run(51, 60, _ => S(lx: sx, ly: sy, home: true));
            h.Run(61, 199, _ => S());
            Check(h.IsHeld(shift), "a short Home press with Shift pushed locks Shift");
            return h;
        }

        // Cross first (owner), Square 5 ms later, then R1 takes both over: both are due in the
        // same tick and Square's position comes first, but Cross outputs first and alone gets Shift.
        var a = ShiftLocked();
        a.Run(200, 204, _ => S(cross: true));
        a.Run(205, 209, _ => S(cross: true, square: true));
        a.Run(210, 300, _ => S(cross: true, square: true, r1: true));
        a.Run(301, 400, _ => S());
        Check(a.KeyDownsUnder(k, shift, true, 200, 300) == 1 && a.KeyDownsUnder(j, shift, true, 200, 300) == 0,
            "only the lock owner (K) gets Shift; the press made after it (j) does not");
        Check(a.KeyDownIndex(k) < a.KeyDownIndex(j) && a.KeyDownTimes(j)[0] == a.KeyDownTimes(k)[0],
            "the later press waits for the owner and follows it in the same tick");

        // L3 pressed after an action owner, both due in the same tick: the click follows the owner without Shift.
        var m = ShiftLocked();
        m.Run(200, 205, _ => S(cross: true));
        m.Run(206, 209, _ => S(cross: true, l3: true));
        m.Run(210, 300, _ => S(cross: true, l3: true, r1: true));
        m.Run(301, 400, _ => S());
        Check(m.KeyDownsUnder(k, shift, true, 200, 300) == 1 && !m.MouseDownWhileHeld(MouseLeftDown, shift),
            "an L3 click pressed after the lock owner does not get the locked Shift");

        // Touchpad Delete uses the lock up: Shift + Delete once, then Shift goes up and the held Delete repeats plain.
        var d = ShiftLocked();
        d.Run(200, 209, _ => Touch(100, false));
        d.Run(210, 900, _ => Touch(100, true));
        d.Run(901, 950, _ => S());
        var dd = d.KeyDownTimes(del);
        Check(dd.Count >= 5 && d.KeyDownsUnder(del, shift, true, 210, 210) == 1 && d.KeyDownsUnder(del, shift, true, 211, 950) == 0,
            "touchpad Delete uses the one-shot Shift: the first Delete is under Shift, its repeats are not");
        Check(!d.IsHeld(shift) && d.KeyUps(shift, 210, 210) == 1, "the locked Shift goes up as soon as Delete has used it");
        d.Run(951, 970, _ => S(l1: true));
        d.Run(971, 1010, _ => S(l1: true, square: true));
        d.Run(1011, 1050, _ => S());
        Check(d.KeyDownsUnder(q, shift, false, 951, 1050) == 1, "the next action no longer gets the lock");

        // Backspace the same; Caps Lock does not use the lock.
        var b = ShiftLocked();
        b.Run(200, 209, _ => Touch(960, false));
        b.Run(210, 230, _ => Touch(960, true));
        b.Run(231, 299, _ => S());
        Check(b.KeyDowns(caps, 200, 299) == 1 && b.IsHeld(shift), "touchpad Caps Lock leaves the lock on");
        b.Run(300, 309, _ => Touch(1800, false));
        b.Run(310, 330, _ => Touch(1800, true));
        b.Run(331, 400, _ => S());
        Check(b.KeyDownsUnder(back, shift, true, 300, 400) == 1 && !b.IsHeld(shift), "touchpad Backspace uses the lock up");

        // A touchpad Delete pressed after an action that owns the lock waits for it, then goes out plain.
        var t = ShiftLocked();
        t.Run(200, 209, _ => S(l1: true));
        t.Run(210, 214, _ => S(l1: true, square: true));
        t.Run(215, 219, t2 => { var st = Touch(100, false); st.L1 = true; st.Square = true; return st; });
        t.Run(220, 230, t2 => { var st = Touch(100, true); st.L1 = true; st.Square = true; return st; });
        t.Run(231, 300, _ => S());
        var tq = t.KeyDownTimes(q);
        var td = t.KeyDownTimes(del);
        Check(tq.Count == 1 && t.KeyDownsUnder(q, shift, true, 200, 300) == 1, "the owner q gets the locked Shift");
        Check(td.Count == 1 && td[0] >= tq[0] && t.KeyDownIndex(del) > t.KeyDownIndex(q) &&
            t.KeyDownsUnder(del, shift, true, 200, 300) == 0 && t.KeyUps(del, 200, 300) == 1,
            "a touchpad Delete pressed after the owner waits for it and is then one plain tap");

        // A persistent lock is not used up by the touchpad.
        var p = new Harness();
        p.Run(1, 10, _ => S(home: true));
        p.Run(11, 50, _ => S());
        p.Run(51, 80, _ => S(lx: sx, ly: sy));
        p.Run(81, 120, _ => S());
        p.Run(121, 130, _ => Touch(100, false));
        p.Run(131, 150, _ => Touch(100, true));
        p.Run(151, 200, _ => S());
        Check(p.KeyDownsUnder(del, shift, true, 121, 200) == 1 && p.IsHeld(shift), "the persistent Shift lock stays on through a touchpad Delete");

        // Backspace leaves a tap's Caps/Fn conversion for the next mapped key.
        var l = new Harness();
        l.Run(1, 50, t => S(home: t < 20));
        l.Run(51, 100, t => Touch(1800, t >= 60 && t < 80));
        Check(l.KeyDowns(back, 51, 100) == 1 && l.CapsFn, "Backspace does not consume Caps/Fn");

        // Pushed during the Home press and let go before Home is: the modifier stays down until Home locks it,
        // so Win never goes down and up on its own (which would open the Start menu).
        var w = new Harness();
        w.Run(1, 50, _ => S(lx: wx, ly: wy));
        w.Run(51, 60, _ => S(lx: wx, ly: wy, home: true));
        w.Run(61, 80, _ => S(home: true));
        w.Run(81, 199, _ => S());
        Check(w.KeyDowns(win, 1, 199) == 1 && w.KeyUps(win, 1, 199) == 0 && w.IsHeld(win), "Win stays down from the push through the Home release");
        w.Run(200, 219, _ => S(l1: true));
        w.Run(220, 260, _ => S(l1: true, square: true));
        w.Run(261, 300, _ => S());
        Check(w.KeyDownsUnder(q, win, true, 200, 300) == 1 && !w.IsHeld(win), "the lock is then used as Win+q");

        // The press may still turn into a long press, so wait for the tap before unlocking.
        var e = new Harness();
        e.Run(1, 10, _ => S(home: true));
        e.Run(11, 50, _ => S());
        Check(e.CapsFn, "Home armed Caps/Fn");
        e.Run(51, 60, _ => S(lx: sx, ly: sy));
        Check(e.IsHeld(shift) && !e.CapsFn, "Shift first: persistent lock");
        e.Run(61, 70, _ => S(lx: sx, ly: sy, home: true));
        e.Run(71, 80, _ => S(home: true));
        Check(e.IsHeld(shift), "Shift stays locked until the Home tap is released");
        e.Run(81, 120, _ => S());
        Check(!e.IsHeld(shift) && !e.CapsFn, "nothing is locked afterwards");
    }

    private static void VerifyHeldLettersRepeatLikeAKeyboard() {
        int w = Harness.Scan(PhysicalKey.W), d = Harness.Scan(PhysicalKey.D), p = Harness.Scan(PhysicalKey.P), o = Harness.Scan(PhysicalKey.O);

        // L1 layer: Up = w, Right = d. Hold W, then add D: same layer, so neither interrupts the other.
        var h = new Harness();
        h.Run(1, 49, _ => S(l1: true));
        h.Run(50, 1400, t => S(l1: true, up: true, right: t >= 700));
        var wd = h.KeyDownTimes(w);
        Check(wd.Count >= 3 && wd[0] >= 90 && wd[0] <= 91, "W goes down at its 40 ms decision");
        Check(wd[1] - wd[0] == 500 && wd[2] - wd[1] >= 33 && wd[2] - wd[1] <= 34, "W repeats like a keyboard: after 500 ms, then every 33.3 ms");
        Check(wd.Count >= 26 && wd[25] - wd[1] >= 799 && wd[25] - wd[1] <= 801,
            "the repeat runs on a fixed schedule: 24 repeats take 800 ms (30 per second), tick jitter does not add up");
        var dd = h.KeyDownTimes(d);
        Check(dd.Count >= 2 && dd[0] >= 740 && dd[0] <= 741 && dd[1] - dd[0] == 500, "D goes down at its decision and repeats");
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
        Check(pd.Count >= 2 && pd[0] >= 1141 && pd[0] <= 1142 && pd[1] - pd[0] == 500, "P goes down and repeats");
        Check(s.KeyUps(w, 1, pd[0] - 1) == 0 && s.KeyUps(w, pd[0], pd[0]) == 1 && !s.KeyDownWhileHeld(p, w),
            "the R1 key cancels W: W goes up at P's decision, before P goes down");
        Check(!s.IsHeld(w) && s.IsHeld(p) && s.KeyDowns(w, pd[0], 1800) == 0, "W is released and no longer repeats");
        s.Run(1801, 2200, _ => S(r1: true, up: true));
        Check(!s.IsHeld(p) && !s.IsHeld(w) && s.KeyDowns(w, 1801, 2200) == 0 && s.KeyDowns(o, 1801, 2200) == 0,
            "releasing P brings nothing back while Up is still held");
        s.Run(2201, 2250, _ => S(r1: true));
        Check(s.KeyUps(w, 2201, 2250) == 0 && s.KeyDowns(o, 2201, 2250) == 0, "releasing Up after the cancel sends nothing");
        s.Run(2251, 2400, _ => S(r1: true, up: true));
        Check(s.KeyDowns(o, 2291, 2292) == 1 && s.IsHeld(o) && s.KeyDowns(w, 2201, 2400) == 0, "pressing Up again in R1 is a new O");

        // A Base key is another layer too: Right arrow cancels W from L1.
        var b = new Harness();
        int arrowRight = Harness.Scan(PhysicalKey.ArrowRight);
        b.Run(1, 49, _ => S(l1: true));
        b.Run(50, 800, _ => S(l1: true, up: true));
        b.Run(801, 900, _ => S(up: true));
        Check(b.IsHeld(w) && b.KeyDowns(w, 801, 900) >= 3, "releasing L1 alone keeps W held and repeating");
        b.Run(901, 1100, _ => S(up: true, right: true));
        var rd = b.KeyDownTimes(arrowRight);
        Check(rd.Count >= 1 && rd[0] >= 941 && rd[0] <= 942 && b.KeyUps(w, rd[0], rd[0]) == 1, "the Base Right arrow cancels W at its decision");
        Check(!b.IsHeld(w) && b.IsHeld(arrowRight) && b.KeyDowns(w, rd[0], 1100) == 0, "W stays released while the arrow is held");

        // Punctuation from another layer cancels too. R1 + L1: Right = ','.
        var pc = new Harness();
        int comma = Harness.Scan(PhysicalKey.Comma);
        pc.Run(1, 49, _ => S(l1: true));
        pc.Run(50, 800, _ => S(l1: true, up: true));
        pc.Run(801, 900, _ => S(up: true));
        pc.Run(901, 949, _ => S(l1: true, r1: true, up: true));
        pc.Run(950, 1200, _ => S(l1: true, r1: true, up: true, right: true));
        Check(pc.KeyDowns(comma, 950, 1200) == 1 && pc.KeyUps(w, 990, 991) == 1 && !pc.IsHeld(w) && pc.KeyDowns(w, 992, 1200) == 0,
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
        Check(tap.KeyDowns(q, 741, 741) == 1 && tap.KeyUps(q, 741, 741) == 1, "a quick letter press stays one complete tap");
        Check(tap.KeyDowns(w, 742, 1200) >= 12 && tap.KeyUps(w, 1, 1200) == 0 && tap.IsHeld(w), "W keeps repeating through the tapped q");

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

        // A Shift flicked within the 40 ms window still applies to the first W only.
        var f = new Harness();
        f.Run(1, 19, _ => S(l1: true, lx: sx, ly: sy));
        f.Run(20, 30, _ => S(l1: true, up: true, lx: sx, ly: sy));
        f.Run(31, 700, _ => S(l1: true, up: true));
        var fw = f.KeyDownTimes(w);
        Check(fw.Count >= 2 && fw[0] >= 60 && fw[0] <= 61 && f.KeyDownsUnder(w, shift, true, fw[0], fw[0]) == 1,
            "a Shift bound in the 40 ms window still applies to the first W");
        Check(!f.IsHeld(shift) && f.IsHeld(w) && f.KeyDownsUnder(w, shift, true, fw[0] + 1, 700) == 0,
            "after the first W the bound Shift is up again and W repeats lowercase");

        // Caps/Fn (armed by Home): the first W is uppercase, Caps/Fn ends, and the held W repeats lowercase.
        var c = new Harness();
        c.Run(1, 30, _ => S(l1: true, home: true));
        c.Run(31, 49, _ => S(l1: true));
        Check(c.CapsFn, "a Home press with no stick modifier arms Caps/Fn");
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
            Check(fd.Count >= 20 && fd[0] >= 90 && fd[0] <= 91 && fd[1] - fd[0] == 500 &&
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

            // A Shift flicked within the 40 ms window is a one-time trigger: it wraps the first press only.
            var fl = new Harness();
            fl.Run(1, 19, _ => S(lx: sx, ly: sy));
            fl.Run(20, 30, _ => bk.Press(S(lx: sx, ly: sy)));
            fl.Run(31, 900, _ => bk.Press(S()));
            var fld = fl.KeyDownTimes(scan);
            Check(fld.Count >= 2 && fl.KeyDownsUnder(scan, shift, true, fld[0], fld[0]) == 1, $"a Shift bound in the 40 ms window applies to the first {name}");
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

            // Caps/Fn armed by Home leaves Base keys alone and stays on for the next letter or digit.
            var cf = new Harness();
            cf.Run(1, 10, _ => S(home: true));
            cf.Run(11, 49, _ => S());
            cf.Run(50, 1000, _ => bk.Press(S()));
            int plain = cf.KeyDowns(scan, 1, 1000);
            Check(plain >= 10 && cf.KeyDownsUnder(scan, shift, true, 1, 1000) == 0 && cf.CapsFn,
                $"Caps/Fn does not change {name} and stays on");
        }

        // A held Base arrow is cancelled by a key from another layer (L1 Right = d).
        var a = new Harness();
        a.Run(1, 49, _ => S());
        a.Run(50, 800, _ => S(up: true));
        a.Run(801, 900, _ => S(l1: true, up: true));
        Check(a.IsHeld(arrowUp) && a.KeyDowns(arrowUp, 801, 900) >= 1, "pressing L1 alone keeps the arrow held and repeating");
        a.Run(901, 1100, _ => S(l1: true, up: true, right: true));
        var dd = a.KeyDownTimes(d);
        Check(dd.Count == 1 && dd[0] >= 941 && dd[0] <= 942 && a.KeyUps(arrowUp, dd[0], dd[0]) == 1 && !a.KeyDownWhileHeld(d, arrowUp),
            "the L1 key cancels the arrow: ArrowUp goes up at D's decision, before D goes down");
        Check(!a.IsHeld(arrowUp) && a.IsHeld(d) && a.KeyDowns(arrowUp, dd[0], 1100) == 0, "the arrow stops repeating and stays up");
        a.Run(1101, 1300, _ => S(l1: true, up: true));
        Check(!a.IsHeld(d) && a.KeyDowns(arrowUp, 1101, 1300) == 0 && a.KeyDowns(w, 1101, 1300) == 0, "with Up still held nothing comes back");
        a.Run(1301, 1350, _ => S(l1: true));
        a.Run(1351, 1500, _ => S(l1: true, up: true));
        Check(a.KeyDowns(w, 1391, 1392) == 1 && a.KeyDowns(arrowUp, 1301, 1500) == 0, "pressing Up again in L1 is a new W");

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
        Check(qd.Count >= 1 && qd[0] >= 941 && qd[0] <= 942 && bp.KeyUps(arrowUp, qd[0], qd[0]) == 1 &&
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
        bool down = false, bool left = false, double r2 = 0, bool l3 = false, double l2 = 0) =>
        new ControllerState {
            Connected = true, RX = rx, LX = lx, LY = ly, Mute = mute, L1 = l1, Square = square, Cross = cross,
            R3 = r3, Home = home, TouchClick = touchClick, Up = up, Right = right, R1 = r1, Triangle = triangle, Circle = circle,
            Down = down, Left = left, R2 = r2, L3 = l3, L2 = l2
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
        // Every harness runs the shipped windows (40 ms layer grace, 40 ms modifier window).
        internal Harness(bool followWindows = false) {
            var injector = new InputInjector(input => {
                _events.Add((_now, input));
                if (input.type == 1) _held[ScanCode(input)] = (input.ki.dwFlags & 2) == 0;
                return true;
            });
            Set("_config", followWindows ? new Config()
                : new Config { KeyRepeatDelayMs = 500, KeyRepeatIntervalMs = 1000.0 / 30.0 });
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
        internal Layer LockedLayer => (Layer)Get("_homeLockedLayer");
        internal bool CapsFn => (bool)Get("_capsFnLayerActive");
        internal bool RightStickLocked => (bool)Get("_rightStickLocked");
        internal bool MouseTurbo => (bool)Get("_mouseTurboActive");
        internal int EventCount => _events.Count;
        internal bool IsHeld(int scan) => _held.TryGetValue(scan, out bool down) && down;

        internal int PointerMoves(double from, double to) => Mouse(MouseMove, from, to);
        internal int Mouse(uint flags, double from, double to) =>
            _events.Count(e => e.Input.type == 0 && e.Time >= from && e.Time <= to && (e.Input.mi.dwFlags & flags) != 0);
        internal List<double> MouseTimes(uint flags, double from, double to) =>
            _events.Where(e => e.Input.type == 0 && e.Time >= from && e.Time <= to && (e.Input.mi.dwFlags & flags) != 0).Select(e => e.Time).ToList();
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
        internal int KeyDownIndex(int scan) =>
            _events.FindIndex(e => e.Input.type == 1 && ScanCode(e.Input) == scan && (e.Input.ki.dwFlags & 2) == 0);
        // Replays the output stream: was `modifier` down at the first mouse event with `flag`?
        internal bool MouseDownWhileHeld(uint flag, int modifier) {
            var held = new Dictionary<int, bool>();
            foreach (var e in _events) {
                if (e.Input.type == 0) {
                    if ((e.Input.mi.dwFlags & flag) != 0) return held.TryGetValue(modifier, out bool m) && m;
                    continue;
                }
                held[ScanCode(e.Input)] = (e.Input.ki.dwFlags & 2) == 0;
            }
            return false;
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
