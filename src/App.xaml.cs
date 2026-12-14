namespace VoxFloat;

public partial class App : Application
{
    private Mutex? _one;
    private EventWaitHandle? _activate;
    private RegisteredWaitHandle? _listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _one = new Mutex(true, @"Local\VoxFloat.0.1", out bool first);
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\VoxFloat.Show");
        if (!first)
        {
            _activate.Set();
            Shutdown();
            return;
        }
        var main = new MainWindow();
        MainWindow = main;
        _listener = ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) =>
            Dispatcher.InvokeAsync(main.RestoreWindow), null, Timeout.Infinite, false);
        main.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _listener?.Unregister(null);
        _activate?.Dispose();
        _one?.Dispose();
        base.OnExit(e);
    }
}
