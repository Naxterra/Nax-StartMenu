using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using NaxStartMenu.Core.Layout;
using NaxStartMenu.Services;
using NaxStartMenu.Views;
using NaxStartMenu.Integration;
using NaxStartMenu.Core.Apps;

namespace NaxStartMenu;

public partial class App : Application
{
    private readonly bool _showOnStart;
    private MenuWindow? _window;
    private StartTrigger? _trigger;
    private EventWaitHandle? _showEvent;
    private EventWaitHandle? _exitEvent;
    private EventWaitHandle? _readyEvent;
    private StartMenuPinServer? _pinServer;

    public App(bool showOnStart)
    {
        _showOnStart = showOnStart;
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Write("Unhandled: " + e.Exception);
            e.Handled = true;
            // The error may have stopped a change halfway; the menu reloads the saved layout instead of saving that.
            _window?.RecoverFromError();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            // Without this the process would keep the single-instance lock with no window, hooks or events, and every
            // later start or --show would wait in vain. Exiting releases the lock so the next start can work.
            Log.Write("Starting the menu failed: " + ex);
            Shutdown();
        }
    }

    private void Start()
    {
        // Long blocking garbage collections pause the hook thread too, and a hook that misses the system timeout is
        // removed by Windows; avoid blocking full collections where possible.
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        DispatcherQueue dispatcher = DispatcherQueue.GetForCurrentThread();
        _window = new MenuWindow();
        _window.ExitRequested += Shutdown;

#if DEBUG
        if (Program.UiFolderCheckOutput is { } folderOutput)
        {
            _window.CheckFolderExpansion(folderOutput, Shutdown);
            return;
        }
        if (Program.UiSizeCheckOutput is { } output)
        {
            _window.CheckLayoutSize(output, Shutdown);
            return;
        }
#endif
        if (Program.IsUiTest)
        {
            _window.Toggle(new TriggerEvent(TriggerSource.Command, null, Stopwatch.GetTimestamp()));
            return;
        }

        _trigger = new StartTrigger();
        _trigger.Triggered += trigger => dispatcher.TryEnqueue(DispatcherQueuePriority.High, () => _window.Toggle(trigger));
        _trigger.OutsideClick += point => dispatcher.TryEnqueue(DispatcherQueuePriority.High, () => _window.OnOutsideClick(point));
        _window.BoundsChanged += _trigger.SetMenuBounds;

        try
        {
            _pinServer = new StartMenuPinServer((request, cancellationToken) =>
            {
                if (request.Operation == "pin" && !RegisteredPin.IsValid(request.AppId))
                    return Task.FromResult(new PinReply(false, "The registered shortcut is missing or invalid."));
                string? equivalent = request.Operation == "pin" ? RegisteredPin.EquivalentExecutable(request.AppId!) : null;
                return _window.HandleExternalPin(request, cancellationToken, equivalent);
            }, error => Log.Write("Pin request failed: " + error.Message));
        }
        catch (Exception ex)
        {
            Log.Write("External pinning is unavailable: " + ex.Message);
        }

        _showEvent = Program.CreateSharedEvent(Program.ShowEventName);
        _exitEvent = Program.CreateSharedEvent(Program.ExitEventName);
        var listener = new Thread(() =>
        {
            WaitHandle[] handles = [_showEvent, _exitEvent];
            while (true)
            {
                int which = WaitHandle.WaitAny(handles);
                if (which == 0)
                {
                    long timestamp = Stopwatch.GetTimestamp();
                    dispatcher.TryEnqueue(DispatcherQueuePriority.High, () => _window.Toggle(new TriggerEvent(TriggerSource.Command, null, timestamp)));
                }
                else
                {
                    dispatcher.TryEnqueue(Shutdown);
                    return;
                }
            }
        })
        { IsBackground = true, Name = "Nax-StartMenu commands" };
        listener.Start();
        _readyEvent = Program.CreateSharedEvent(Program.ReadyEventName, manualReset: true);
        _readyEvent.Set();

        Log.Write($"Started {Environment.ProcessPath}, elevated: {Core.Apps.AppLauncher.IsElevated}, hooks installed: {_trigger.IsInstalled}");
        if (Core.Apps.AppLauncher.IsElevated) StartupTask.RemoveLegacyRunEntry();
        if (_showOnStart) _window.Toggle(new TriggerEvent(TriggerSource.Command, null, Stopwatch.GetTimestamp()));
    }

    private void Shutdown()
    {
        _readyEvent?.Reset();
        _pinServer?.Dispose();
        _pinServer = null;
        _trigger?.Dispose();
        _trigger = null;
        _window?.Shutdown();
        Exit();
    }
}
