using System.Windows;
using System.Windows.Threading;

namespace KirovCartographer.App;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += OnUnhandled;
        bool themed = Theme.Apply(app, out var themeError);

        var window = new MainWindow();
        if (!themed)
            window.Loaded += (_, _) => MessageBox.Show(window,
                "The dark theme could not be loaded; using the default look.\n\n" + themeError,
                "Kirov Cartographer", MessageBoxButton.OK, MessageBoxImage.Warning);
        app.Run(window);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var log = Path.Combine(AppSettings.DataFolder, "error.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"[{DateTime.Now:u}] {e.Exception}\n\n");
        }
        catch { }
        MessageBox.Show(e.Exception.Message, "Kirov Cartographer — error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
