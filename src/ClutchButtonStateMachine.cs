using System;

internal enum HomeButtonEvent {
    None,
    // The physical press edge; the mapper notes which stick modifiers are pushed.
    Press,
    // Released before the long-press time.
    ShortPress,
    // Held for the long-press time; its release then does nothing.
    LongPress
}

// Home: a short press acts when it is released, a long press acts once when it
// reaches the long-press time. Toggled is the one-shot modifier lock; Caps/Fn
// and L3/R3 turbo are kept by the mapper.
internal sealed class ClutchButtonStateMachine {
    public bool Toggled;

    private bool _prevDown;
    private double _downMs;
    private bool _longPressFired;

    public bool Active {
        get { return Toggled; }
    }

    public HomeButtonEvent Update(bool down, double now, double longPressMs) {
        HomeButtonEvent result = HomeButtonEvent.None;
        if (down && !_prevDown) {
            _downMs = now;
            _longPressFired = false;
            result = HomeButtonEvent.Press;
        } else if (down && !_longPressFired && now - _downMs >= longPressMs) {
            _longPressFired = true;
            result = HomeButtonEvent.LongPress;
        } else if (!down && _prevDown && !_longPressFired) {
            result = HomeButtonEvent.ShortPress;
        }
        _prevDown = down;
        return result;
    }

    public void DeactivateToggle() {
        Toggled = false;
    }

    public void Reset() {
        Toggled = false;
        _prevDown = false;
        _downMs = 0.0;
        _longPressFired = false;
    }
}
