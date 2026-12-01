using System.Diagnostics;
using System.IO;
using System.Text;

namespace DeckMate.MetaTagUpdater;

public class BeetsRunOptions
{
    public required string BeetExePath { get; init; }
    public required string TargetFolder { get; init; }
    public bool UseChroma { get; init; }
    public string? AcoustidApiKey { get; init; }
}

/// <summary>Writes a dedicated beets config scoped to this tool and runs "beet import" against a folder,
/// streaming its console output. Deliberately never touches the user's own %APPDATA%\beets\config.yaml —
/// this tool keeps its own config + library index so it can't clobber unrelated beets setups on the same
/// machine.
///
/// Deliberately does NOT enable the oldestdate plugin: both of its modes resolve the MusicBrainz "work"
/// behind a recording and pull in every cover version's release history, so a modern recording of an old
/// standard gets stamped with the original's decades-old date — the opposite of "this artist's release
/// year." Year correction is handled separately by AcoustidYearFixPass, which stays at the
/// recording/release level and never follows the work link.</summary>
public static class BeetsRunner
{
    private static string ToolDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeckMate", "MetaTagUpdater");

    private static string ConfigPath => Path.Combine(ToolDataDir, "beets_config.yaml");
    private static string LibraryDbPath => Path.Combine(ToolDataDir, "beets_library.db");

    private static void WriteConfig(BeetsRunOptions options)
    {
        Directory.CreateDirectory(ToolDataDir);

        var useChroma = options.UseChroma && !string.IsNullOrWhiteSpace(options.AcoustidApiKey);
        var plugins = new List<string> { "lastgenre" };
        if (useChroma) plugins.Insert(0, "chroma");

        var sb = new StringBuilder();
        sb.AppendLine($"directory: '{options.TargetFolder}'");
        sb.AppendLine($"library: '{LibraryDbPath}'");
        sb.AppendLine();
        sb.AppendLine("import:");
        sb.AppendLine("  copy: no");
        sb.AppendLine("  move: no");
        sb.AppendLine("  write: yes");
        sb.AppendLine("  autotag: yes");
        sb.AppendLine("  quiet_fallback: skip");
        sb.AppendLine();
        sb.AppendLine("musicbrainz:");
        sb.AppendLine("  searchlimit: 20");
        sb.AppendLine();
        sb.AppendLine($"plugins: {string.Join(' ', plugins)}");
        sb.AppendLine();
        sb.AppendLine("lastgenre:");
        sb.AppendLine("  auto: yes");
        sb.AppendLine("  count: 1");
        sb.AppendLine("  force: no");
        sb.AppendLine("  source: track");
        if (useChroma)
        {
            sb.AppendLine();
            sb.AppendLine("chroma:");
            sb.AppendLine("  auto: yes");
            sb.AppendLine();
            sb.AppendLine("acoustid:");
            sb.AppendLine($"  apikey: {options.AcoustidApiKey}");
        }

        File.WriteAllText(ConfigPath, sb.ToString());
    }

    /// <summary>Runs "beet import -s -q" against the folder, invoking onOutput for each line as it arrives. Returns the process exit code.
    /// onProcessStarted (if given) receives the child process once started, so the caller can suspend/resume it for Pause.</summary>
    public static async Task<int> RunImportAsync(BeetsRunOptions options, Action<string> onOutput, CancellationToken ct, Action<Process?>? onProcessStarted = null)
    {
        WriteConfig(options);

        var psi = new ProcessStartInfo
        {
            FileName = options.BeetExePath,
            ArgumentList = { "--config", ConfigPath, "import", "-s", "-q", options.TargetFolder },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) onOutput(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onOutput(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        onProcessStarted?.Invoke(process);

        using var registration = ct.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch { /* already exited */ }
        });

        try
        {
            await process.WaitForExitAsync(CancellationToken.None);
            return process.ExitCode;
        }
        finally
        {
            onProcessStarted?.Invoke(null);
        }
    }
}
