using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using NaxStartMenu.Core.Layout;
using NaxStartMenu.Services;
using NaxStartMenu.Views;

namespace NaxStartMenu;

public partial class App : Application
{
    private readonly bool _showOnStart;
    private MenuWindow? _window;
    private StartTrigger? _trigger;
    private EventWaitHandle? _showEvent;
    private EventWaitHandle? _exitEvent;
    private EventWaitHandle? _readyEvent;

    public App(bool showOnStart)
    {
        _showOnStart = showOnStart;
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Write("Unhandled: " + e.Exception);
            e.Handled = true;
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
        PrepareDataFolder();
        _window = new MenuWindow();
        _window.ExitRequested += Shutdown;

        _trigger = new StartTrigger();
        _trigger.Triggered += trigger => dispatcher.TryEnqueue(DispatcherQueuePriority.High, () => _window.Toggle(trigger));
        _trigger.OutsideClick += point => dispatcher.TryEnqueue(DispatcherQueuePriority.High, () => _window.OnOutsideClick(point));
        _window.BoundsChanged += _trigger.SetMenuBounds;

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

    /// <summary>
    /// The elevated menu keeps its data in a folder only administrators can change (see SecureDataFolder) and moves the
    /// layout there once from the old place in %LOCALAPPDATA%. Without such a folder it saves nothing.
    /// </summary>
    private static void PrepareDataFolder()
    {
        if (!Core.Apps.AppLauncher.IsElevated) return;
        string folder;
        try
        {
            folder = SecureDataFolder.PrepareForCurrentUser();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LayoutStore.DisableStorage();
            Log.Write("No safe data folder for the elevated menu; the layout is kept in memory only: " + ex.Message);
            return;
        }
        LayoutStore.UseDataDirectory(folder);
        MigrateLayout(folder);
    }

    private static void MigrateLayout(string folder)
    {
        string target = Path.Combine(folder, "layout.json");
        string source = Path.Combine(LayoutStore.LocalDataDirectory, "layout.json");
        if (File.Exists(target) || !File.Exists(source)) return;
        // The old folder is user-writable: read it only when neither it nor the file is a link, and keep only what
        // parses as a layout.
        if (LayoutStore.IsRedirected(LayoutStore.LocalDataDirectory) || LayoutStore.IsRedirected(source)) return;
        try
        {
            if (LayoutStore.Parse(File.ReadAllText(source), out _) is not { } layout) return;
            LayoutStore.Default.Save(layout);
            Log.Write($"Moved the layout to the protected data folder {folder}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Moving the layout to the protected data folder failed: " + ex.Message);
        }
    }

    private void Shutdown()
    {
        _readyEvent?.Reset();
        _trigger?.Dispose();
        _trigger = null;
        _window?.Shutdown();
        Exit();
    }
}
