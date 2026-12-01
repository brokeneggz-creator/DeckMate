using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeckMate.Core;
using DeckMate.Data;
using Microsoft.Win32;

namespace DeckMate.MetaTagUpdater.ViewModels;

public partial class MetaTagUpdaterViewModel : ObservableObject
{
    private readonly ToolSettings _toolSettings;
    private CancellationTokenSource? _runCts;
    private Process? _currentBeetsProcess;

    public MetaTagUpdaterViewModel()
    {
        _toolSettings = ToolSettings.Load();
        TargetFolder = _toolSettings.LastFolder ?? "";
        AcoustidApiKey = _toolSettings.AcoustidApiKey ?? "";
        UseChroma = _toolSettings.UseChroma; RunBeetsCleanup = _toolSettings.RunBeetsCleanup;

        var beetPath = BeetsEnvironment.FindBeetExe();
        var fpcalcPath = BeetsEnvironment.FindFpcalcExe();
        BeetStatusText = beetPath is not null
            ? $"beets found: {beetPath}"
            : "Beets not found (optional; fast year checking is available).";
        FpcalcStatusText = fpcalcPath is not null
            ? $"fpcalc found: {fpcalcPath}"
            : "fpcalc (Chromaprint) not found on PATH — AcoustID matching will be skipped until it's installed.";
        _beetExePath = beetPath;
        CanRun = beetPath is not null;
    }

    private readonly string? _beetExePath;

