using System.Diagnostics;
using System.Text.Json;

namespace DeckMate.MetaTagUpdater;

public record FingerprintResult(string Fingerprint, int DurationSeconds);

/// <summary>Runs Chromaprint's fpcalc.exe to compute a fingerprint for a file that has no embedded
/// AcoustID tag yet.</summary>
public static class FpcalcRunner
{
    public static async Task<FingerprintResult?> ComputeAsync(string fpcalcPath, string filePath, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fpcalcPath,
            ArgumentList = { "-json", filePath },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var process = Process.Start(psi);
        if (process is null) return null;
        using var cancellation = ct.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });

        var errors = process.StandardError.ReadToEndAsync(ct);
        var output = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        await errors;
        if (process.ExitCode != 0) return null;

        using var doc = JsonDocument.Parse(output);
        if (!doc.RootElement.TryGetProperty("fingerprint", out var fpProp)) return null;
        var fingerprint = fpProp.GetString();
        if (string.IsNullOrEmpty(fingerprint)) return null;

        var duration = doc.RootElement.TryGetProperty("duration", out var durProp) ? (int)durProp.GetDouble() : 0;
        return new FingerprintResult(fingerprint, duration);
    }
}
