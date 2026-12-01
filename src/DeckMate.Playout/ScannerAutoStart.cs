using System.Diagnostics;
using System.IO;

namespace DeckMate.Playout;

/// <summary>Registers/unregisters a per-user Windows logon task that runs the Scanner in --watch mode, via schtasks.exe.</summary>
public static class ScannerAutoStart
{
    private const string TaskName = "DeckMateScannerWatch";

    public static (bool success, string message) Register()
    {
        var exePath = GuessScannerExecutablePath();
        if (!File.Exists(exePath))
            return (false, $"Couldn't find DeckMate.Scanner.exe (looked at \"{exePath}\"). Build the Scanner project first.");

        var arguments = $"/create /tn \"{TaskName}\" /tr \"\\\"{exePath}\\\" --watch\" /sc onlogon /rl limited /f";
        var (exitCode, output) = RunSchtasks(arguments);
        return exitCode == 0
            ? (true, "Registered — the folder watcher will start automatically at login.")
            : (false, $"Failed to register: {output}");
    }

    public static (bool success, string message) Unregister()
    {
        var (exitCode, output) = RunSchtasks($"/delete /tn \"{TaskName}\" /f");
        // "not found" on delete just means it was already off — treat as success.
        return exitCode == 0 || output.Contains("cannot find", StringComparison.OrdinalIgnoreCase)
            ? (true, "Auto-start is off.")
            : (false, $"Failed to remove: {output}");
    }

    private static (int exitCode, string output) RunSchtasks(string arguments)
    {
        var psi = new ProcessStartInfo("schtasks", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Trim());
    }

    /// <summary>Deployed layout looks for the Scanner next to Playout; dev layout falls back to the sibling project's build output.</summary>
    private static string GuessScannerExecutablePath()
    {
        var baseDir = AppContext.BaseDirectory;

        var deployed = Path.Combine(baseDir, "DeckMate.Scanner.exe");
        if (File.Exists(deployed)) return deployed;

        return Path.GetFullPath(Path.Combine(
            baseDir, "..", "..", "..", "..", "DeckMate.Scanner", "bin", "Debug", "net8.0", "DeckMate.Scanner.exe"));
    }
}
