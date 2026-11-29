internal static class HidReportValidationRegressionTests {
    internal static void Run() {
        VerifyOnlyCompleteUsbReportsAreAccepted();
        VerifyButtonsAndHat();
        VerifyAxesAndTriggersDoNotBecomeButtons();
        VerifySequenceAndReservedBytesDoNotBecomeButtons();
        VerifyInvalidTouchDoesNotSelectAnotherOffset();
        VerifyCompleteReportAndRawMetadata();
    }

    private static void VerifyOnlyCompleteUsbReportsAreAccepted() {
        byte[] neutral = NeutralReport();
        for (int length = 0; length <= 100; length++) {
            if (length == 64) continue;
            byte[] malformed = new byte[length];
            neutral.AsSpan(0, Math.Min(length, neutral.Length)).CopyTo(malformed);
            Check(!DirectHidController.TryParseDualSenseReportSpan(malformed, out var state) && state == null,
                $"a USB report of length {length} must be rejected, never interpreted as another layout");
        }
        for (int reportId = 0; reportId <= byte.MaxValue; reportId++) {
            if (reportId == 1) continue;
            neutral[0] = (byte)reportId;
            Check(!DirectHidController.TryParseDualSenseReportSpan(neutral, out var state) && state == null,
                $"USB parsing rejects report ID 0x{reportId:X2} even with 64 bytes");
        }

        byte[] compactTrap = NeutralReport().AsSpan(0, 10).ToArray();
        compactTrap[6] = 0x40;
        Check(!DirectHidController.TryParseDualSenseReportSpan(compactTrap, out var rejected) && rejected == null,
            "a truncated neutral/analog USB packet cannot fabricate Up or L3 through compact offsets");
        Check(DirectHidController.TryParseDualSenseReportSpan(NeutralReport(), out var recovered) && recovered.Connected,
            "rejection of malformed input does not prevent the next complete report from parsing");
        AssertButtons(recovered, -1, "a complete neutral report after malformed input");
    }

    private static void VerifyButtonsAndHat() {
        // Each logical non-trigger button must have exactly one USB bit.
        (int Offset, int Mask)[] cases = {
            (8, 0x10), (8, 0x20), (8, 0x40), (8, 0x80),
            (9, 0x01), (9, 0x02), (9, 0x10), (9, 0x20), (9, 0x40), (9, 0x80),
            (10, 0x01), (10, 0x02), (10, 0x04)
        };
        for (int button = 0; button < cases.Length; button++) {
            byte[] report = NeutralReport();
            report[cases[button].Offset] |= (byte)cases[button].Mask;
            ControllerState state = Parse(report);
            AssertButtons(state, button, $"only USB byte {cases[button].Offset} mask 0x{cases[button].Mask:X2}");
            AssertAxesAtCenter(state, "a button change must not alter either stick");
            Check(state.L2 == 0 && state.R2 == 0, "a non-trigger button must not press either trigger");
        }

        foreach (var (offset, mask, left) in new[] { (9, 0x04, true), (9, 0x08, false) }) {
            byte[] report = NeutralReport();
            report[offset] |= (byte)mask;
            ControllerState state = Parse(report);
            AssertButtons(state, -1, "a digital trigger button must not alter non-trigger buttons");
            Check(state.L2 == (left ? 1 : 0) && state.R2 == (left ? 0 : 1), "each digital trigger bit affects only its own trigger");
        }

        var directions = new[] {
            (true, false, false, false), (true, true, false, false), (false, true, false, false),
            (false, true, true, false), (false, false, true, false), (false, false, true, true),
            (false, false, false, true), (true, false, false, true), (false, false, false, false)
        };
        for (int hat = 0; hat < directions.Length; hat++) {
            byte[] report = NeutralReport();
            report[8] = (byte)hat;
            ControllerState state = Parse(report);
            Check((state.Up, state.Right, state.Down, state.Left) == directions[hat], "USB hat direction " + hat);
            Check(ButtonValues(state).All(value => !value), "hat changes do not press face, stick, system or shoulder buttons");
        }
    }

    private static void VerifyAxesAndTriggersDoNotBecomeButtons() {
        for (int offset = 1; offset <= 6; offset++) {
            for (int raw = 0; raw <= byte.MaxValue; raw++) {
                byte[] report = NeutralReport();
                report[offset] = (byte)raw;
                ControllerState state = Parse(report);
                AssertButtons(state, -1, $"raw analog byte {offset} value {raw}");
                double[] actual = { state.LX, state.LY, state.RX, state.RY, state.L2, state.R2 };
                for (int channel = 0; channel < actual.Length; channel++) {
                    double expected = channel < 4 ? (128.0 - 127.5) / 127.5 : 0.0;
                    if (channel == offset - 1) expected = channel < 4 ? (raw - 127.5) / 127.5 : raw / 255.0;
                    Check(Math.Abs(actual[channel] - expected) < 1e-12,
                        $"changing raw analog byte {offset} must affect only its own normalized channel");
                }
            }
        }
    }

    private static void VerifySequenceAndReservedBytesDoNotBecomeButtons() {
        foreach (int offset in new[] { 7, 11 }) {
            for (int raw = 0; raw <= byte.MaxValue; raw++) {
                byte[] report = NeutralReport();
                report[offset] = (byte)raw;
                ControllerState state = Parse(report);
                AssertButtons(state, -1, $"sequence/reserved byte {offset} value {raw}");
                AssertAxesAtCenter(state, "sequence/reserved bytes cannot alter axes");
                Check(state.L2 == 0 && state.R2 == 0 && state.TouchCount == 0,
                    "sequence/reserved bytes cannot press triggers or create touches");
                if (offset == 7) Check(state.HardwareSequence == raw, "hardware counter metadata retains every raw value without acting as Mute");
                else Check(state.RawButtons3 == raw, "the fourth raw button byte is retained without assigning undocumented controls");
            }
        }
        foreach (byte mask in new byte[] { 0x08, 0x10, 0x20, 0x40, 0x80 }) {
            byte[] report = NeutralReport();
            report[10] = mask;
            AssertButtons(Parse(report), -1, "reserved system button bits cannot act as Home, TouchClick or Mute");
        }
    }

    private static void VerifyCompleteReportAndRawMetadata() {
        byte[] report = NeutralReport();
        report[1] = 0; report[2] = 255; report[3] = 11; report[4] = 239;
        report[5] = 64; report[6] = 192; report[7] = 0xa7;
        report[8] = 0xf1; report[9] = 0xff; report[10] = 0x07; report[11] = 0x5a;
        WriteTouch(report, 33, 7, 112, 240);
        WriteTouch(report, 37, 8, 1820, 1000);
        ControllerState state = Parse(report);
        Check(ButtonValues(state).All(value => value) && state.Up && state.Right && !state.Down && !state.Left,
            "the complete USB layout preserves all real buttons and the diagonal hat");
        Check(state.LX == -1 && state.LY == 1 && state.RX < 0 && state.RY > 0 && state.L2 == 1 && state.R2 == 1,
            "complete reports retain sticks and digital trigger overrides");
        Check(state.TouchCount == 2 && state.Touch1Active && state.Touch1Id == 7 && state.Touch1X == 112 && state.Touch1Y == 240 &&
            state.Touch2Active && state.Touch2Id == 8 && state.Touch2X == 1820 && state.Touch2Y == 1000,
            "the complete USB layout preserves both touch contacts");
        Check(state.InputReportLength == 64 && state.InputReportId == 1 && state.HardwareSequence == 0xa7 &&
            state.RawLX == 0 && state.RawLY == 255 && state.RawRX == 11 && state.RawRY == 239 &&
            state.RawL2 == 64 && state.RawR2 == 192 && state.RawButtons0 == 0xf1 && state.RawButtons1 == 0xff &&
            state.RawButtons2 == 0x07 && state.RawButtons3 == 0x5a,
            "all raw diagnostic metadata is taken from the same complete USB report before normalization");
    }

    private static void VerifyInvalidTouchDoesNotSelectAnotherOffset() {
        byte[] report = NeutralReport();
        WriteTouch(report, 33, 0, 4000, 2000);
        ControllerState state = Parse(report);
        Check(state.TouchCount == 0 && !state.Touch1Active && !state.Touch2Active,
            "invalid canonical USB touch coordinates cannot reinterpret adjacent sensor bytes as two active fingers");
        AssertButtons(state, -1, "an invalid touch must not manufacture any controller button");
        AssertAxesAtCenter(state, "an invalid touch must not alter either stick");
    }

    private static ControllerState Parse(byte[] report) {
        Check(DirectHidController.TryParseDualSenseReportSpan(report, out var state) && state.Connected,
            "a complete USB report parses without opening a physical device");
        return state;
    }

    private static bool[] ButtonValues(ControllerState state) => new[] {
        state.Square, state.Cross, state.Circle, state.Triangle, state.L1, state.R1,
        state.Create, state.Options, state.L3, state.R3, state.Home, state.TouchClick, state.Mute
    };

    private static void AssertButtons(ControllerState state, int expectedButton, string context) {
        bool[] buttons = ButtonValues(state);
        for (int button = 0; button < buttons.Length; button++)
            Check(buttons[button] == (button == expectedButton), context + ": only the intended logical button may be active");
        Check(!state.Up && !state.Right && !state.Down && !state.Left, context + ": neutral USB hat stays neutral");
    }

    private static void AssertAxesAtCenter(ControllerState state, string reason) {
        double center = (128.0 - 127.5) / 127.5;
        Check(state.LX == center && state.LY == center && state.RX == center && state.RY == center, reason);
    }

    private static byte[] NeutralReport() {
        var report = new byte[64];
        report[0] = 1;
        report[1] = report[2] = report[3] = report[4] = 128;
        report[8] = 8;
        report[33] = report[37] = 0x80;
        return report;
    }

    private static void WriteTouch(byte[] report, int offset, int id, int x, int y) {
        report[offset] = (byte)id;
        report[offset + 1] = (byte)x;
        report[offset + 2] = (byte)(((x >> 8) & 0x0f) | ((y & 0x0f) << 4));
        report[offset + 3] = (byte)(y >> 4);
    }

    private static void Check(bool condition, string reason) {
        if (!condition) throw new Exception("HID report validation: " + reason);
    }
}
