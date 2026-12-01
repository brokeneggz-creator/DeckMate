using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeckMate.Audio;
using DeckMate.Core;
using DeckMate.Data;
using Microsoft.Win32;

namespace DeckMate.Playout.ViewModels;

public partial class SettingsWindowViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Dictionary<int, string> _deckDeviceAssignments;
    private bool _suppressDeviceChangeHandling;
    private bool _passwordChangeRequested;
    private string? _pendingPasswordHash;

    public List<AudioDeviceInfo> AudioDevices { get; }
    public List<int> DeckNumbers { get; } = Enumerable.Range(1, 10).ToList();

    [ObservableProperty]
    private int _selectedDeckNumber = 1;

    [ObservableProperty]
    private AudioDeviceInfo? _selectedDeviceForDeck;

    [ObservableProperty]
    private AudioDeviceInfo? _selectedPreviewDevice;

    [ObservableProperty]
    private string _databasePath;

    [ObservableProperty]
    private string _databaseStatusText = "Checking…";

    [ObservableProperty]
    private string _metaTagUpdaterStatusText = "";

    [ObservableProperty]
    private int _nearEndFlashThresholdSeconds;

    [ObservableProperty]
    private double _fadeOutSeconds;

    [ObservableProperty]
    private bool _autoTrimSilenceEnabled;

    [ObservableProperty]
    private bool _scrubbingEnabled;

    public ColumnLayoutViewModel Columns { get; }
    public DecadeSettingsViewModel DecadeSettings { get; }

    public ObservableCollection<string> ScanFolders { get; } = new();

    [ObservableProperty]
    private string? _selectedScanFolder;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _scanStatusText = "";

    [ObservableProperty]
    private bool _autoStartScannerOnLogin;

    [ObservableProperty]
    private string _autoStartStatusText = "";

    [ObservableProperty]
    private bool _clearPasswordProtection;

    [ObservableProperty]
    private string _passwordStatusText = "";

    /// <summary>Raised after Save persists to disk — MainWindow applies the new values to the live decks.</summary>
    public event Action<AppSettings>? SettingsSaved;

    public SettingsWindowViewModel()
    {
        _settings = SettingsStore.Load();
        _deckDeviceAssignments = new Dictionary<int, string>(_settings.DeckAudioDeviceAssignments);

        AudioDevices = AudioDeviceEnumerator.GetOutputDevices().ToList();

        _databasePath = LibraryPaths.ResolveDatabasePath(_settings);
        NearEndFlashThresholdSeconds = _settings.NearEndFlashThresholdSeconds;
        FadeOutSeconds = _settings.FadeOutMs / 1000.0;
        AutoTrimSilenceEnabled = _settings.AutoTrimSilenceEnabled;
        ScrubbingEnabled = _settings.ScrubbingEnabled;

        Columns = new ColumnLayoutViewModel(_settings.LibraryColumns);
        DecadeSettings = new DecadeSettingsViewModel(_settings.LibraryDecades);

        foreach (var folder in _settings.ScanFolders)
            ScanFolders.Add(folder);

        AutoStartScannerOnLogin = _settings.AutoStartScannerOnLogin;
        PasswordStatusText = string.IsNullOrEmpty(_settings.AdminPasswordHash)
            ? "No password set — Settings are open to anyone."
            : "Password protection is enabled.";

        SelectedPreviewDevice = string.IsNullOrEmpty(_settings.PreviewDeviceId)
            ? null
            : AudioDevices.FirstOrDefault(d => d.Id == _settings.PreviewDeviceId);

        RefreshSelectedDeviceForDeck();
        _ = CheckDatabaseStatusAsync();
    }

    partial void OnSelectedDeckNumberChanged(int value) => RefreshSelectedDeviceForDeck();

    partial void OnSelectedDeviceForDeckChanged(AudioDeviceInfo? value)
    {
        if (_suppressDeviceChangeHandling) return;
        if (value is not null)
            _deckDeviceAssignments[SelectedDeckNumber] = value.Id;
        else
            _deckDeviceAssignments.Remove(SelectedDeckNumber);
    }

    private void RefreshSelectedDeviceForDeck()
    {
        _suppressDeviceChangeHandling = true;
        SelectedDeviceForDeck = _deckDeviceAssignments.TryGetValue(SelectedDeckNumber, out var id)
            ? AudioDevices.FirstOrDefault(d => d.Id == id)
            : null;
        _suppressDeviceChangeHandling = false;
    }

    [RelayCommand]
    private void ApplyToAllDecks()
    {
        if (SelectedDeviceForDeck is null) return;
        foreach (var number in DeckNumbers)
            _deckDeviceAssignments[number] = SelectedDeviceForDeck.Id;
    }

    partial void OnDatabasePathChanged(string value) => _ = CheckDatabaseStatusAsync();

    [RelayCommand]
    private void BrowseDatabase()
    {
        var dialog = new OpenFileDialog { Filter = "SQLite database (*.db)|*.db|All files (*.*)|*.*" };
        if (dialog.ShowDialog() == true)
            DatabasePath = dialog.FileName;
    }

    [RelayCommand]
    private Task TestConnection() => CheckDatabaseStatusAsync();

    [RelayCommand]
    private void OpenMetaTagUpdater()
    {
        var exePath = FindMetaTagUpdaterExe();
        if (exePath is null)
        {
            MetaTagUpdaterStatusText = "Couldn't find DeckMate.MetaTagUpdater.exe next to this program. Build it and place it in the same folder.";
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exePath) { UseShellExecute = true });
            MetaTagUpdaterStatusText = "";
        }
        catch (Exception ex)
        {
            MetaTagUpdaterStatusText = $"Couldn't launch MetaTag Updater: {ex.Message}";
        }
    }

    /// <summary>MetaTag Updater is a separate program by design (it must keep running independently of
    /// Playout), so it's launched by path rather than referenced as a project — first next to this exe
    /// (the normal deployed layout), then falling back to its own build output during development.</summary>
    private static string? FindMetaTagUpdaterExe()
    {
        const string exeName = "DeckMate.MetaTagUpdater.exe";
        var appDir = AppDomain.CurrentDomain.BaseDirectory;

        var sibling = Path.Combine(appDir, exeName);
        if (File.Exists(sibling)) return sibling;

        var devBuild = Path.GetFullPath(Path.Combine(appDir, "..", "..", "..", "..", "DeckMate.MetaTagUpdater", "bin", "Debug", "net8.0-windows", exeName));
        return File.Exists(devBuild) ? devBuild : null;
    }

    private async Task CheckDatabaseStatusAsync()
    {
        try
        {
            var repository = new SqliteMusicLibraryRepository(DatabasePath);
            var all = await repository.GetAllAsync();
            DatabaseStatusText = $"Connected — {all.Count} track(s) at \"{DatabasePath}\"";
        }
        catch (Exception ex)
        {
            DatabaseStatusText = $"Not connected: {ex.Message}";
        }
    }

    [RelayCommand]
    private void AddScanFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Select music folders (subfolders are included)", Multiselect = true };
        if (dialog.ShowDialog() != true) return;

        foreach (var folder in dialog.FolderNames)
            if (!ScanFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                ScanFolders.Add(folder);
    }

    [RelayCommand]
    private void RemoveScanFolder()
    {
        if (SelectedScanFolder is not null)
            ScanFolders.Remove(SelectedScanFolder);
    }

    [RelayCommand]
    private async Task ScanNow()
    {
        if (IsScanning) return;
        if (ScanFolders.Count == 0)
        {
            ScanStatusText = "No scan folders configured — add one above first.";
            return;
        }

        IsScanning = true;
        ScanStatusText = "Scanning…";
        try
        {
            var repository = new SqliteMusicLibraryRepository(DatabasePath);
            var scanner = new LibraryScanner(repository);
            var total = 0;

            foreach (var folder in ScanFolders)
            {
                if (!Directory.Exists(folder))
                {
                    ScanStatusText = $"Skipped missing folder: {folder}";
                    continue;
                }
                total += await Task.Run(() => scanner.ScanFolderAsync(folder));
            }

            ScanStatusText = $"Done — scanned {total} track(s) across {ScanFolders.Count} folder(s).";
            _ = CheckDatabaseStatusAsync();
        }
        catch (Exception ex)
        {
            ScanStatusText = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private async Task RebuildDatabase()
    {
        if (IsScanning) return;
        var folders = ScanFolders.ToArray();
        var path = DatabasePath;
        IsScanning = true;
        ScanStatusText = "Preparing database rebuild�";
        try
        {
            var progress = new Progress<string>(text => ScanStatusText = text);
            var result = await Task.Run(() => LibraryRebuilder.RebuildAsync(path, folders,
                text => ((IProgress<string>)progress).Report(text)));
            ScanStatusText = $"Rebuilt {result.Count} tracks; {result.Skipped} damaged files skipped. Backup: {result.Backup}. Report: {result.Report}";
            await CheckDatabaseStatusAsync();
        }
        catch (Exception ex) { ScanStatusText = $"Rebuild failed: {ex.Message}"; }
        finally { IsScanning = false; }
    }

    partial void OnAutoStartScannerOnLoginChanged(bool value)
    {
        AutoStartStatusText = "Changes apply when you save.";
    }

    /// <summary>Validates and stages a password change for Save() to persist. Returns false with a message if the new/confirm fields don't match.</summary>
    public bool TryApplyPasswordChange(string newPassword, string confirmPassword, out string error)
    {
        error = "";

        if (ClearPasswordProtection)
        {
            _pendingPasswordHash = null;
            _passwordChangeRequested = true;
            return true;
        }

        if (string.IsNullOrEmpty(newPassword) && string.IsNullOrEmpty(confirmPassword))
            return true; // no change requested

        if (newPassword != confirmPassword)
        {
            error = "New password and confirmation don't match.";
            return false;
        }

        _pendingPasswordHash = PasswordHasher.Hash(newPassword);
        _passwordChangeRequested = true;
        return true;
    }

    [RelayCommand]
    private void Save()
    {
        if (NearEndFlashThresholdSeconds < 0 || NearEndFlashThresholdSeconds > 120 ||
            !double.IsFinite(FadeOutSeconds) || FadeOutSeconds < 0 || FadeOutSeconds > 30)
        {
            System.Windows.MessageBox.Show("Use a warning threshold of 0–120 seconds and a fade of 0–30 seconds.", "DeckMate settings");
            return;
        }
        if (_settings.AutoStartScannerOnLogin != AutoStartScannerOnLogin)
        {
            var (success, message) = AutoStartScannerOnLogin ? ScannerAutoStart.Register() : ScannerAutoStart.Unregister();
            AutoStartStatusText = message;
            if (!success) { System.Windows.MessageBox.Show(message, "Scanner startup"); return; }
        }
        _settings.NearEndFlashThresholdSeconds = NearEndFlashThresholdSeconds;
        _settings.FadeOutMs = (int)(FadeOutSeconds * 1000);
        _settings.AutoTrimSilenceEnabled = AutoTrimSilenceEnabled;
        _settings.ScrubbingEnabled = ScrubbingEnabled;
        _settings.DeckAudioDeviceAssignments = new Dictionary<int, string>(_deckDeviceAssignments);
        _settings.DatabasePath = DatabasePath;
        _settings.PreviewDeviceId = SelectedPreviewDevice?.Id;

        _settings.LibraryColumns = Columns.ToSettings();
        _settings.LibraryDecades = DecadeSettings.ToSettings();

        _settings.ScanFolders = ScanFolders.ToList();
        _settings.AutoStartScannerOnLogin = AutoStartScannerOnLogin;

        if (_passwordChangeRequested)
            _settings.AdminPasswordHash = _pendingPasswordHash;

        SettingsStore.Save(_settings);
        SettingsSaved?.Invoke(_settings);
    }
}

