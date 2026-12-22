using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace AguaTanques.Desktop;

public partial class App : Microsoft.UI.Xaml.Application
{
    /// <summary>Mientras exista, el instalador sabe que la app está abierta.</summary>
    public const string RunningMutexName = "AguaTanques.Running";

    private static Mutex? _runningMutex;
    private Window? _window;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hwnd, string text, string caption, uint type);

    public App()
    {
        // Instancia única, como en el proyecto del mando.
        _runningMutex = new Mutex(false, RunningMutexName, out var createdNew);
        if (!createdNew) Environment.Exit(0);

        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            ErrorLog.Write("UnhandledException", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { ErrorLog.Write("Task", e.Exception); e.SetObserved(); };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow();
            _window.Activate();
        }
        catch (Exception exception)
        {
            ErrorLog.Write("Inicio", exception);
            MessageBoxW(IntPtr.Zero, $"Agua Tanques no pudo iniciar.\n\n{exception.Message}", "Error al iniciar", 0x10);
            Environment.Exit(-1);
        }
    }
}
