using System.Diagnostics;
using System.IO;
using System.Windows;

namespace GameTimeTracker;

public partial class App : Application
{
    private const string LauncherArgument = "--from-launcher";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The launcher checks GitHub and applies updates before the main window is shown.
        // If this EXE was started directly, delegate to the sibling launcher and exit.
        if (!e.Args.Contains(LauncherArgument, StringComparer.OrdinalIgnoreCase))
        {
            var launcherPath = Path.Combine(AppContext.BaseDirectory, "GameTimeTracker.Launcher.exe");
            if (File.Exists(launcherPath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = launcherPath,
                        Arguments = $"--parent-pid {Environment.ProcessId}",
                        WorkingDirectory = AppContext.BaseDirectory,
                        UseShellExecute = true
                    });
                    Shutdown();
                    return;
                }
                catch
                {
                    // If the launcher cannot be started, keep the current application usable.
                }
            }
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
