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

// Home: the press edge, a short press when it is released, and a long press
// once it reaches the long-press time. Toggled is the modifier lock (one-shot or
// persistent); Caps/Fn is kept by the mapper.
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
        } else if (_prevDown && !_longPressFired && now - _downMs >= longPressMs) {
            // The first sample at or past the threshold may already be the release.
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
