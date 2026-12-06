using System;

internal sealed class Config {
    public bool Enabled = true;
    public double MouseSensitivity = 1.5;
    public double MouseMaxSpeed = 20.0;
    public double RightStickDeadzone = 0.05;
    public string RightStickCurve = "power";
    public double RightStickCurveExponent = 3.0;
    public double RightStickLowSpeedAssist = 0.05;
    public double RightStickSmoothingMs = 5.0;
    public double MouseScrollCurveExponent = 3.0;
    public double MouseScrollSmoothingMs = 5.0;
    public double LeftStickEnterDeadzone = 0.30;
    public double LeftStickModifierEnterDeadzone = 0.50;
    // Once a modifier sector is active it stays until the radius drops below
    // this value, so a stick resting near 0.50 does not chatter KeyDown/KeyUp.
    public double LeftStickModifierExitDeadzone = 0.45;
    // An active left-stick sector keeps ownership this many degrees past its
    // edge, so pushing straight left/right cannot flicker Shift/Ctrl or Win/Alt.
    public double LeftStickSectorHysteresisDegrees = 5.0;
    public double TriggerPressThreshold = 0.25;
    public double TriggerReleaseThreshold = 0.15;
    // Every repeating key (letters, Base arrows and face buttons, touchpad
    // Delete/Backspace) repeats like the real keyboard. 0 follows the Windows
    // keyboard settings (repeat delay and repeat rate in Control Panel > Keyboard).
    public int KeyRepeatDelayMs = 0;
    public double KeyRepeatIntervalMs = 0.0;
    public int ActionLayerGraceMs = 40;
    // Aligned with the layer grace: an action is decided 40 ms after its press.
    public int ModifierBindingWindowMs = 40;
    public int ActionLayerPostGraceMs = 15;
    public int LayerTakeoverWindowMs = 30;
    public int LayerOccupancyCarryCutoffMs = 30;
    public int ComboLayerWindowMs = 35;
    public int ScrollSlowIntervalMs = 1500;
    public int ScrollFastIntervalMs = 15;
    public int ScrollReportIntervalMs = 4;
    public double TouchGestureHoldStillDistance = 100.0;
    public double TouchGestureVerticalThreshold = 150.0;
    public double TouchGestureHorizontalThreshold = 180.0;
    public double TouchGestureVerticalRepeatDistance = 150.0;
    public double TouchGestureHorizontalRepeatDistance = 180.0;
    public int TouchGestureTimeRepeatDelayMs = 450;
    public int TouchGestureTimeRepeatIntervalMs = 450;
    public int TouchGestureDesktopRepeatIntervalMs = 550;
    public int TouchGestureSideConfirmedWidth = 550;
    public int R3FreezeMs = 60;
    // Home: a press this long gives the lock and Caps/Fn together; a shorter
    // press is the one-shot lock or Caps/Fn. With a Home state on, any press ends it.
    public int HomeLongPressMs = 250;
    // L3 and R3 held together this long switch L3/R3 turbo on or off.
    public int MouseTurboChordMs = 250;
    // L3/R3 turbo: one click per interval (5 a second) while the stick button is held.
    public int MouseTurboIntervalMs = 200;
    // Mute: a press this long switches all controller output off, and the next
    // press switches it back on with every state cleared; a shorter press
    // switches the right-stick lock.
    public int MuteLongPressMs = 250;

