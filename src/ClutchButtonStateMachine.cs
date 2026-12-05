using System;

// Home acts on the press: every press is one tap, however long it is held.
// Toggled is the one-shot modifier lock; Caps/Fn is kept by the mapper.
internal sealed class ClutchButtonStateMachine {
    public bool Toggled;

    private bool _prevDown;

    public bool Active {
        get { return Toggled; }
    }

    // Returns true on the press edge only.
    public bool Update(bool down) {
        bool pressed = down && !_prevDown;
        _prevDown = down;
        return pressed;
    }

    public void DeactivateToggle() {
        Toggled = false;
    }

    public void Reset() {
        Toggled = false;
        _prevDown = false;
    }
}
