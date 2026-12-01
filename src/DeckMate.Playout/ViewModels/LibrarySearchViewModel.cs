using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using DeckMate.Core;
using DeckMate.Data;

namespace DeckMate.Playout.ViewModels;

public partial class FolderOption : ObservableObject
{
    public required string Path { get; init; }
    public required string Label { get; init; }
    [ObservableProperty] private bool _isSelected;
}

public record DecadeOption(int? Year, string Label);

/// <summary>
/// Backs the library search panel: filters against the shared SQLite library and exposes results
/// for drag-and-drop onto a deck. Sorting is handled by the results DataGrid itself (click a column
/// header) rather than here. The DB path is temporarily hardcoded here until the Settings screen
/// (Phase 5) lets the host machine configure scan folders / library location.
/// </summary>
public partial class LibrarySearchViewModel : ObservableObject
{
    /// <summary>Recognizes a mm:ss duration in the duration box, e.g. "3:30".</summary>
    private static readonly Regex DurationPattern = new(@"^\s*(\d{1,2}):(\d{2})\s*$", RegexOptions.Compiled);

    private readonly IMusicLibraryRepository _repository;

    public IReadOnlyList<DecadeOption> Decades { get; }

    [ObservableProperty]
    private DecadeOption? _selectedDecade;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _durationFilter = "";

    [ObservableProperty]
    private string _genreFilter = "";

    public ObservableCollection<FolderOption> Folders { get; } = new();
    public string FolderSummary => Folders.Count(x => x.IsSelected) switch
    {
        0 => "All folders",
        1 => Folders.First(x => x.IsSelected).Label,
        var count => $"{count} folders selected"
    };
    private bool _changingFolders;

    [RelayCommand]
    private void ClearFolders()
    {
        _changingFolders = true;
        foreach (var folder in Folders) folder.IsSelected = false;
        _changingFolders = false;
        OnPropertyChanged(nameof(FolderSummary));
        _ = RunSearchAsync();
    }

    [RelayCommand]
    private async Task RefreshFolders()
    {
        try
        {
            var all = await Task.Run(() => _repository.GetAllAsync());
            var paths = all.Select(t => Path.GetDirectoryName(t.FilePath) ?? "")
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
            var selected = Folders.Where(x => x.IsSelected).Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var duplicateNames = paths.GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Folders.Clear();
            foreach (var path in paths)
            {
                var name = Path.GetFileName(path);
                var option = new FolderOption { Path = path, Label = duplicateNames.Contains(name) ? path : string.IsNullOrEmpty(name) ? path : name, IsSelected = selected.Contains(path) };
                option.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(FolderOption.IsSelected) || _changingFolders) return;
                    OnPropertyChanged(nameof(FolderSummary));
                    _ = RunSearchAsync();
                };
                Folders.Add(option);
            }
            OnPropertyChanged(nameof(FolderSummary));
            _ = RunSearchAsync();
        }
        catch (Exception ex) { StatusText = $"Couldn't load folders: {ex.Message}"; }
    }

    [ObservableProperty]
    private bool _australianOnly;

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private IReadOnlyList<Track> _results = Array.Empty<Track>();
    private CancellationTokenSource? _searchCancellation;

    /// <summary>Which columns the results table shows, set from Settings > Library. Read once when this instance is created.</summary>
    public LibraryColumnSettings VisibleColumns { get; }

    public LibrarySearchViewModel() : this(SettingsStore.Load())
    {
    }

    private LibrarySearchViewModel(AppSettings settings)
        : this(new SqliteMusicLibraryRepository(LibraryPaths.ResolveDatabasePath(settings)), settings.LibraryColumns, settings.LibraryDecades)
    {
    }

    public LibrarySearchViewModel(IMusicLibraryRepository repository, LibraryColumnSettings? visibleColumns = null, IEnumerable<int>? decades = null)
    {
        _repository = repository;
        VisibleColumns = visibleColumns ?? new LibraryColumnSettings();
        Decades = new[] { new DecadeOption(null, "All decades") }.Concat(
            LibraryDecadeSettings.Normalize(decades).Select(d => new DecadeOption(d, $"{d}'s"))).ToArray();
        _selectedDecade = Decades[0];
        _ = RefreshFolders();
        _ = RunSearchAsync();
    }

    partial void OnSearchTextChanged(string value) => _ = RunSearchAsync();
    partial void OnSelectedDecadeChanged(DecadeOption? value) => _ = RunSearchAsync();
    partial void OnDurationFilterChanged(string value) => _ = RunSearchAsync();
    partial void OnGenreFilterChanged(string value) => _ = RunSearchAsync();
    partial void OnAustralianOnlyChanged(bool value) => _ = RunSearchAsync();

    private async Task RunSearchAsync()
    {
        _searchCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;
        var token = cancellation.Token;
        var selectedFolders = Folders.Where(x => x.IsSelected).Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var query = new TrackSearchQuery
        {
            Text = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText,
            Genre = string.IsNullOrWhiteSpace(GenreFilter) ? null : GenreFilter,
            ReleaseDecade = SelectedDecade?.Year,
            AustralianOnly = AustralianOnly ? true : null
        };

        var durationMatch = DurationPattern.Match(DurationFilter);
        if (durationMatch.Success)
        {
            var minutes = int.Parse(durationMatch.Groups[1].Value);
            var seconds = int.Parse(durationMatch.Groups[2].Value);
            if (seconds > 59) { StatusText = "Use mm:ss (seconds 00–59)"; return; }
            query.DurationSeconds = minutes * 60 + seconds;
        }
        else if (!string.IsNullOrWhiteSpace(DurationFilter))
        {
            StatusText = "Use mm:ss for length";
            return;
        }

        try
        {
            await Task.Delay(180, token);
            var results = await Task.Run(() => _repository.SearchAsync(query, token), token);
            token.ThrowIfCancellationRequested();
            Results = selectedFolders.Count == 0 ? results : results.Where(t => selectedFolders.Contains(Path.GetDirectoryName(t.FilePath) ?? "")).ToArray();
            StatusText = $"{Results.Count} track(s)";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) StatusText = $"Search failed: {ex.Message}";
        }
    }
}
