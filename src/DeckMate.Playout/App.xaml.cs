using System.IO;
using System.Windows;
using System.Windows.Threading;
using DeckMate.Core;

namespace DeckMate.Playout;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private static readonly string CrashLogPath = Path.Combine(
        Path.GetDirectoryName(LibraryPaths.SettingsFilePath)!, "crash.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            LogCrash(args.ExceptionObject as Exception, "AppDomain");
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash(e.Exception, "Dispatcher");
        // Left unhandled (Handled stays false) so the crash still surfaces normally — this only
        // makes sure the real stack trace is captured somewhere before the process goes down.
    }

    private static void LogCrash(Exception? ex, string source)
    {
        try
        {
            var directory = Path.GetDirectoryName(CrashLogPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.AppendAllText(CrashLogPath,
                $"[{DateTime.Now:O}] ({source})\n{ex}\n\n");
        }
        catch
        {
            // Logging must never itself throw during a crash.
        }
    }
}
