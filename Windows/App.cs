using System.IO;
using System.Windows;

namespace CueScreens;

public class App : Application
{
    public const string Title = "HCOG Presenter";
    /// False in the self-test, which never asks anything.
    public static bool Interactive { get; private set; } = true;

    [STAThread]
    public static int Main(string[] args)
    {
        var app = new App { ThemeMode = ThemeMode.Dark };
        int at = Array.IndexOf(args, "--selftest");
        if (at >= 0)
        {
            Interactive = false;
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.Startup += async (_, _) => app.Shutdown(await SelfTest.Run(args[at + 1]));
            return app.Run();
        }
        try { Store.Open(Store.DefaultRoot); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"The library folder can't be opened:\n{Store.DefaultRoot}\n\n{e.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        Live.Start();
        // A fault in one action is logged; the screens stay up.
        app.DispatcherUnhandledException += (_, e) => { Store.Shared.Problems.Add(e.Exception.Message); Live.Shared.Log(e.Exception.ToString()); e.Handled = true; };
        app.ShutdownMode = ShutdownMode.OnMainWindowClose;
        app.Startup += (_, _) =>
        {
            app.MainWindow = new MainWindow();
            app.MainWindow.Closing += (_, e) =>
            {
                if (Live.Shared.Slide != null && Outputs.AnyOpen && MessageBox.Show("A slide is on screen. Quit and take the screens down?", Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) e.Cancel = true;
                else { Outputs.Stop(); Outputs.CloseAll(); }
            };
            app.MainWindow.Show();
            Outputs.Start();
            NetAccess.Open(NetAccess.DefaultFile);
            RemoteServer.Apply();
            Equipment.Apply();
            ProPresenterFollow.Shared.Apply();
            ComputerFollow.Shared.Apply();
            Planner.Shared.Apply();
            Backups.Start();
            Updates.Shared.Start();
        };
        app.Exit += (_, _) => { RemoteServer.Stop(); Equipment.Stop(); ProPresenterFollow.Shared.Stop(); ComputerFollow.Shared.Stop(); Planner.Shared.Stop(); Updates.Shared.Stop(); Store.Shared.Close(); };
        return app.Run();
    }
}
