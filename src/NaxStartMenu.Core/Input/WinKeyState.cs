namespace NaxStartMenu.Core.Input;

/// <summary>
/// Decides whether a Windows key press was "alone" (open the menu) or part of a shortcut such as Win+E, from the key
/// events a low-level hook sees.
/// </summary>
/// <remarks>
/// The hook does not see every event: a release that happens on the lock screen or a UAC prompt never arrives (Win+L
/// switches desktops before the key goes up). The state therefore heals itself in two ways. A Win press after a gap
/// longer than the keyboard's longest repeat delay counts as a new press, and callers pass the real key state
/// (<c>winPhysicallyDown</c>), which overrides a stale "held" flag.
/// </remarks>
public sealed class WinKeyState
{
    /// <summary>Longest keyboard repeat delay Windows allows (1 s), plus a margin.</summary>
    public const int NewPressGapMs = 1100;

    private bool _down;
    private bool _chord;
    private int _lastDownTick;

    public void OnWinDown(int nowTick)
    {
        if (!_down || nowTick - _lastDownTick > NewPressGapMs)
        {
            _down = true;
            _chord = false;
        }
        _lastDownTick = nowTick;
    }

    /// <summary>Returns true when the press was alone, i.e. the menu should open.</summary>
    public bool OnWinUp()
    {
        bool alone = _down && !_chord;
        _down = false;
        _chord = false;
        return alone;
    }

    /// <summary>Another key or a mouse button went down. Returns whether a Windows key is held.</summary>
    public bool OnOtherInput(bool winPhysicallyDown)
    {
        bool held = IsHeld(winPhysicallyDown);
        if (held) _chord = true;
        return held;
    }

    /// <summary>Whether a Windows key is held, resetting a stale flag when the real key state says it is not.</summary>
    public bool IsHeld(bool winPhysicallyDown)
    {
        if (!_down) return false;
        if (winPhysicallyDown) return true;
        _down = false;
        _chord = false;
        return false;
    }

    public void Reset()
    {
        _down = false;
        _chord = false;
    }
}
