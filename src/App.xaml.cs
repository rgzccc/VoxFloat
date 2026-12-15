using System.Reflection;

namespace VoxFloat;

public partial class App : Application
{
    internal static string VersionLabel =>
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev";

    private Mutex? _one;
    private EventWaitHandle? _activate;
    private RegisteredWaitHandle? _listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--self-test", var wave])
        {
            Shutdown(ReleaseCheck.Run(wave));
            return;
        }
        var key = @"Local\VoxFloat";
        _one = new Mutex(true, key, out bool first);
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, key + ".Show");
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
