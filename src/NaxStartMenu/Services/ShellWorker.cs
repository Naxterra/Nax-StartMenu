using System.Collections.Concurrent;

namespace NaxStartMenu.Services;

/// <summary>
/// One background STA thread for shell work (catalog and icons). Shell icon handlers expect STA, and keeping it off
/// the UI thread keeps the menu responsive while hundreds of icons load.
/// </summary>
internal sealed class ShellWorker : IDisposable
{
    private readonly BlockingCollection<Action> _urgent = [];
    private readonly BlockingCollection<Action> _normal = [];
    private readonly Thread _thread;

    public ShellWorker()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Nax-StartMenu shell" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public void Post(Action work, bool urgent = false) => (urgent ? _urgent : _normal).Add(work);

    private void Run()
    {
        BlockingCollection<Action>[] queues = [_urgent, _normal];
        while (true)
        {
            Action work;
            try
            {
                // Urgent work (the catalog, pinned icons) always goes before the long tail of list icons.
                if (!_urgent.TryTake(out work!)) BlockingCollection<Action>.TakeFromAny(queues, out work!);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (ArgumentException)
            {
                return; // completed
            }
            try
            {
                work();
            }
            catch (Exception ex)
            {
                Log.Write("Shell work failed: " + ex);
            }
        }
    }

    public void Dispose()
    {
        _urgent.CompleteAdding();
        _normal.CompleteAdding();
    }
}
