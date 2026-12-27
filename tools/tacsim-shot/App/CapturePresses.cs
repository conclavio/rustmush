namespace TacSimShot.App;

public enum PressResult { Start, Waits, Dropped }

/// <summary>
/// A capture takes a moment to save. One more press in that time is kept and runs after it; a
/// further one is dropped, and the caller says so.
/// </summary>
public sealed class CapturePresses
{
    private bool _waiting;

    public bool Busy { get; private set; }

    public PressResult Press()
    {
        if (!Busy)
        {
            Busy = true;
            return PressResult.Start;
        }
        if (_waiting) return PressResult.Dropped;
        _waiting = true;
        return PressResult.Waits;
    }

    /// <summary>The capture has ended. True when a press waits: press again for it.</summary>
    public bool Done()
    {
        bool waited = _waiting;
        _waiting = false;
        Busy = false;
        return waited;
    }
}