    [ObservableProperty] private string _targetFolder;
    [ObservableProperty] private string _acoustidApiKey;
    [ObservableProperty] private bool _useChroma;
    [ObservableProperty] private bool _canRun;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyCanExecuteChangedFor(nameof(TogglePauseCommand))]
    [NotifyCanExecuteChangedFor(nameof(BrowseFolderCommand))]
    private bool _isRunning;
    [ObservableProperty] private bool _runBeetsCleanup;
    [ObservableProperty] private bool _recheckVerified;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressText = "Ready.";
    [ObservableProperty] private string _logFilePath = "";
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private string _statusText = "Pick a folder and click Run.";
    [ObservableProperty] private string _beetStatusText = "";
    [ObservableProperty] private string _fpcalcStatusText = "";

    public ObservableCollection<string> LogLines { get; } = new();

    private bool CanBrowse() => !IsRunning;
    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to update" };
        if (!string.IsNullOrWhiteSpace(TargetFolder) && Directory.Exists(TargetFolder))
            dialog.InitialDirectory = TargetFolder;
        if (dialog.ShowDialog() == true)
            TargetFolder = dialog.FolderName;
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        if (RunBeetsCleanup && !RecheckVerified)
        {
            MessageBox.Show("Full Beets cleanup can change verified files. Select Recheck checked files to use cleanup, or leave cleanup off to skip verified files.", "MetaTag Updater");
            return;
        }
        if (RunBeetsCleanup && _beetExePath is null)
        {
            MessageBox.Show("beets was not found. Install it first (pip install \"beets[chroma]\" beets-oldestdate).",
                "MetaTag Updater");
            return;
        }
        if (string.IsNullOrWhiteSpace(TargetFolder) || !Directory.Exists(TargetFolder))
        {
            MessageBox.Show("Choose a folder that exists first.", "MetaTag Updater");
            return;
        }
        if (string.IsNullOrWhiteSpace(AcoustidApiKey))
        {
            MessageBox.Show("Enter an AcoustID application API key to check years. No files have been changed.", "MetaTag Updater");
            return;
        }
        var folder = TargetFolder;
        var apiKey = AcoustidApiKey;
        var useFingerprinting = UseChroma;
        var cleanup = RunBeetsCleanup;
        var recheck = RecheckVerified;
        _toolSettings.LastFolder = folder;
        _toolSettings.AcoustidApiKey = apiKey;
        _toolSettings.UseChroma = useFingerprinting;
        _toolSettings.RunBeetsCleanup = cleanup;
        _toolSettings.Save();
        var logDirectory = Path.Combine(Path.GetDirectoryName(LibraryPaths.SettingsFilePath)!, "metadata-logs");
        Directory.CreateDirectory(logDirectory);
        LogFilePath = Path.Combine(logDirectory, $"run-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log");
        ProgressPercent = 0; ProgressText = "Starting…";
        LogLines.Clear();
        IsRunning = true;
        _runCts = new CancellationTokenSource();

        try
        {
            if (cleanup)
            {
                StatusText = "Optional Beets cleanup…";
                AppendLog("BEETS STAGE: full title/artist/genre cleanup selected; this can be slow. Year checks follow this stage. Beets fingerprinting is disabled to avoid processing existing IDs again.");
                var options = new BeetsRunOptions
                {
                    BeetExePath = _beetExePath!, TargetFolder = folder,
                    UseChroma = false, AcoustidApiKey = apiKey
                };
                var elapsed = Stopwatch.StartNew();
                var exitCode = await BeetsRunner.RunImportAsync(options, AppendLog, _runCts.Token, process =>
                {
                    _currentBeetsProcess = process;
                    if (process is not null && IsPaused) ProcessSuspender.Suspend(process);
                });
                _runCts.Token.ThrowIfCancellationRequested();
                AppendLog($"Beets completed in {elapsed.Elapsed.TotalSeconds:F1}s; exit code {exitCode}.");
                if (exitCode != 0) throw new InvalidOperationException("Beets failed; see log. Some files may already have been changed.");
            }
            else AppendLog("LIBRARY METADATA CHECK: reusing AcoustIDs; checking years and Title/Artist; filling Genre only when missing. Completed processing marks the file checked even when metadata is unavailable; failed requests remain retryable.");
            StatusText = "Checking years via AcoustID…";
            var fpcalcPath = BeetsEnvironment.FindFpcalcExe();
            var token = _runCts.Token;
            var summary = await Task.Run(() => AcoustidYearFixPass.RunAsync(
                folder, apiKey, useFingerprinting, fpcalcPath, AppendLog, () => IsPaused, token,
                progress => Application.Current.Dispatcher.Invoke(() =>
                {
                    ProgressPercent = progress.Total == 0 ? 100 : 100.0 * progress.Completed / progress.Total;
                    ProgressText = $"{progress.Completed}/{progress.Total} completed — {progress.FileName}";
                }), recheckVerified: recheck), token);
            AppendLog($"METADATA CHECK SUMMARY: {summary.FilesChecked} processed; {summary.YearsFixed} years saved; {summary.IdsSaved} new AcoustIDs saved; {summary.Failed} failed.");
            StatusText = "Refreshing library metadata and filename flags…";
            var updated = await Task.Run(() => RescanIntoLibraryAsync(folder, token), token);
            ProgressPercent = 100;
            ProgressText = $"Finished: {summary.FilesChecked} files checked; {summary.YearsFixed} years changed; {summary.Failed} failed.";
            StatusText = $"Refreshed {updated} library tracks.";
            AppendLog(ProgressText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Cancelled; completed file changes were kept."; AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            AppendLog($"Error: {ex.Message}");
            StatusText = "Failed — see log.";
        }
        finally
        {
            IsRunning = false;
            IsPaused = false;
            _runCts?.Dispose(); _runCts = null;
            _currentBeetsProcess = null;
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel() => _runCts?.Cancel();

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void TogglePause()
    {
        IsPaused = !IsPaused;
        StatusText = IsPaused ? "Paused." : "Resuming…";

        if (_currentBeetsProcess is null) return;
        if (IsPaused) ProcessSuspender.Suspend(_currentBeetsProcess);
        else ProcessSuspender.Resume(_currentBeetsProcess);
    }

    private void AppendLog(string line) =>
        Application.Current.Dispatcher.Invoke(() =>
        {
            var entry = $"{DateTime.Now:HH:mm:ss} {line}";
            LogLines.Add(entry);
            if (!string.IsNullOrEmpty(LogFilePath))
            {
                try { File.AppendAllText(LogFilePath, entry + Environment.NewLine); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (LogLines.Count > 2000) LogLines.RemoveAt(0);
        });

    /// <summary>Re-reads tags for every file beets just touched and upserts them into the real DeckMate
    /// library DB, so corrected Title/Artist/Year/Decade/Genre show up in the app without a full rescan.</summary>
    private static async Task<int> RescanIntoLibraryAsync(string folder, CancellationToken ct)
    {
        var settings = SettingsStore.Load();
        var dbPath = LibraryPaths.ResolveDatabasePath(settings);
        var repository = new SqliteMusicLibraryRepository(dbPath);
        var scanner = new LibraryScanner(repository);
        return await scanner.ScanFolderAsync(folder, ct);
    }
}
