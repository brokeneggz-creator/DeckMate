using System.IO;

namespace DeckMate.MetaTagUpdater;

/// <summary>Locates the beet.exe / fpcalc.exe executables this tool shells out to. Neither is bundled
/// with DeckMate — both are separate installs (pip and Chromaprint respectively) the operator sets up
/// once per machine, per the Settings screen's setup instructions.</summary>
public static class BeetsEnvironment
{
    public static string? FindBeetExe()
    {
        var onPath = FindOnPath("beet.exe");
        if (onPath is not null) return onPath;

        // pip's default install location on Windows when not run inside a venv.
        var pythonRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Python");
        return FindUnderPythonScripts(pythonRoot) ?? FindUnderPythonScripts(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python"));
    }

    public static string? FindFpcalcExe()
    {
        var onPath = FindOnPath("fpcalc.exe");
        if (onPath is not null) return onPath;
        var picard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MusicBrainz Picard", "fpcalc.exe");
        return File.Exists(picard) ? picard : null;
    }

    private static string? FindUnderPythonScripts(string root)
    {
        if (!Directory.Exists(root)) return null;
        foreach (var versionDir in Directory.EnumerateDirectories(root, "Python*"))
        {
            var candidate = Path.Combine(versionDir, "Scripts", "beet.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string? FindOnPath(string exeName)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir, exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // Malformed PATH entry — skip it.
            }
        }
        return null;
    }
}