    public void Validate() {
        RequireFiniteNonNegative(MouseSensitivity, nameof(MouseSensitivity));
        RequireFiniteNonNegative(MouseMaxSpeed, nameof(MouseMaxSpeed));
        RequireUnitIntervalExclusiveUpper(RightStickDeadzone, nameof(RightStickDeadzone));
        if (!String.Equals(RightStickCurve, "power", StringComparison.OrdinalIgnoreCase) &&
            !String.Equals(RightStickCurve, "linear", StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException(nameof(RightStickCurve) + " 只支持 power 或 linear。");
        }
        RequireFinitePositive(RightStickCurveExponent, nameof(RightStickCurveExponent));
        RequireUnitIntervalInclusive(RightStickLowSpeedAssist, nameof(RightStickLowSpeedAssist));
        RequireFiniteNonNegative(RightStickSmoothingMs, nameof(RightStickSmoothingMs));
        RequireFinitePositive(MouseScrollCurveExponent, nameof(MouseScrollCurveExponent));
        RequireFiniteNonNegative(MouseScrollSmoothingMs, nameof(MouseScrollSmoothingMs));
        RequireUnitIntervalExclusiveUpper(LeftStickEnterDeadzone, nameof(LeftStickEnterDeadzone));
        RequireUnitIntervalExclusiveUpper(LeftStickModifierEnterDeadzone, nameof(LeftStickModifierEnterDeadzone));
        RequireUnitIntervalExclusiveUpper(LeftStickModifierExitDeadzone, nameof(LeftStickModifierExitDeadzone));
        if (LeftStickModifierExitDeadzone > LeftStickModifierEnterDeadzone) {
            throw new InvalidOperationException(nameof(LeftStickModifierExitDeadzone) + " 不能大于 " + nameof(LeftStickModifierEnterDeadzone) + "。");
        }
        RequireFiniteNonNegative(LeftStickSectorHysteresisDegrees, nameof(LeftStickSectorHysteresisDegrees));
        if (LeftStickSectorHysteresisDegrees >= 25.0) {
            throw new InvalidOperationException(nameof(LeftStickSectorHysteresisDegrees) + " 必须小于 25 度（最窄扇区 50 度的一半）。");
        }
        RequireUnitIntervalInclusive(TriggerPressThreshold, nameof(TriggerPressThreshold));
        RequireUnitIntervalInclusive(TriggerReleaseThreshold, nameof(TriggerReleaseThreshold));
        if (TriggerReleaseThreshold > TriggerPressThreshold) {
            throw new InvalidOperationException(nameof(TriggerReleaseThreshold) + " 不能大于 " + nameof(TriggerPressThreshold) + "。");
        }

        RequireNonNegative(KeyRepeatDelayMs, nameof(KeyRepeatDelayMs));
        RequireFiniteNonNegative(KeyRepeatIntervalMs, nameof(KeyRepeatIntervalMs));
        RequireNonNegative(ActionLayerGraceMs, nameof(ActionLayerGraceMs));
        RequireNonNegative(ModifierBindingWindowMs, nameof(ModifierBindingWindowMs));
        RequireNonNegative(ActionLayerPostGraceMs, nameof(ActionLayerPostGraceMs));
        RequireNonNegative(LayerTakeoverWindowMs, nameof(LayerTakeoverWindowMs));
        RequireNonNegative(LayerOccupancyCarryCutoffMs, nameof(LayerOccupancyCarryCutoffMs));
        RequireNonNegative(ComboLayerWindowMs, nameof(ComboLayerWindowMs));
        if (LayerOccupancyCarryCutoffMs > LayerTakeoverWindowMs) {
            throw new InvalidOperationException(nameof(LayerOccupancyCarryCutoffMs) + " 不能大于 " + nameof(LayerTakeoverWindowMs) + "。");
        }
        RequirePositive(ScrollSlowIntervalMs, nameof(ScrollSlowIntervalMs));
        RequirePositive(ScrollFastIntervalMs, nameof(ScrollFastIntervalMs));
        RequirePositive(ScrollReportIntervalMs, nameof(ScrollReportIntervalMs));
        if (ScrollFastIntervalMs > ScrollSlowIntervalMs) {
            throw new InvalidOperationException(nameof(ScrollFastIntervalMs) + " 不能大于 " + nameof(ScrollSlowIntervalMs) + "。");
        }
        RequireFinitePositive(TouchGestureHoldStillDistance, nameof(TouchGestureHoldStillDistance));
        RequireFinitePositive(TouchGestureVerticalThreshold, nameof(TouchGestureVerticalThreshold));
        RequireFinitePositive(TouchGestureHorizontalThreshold, nameof(TouchGestureHorizontalThreshold));
        RequireFinitePositive(TouchGestureVerticalRepeatDistance, nameof(TouchGestureVerticalRepeatDistance));
        RequireFinitePositive(TouchGestureHorizontalRepeatDistance, nameof(TouchGestureHorizontalRepeatDistance));
        if (TouchGestureHoldStillDistance >= Math.Min(TouchGestureVerticalThreshold, TouchGestureHorizontalThreshold)) {
            throw new InvalidOperationException(nameof(TouchGestureHoldStillDistance) + " 必须小于两个首次触发阈值。");
        }
        RequireNonNegative(TouchGestureTimeRepeatDelayMs, nameof(TouchGestureTimeRepeatDelayMs));
        RequirePositive(TouchGestureTimeRepeatIntervalMs, nameof(TouchGestureTimeRepeatIntervalMs));
        RequirePositive(TouchGestureDesktopRepeatIntervalMs, nameof(TouchGestureDesktopRepeatIntervalMs));
        if (TouchGestureSideConfirmedWidth < 1 || TouchGestureSideConfirmedWidth > 960) {
            throw new InvalidOperationException(nameof(TouchGestureSideConfirmedWidth) + " 必须在 1..960 之间。");
        }
        RequireNonNegative(R3FreezeMs, nameof(R3FreezeMs));
        RequirePositive(HomeLongPressMs, nameof(HomeLongPressMs));
        RequirePositive(MouseTurboChordMs, nameof(MouseTurboChordMs));
        RequirePositive(MouseTurboIntervalMs, nameof(MouseTurboIntervalMs));
        RequirePositive(MuteLongPressMs, nameof(MuteLongPressMs));
    }

    private static void RequireFinitePositive(double value, string name) {
        if (Double.IsNaN(value) || Double.IsInfinity(value) || value <= 0.0) {
            throw new InvalidOperationException(name + " 必须是有限正数。");
        }
    }

    private static void RequireFiniteNonNegative(double value, string name) {
        if (Double.IsNaN(value) || Double.IsInfinity(value) || value < 0.0) {
            throw new InvalidOperationException(name + " 必须是有限非负数。");
        }
    }

    private static void RequireUnitIntervalExclusiveUpper(double value, string name) {
        if (Double.IsNaN(value) || Double.IsInfinity(value) || value < 0.0 || value >= 1.0) {
            throw new InvalidOperationException(name + " 必须在 [0, 1) 内。");
        }
    }

    private static void RequireUnitIntervalInclusive(double value, string name) {
        if (Double.IsNaN(value) || Double.IsInfinity(value) || value < 0.0 || value > 1.0) {
            throw new InvalidOperationException(name + " 必须在 [0, 1] 内。");
        }
    }

    private static void RequirePositive(int value, string name) {
        if (value <= 0) throw new InvalidOperationException(name + " 必须大于 0。");
    }

    private static void RequireNonNegative(int value, string name) {
        if (value < 0) throw new InvalidOperationException(name + " 不能小于 0。");
    }
}
