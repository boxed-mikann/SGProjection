using System.Windows;
using System.Windows.Threading;

namespace SGProjection;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Write("Unhandled UI exception; saving state before shutdown.", e.Exception);
        if (Current.MainWindow is MainWindow mainWindow)
        {
            mainWindow.SaveStateImmediately();
        }

        e.Handled = true;
        Shutdown(-1);
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            AppLog.Write("Unhandled non-UI exception.", exception);
            if (Current.MainWindow is MainWindow mainWindow)
            {
                mainWindow.SaveStateImmediately();
            }
        }
        else
        {
            AppLog.Write($"Unhandled non-Exception object: {e.ExceptionObject}");
        }
    }
}
