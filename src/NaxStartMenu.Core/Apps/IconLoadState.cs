namespace NaxStartMenu.Core.Apps;

/// <summary>Allows one icon request at a time and backs off after a shell failure. Used on the UI thread.</summary>
public sealed class IconLoadState
{
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    private bool _pending;
    private bool _loaded;
    private DateTime _retryAfter;

    public bool TryBegin(DateTime now)
    {
        if (_pending || _loaded || now < _retryAfter) return false;
        _pending = true;
        return true;
    }

    public void Complete(bool succeeded, DateTime now)
    {
        _pending = false;
        _loaded = succeeded;
        _retryAfter = succeeded ? DateTime.MaxValue : now + RetryDelay;
    }
}
