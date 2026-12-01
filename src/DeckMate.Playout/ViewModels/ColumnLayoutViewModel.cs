using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeckMate.Core;

namespace DeckMate.Playout.ViewModels;

public partial class ColumnLayoutViewModel : ObservableObject
{
    public ObservableCollection<string> AvailableColumns { get; }
    public ObservableCollection<string> VisibleColumns { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddColumnCommand))]
    private string? _selectedAvailableColumn;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveColumnCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    private string? _selectedVisibleColumn;

    public ColumnLayoutViewModel(LibraryColumnSettings settings)
    {
        VisibleColumns = new(settings.GetVisibleColumns());
        AvailableColumns = new(LibraryColumnSettings.AllColumns.Except(VisibleColumns));
        SelectedAvailableColumn = AvailableColumns.FirstOrDefault();
        SelectedVisibleColumn = VisibleColumns.Skip(2).FirstOrDefault();
    }

    private bool CanAdd() => SelectedAvailableColumn is not null && AvailableColumns.Contains(SelectedAvailableColumn);
    private int SelectedIndex => SelectedVisibleColumn is null ? -1 : VisibleColumns.IndexOf(SelectedVisibleColumn);
    private bool CanRemove() => SelectedIndex >= 2;
    private bool CanMoveUp() => SelectedIndex > 2;
    private bool CanMoveDown() => SelectedIndex >= 2 && SelectedIndex < VisibleColumns.Count - 1;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void AddColumn()
    {
        if (!CanAdd()) return;
        var column = SelectedAvailableColumn!;
        AvailableColumns.Remove(column);
        VisibleColumns.Add(column);
        SelectedAvailableColumn = AvailableColumns.FirstOrDefault();
        SelectedVisibleColumn = column;
        RefreshCommands();
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void RemoveColumn()
    {
        if (!CanRemove()) return;
        var index = SelectedIndex;
        var column = SelectedVisibleColumn!;
        VisibleColumns.RemoveAt(index);
        AvailableColumns.Add(column);
        SelectedAvailableColumn = column;
        SelectedVisibleColumn = VisibleColumns[Math.Min(index, VisibleColumns.Count - 1)];
        RefreshCommands();
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() { if (CanMoveUp()) Move(-1); }

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() { if (CanMoveDown()) Move(1); }

    private void Move(int offset)
    {
        var column = SelectedVisibleColumn;
        var index = SelectedIndex;
        VisibleColumns.Move(index, index + offset);
        SelectedVisibleColumn = column;
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        AddColumnCommand.NotifyCanExecuteChanged();
        RemoveColumnCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    public LibraryColumnSettings ToSettings() => new()
    {
        OrderedColumns = VisibleColumns.ToList(),
        ShowTitle = true, ShowArtist = true,
        ShowDuration = VisibleColumns.Contains("Duration"), ShowIntro = VisibleColumns.Contains("Intro"),
        ShowYear = VisibleColumns.Contains("Year"), ShowGenre = VisibleColumns.Contains("Genre"),
        ShowFolder = VisibleColumns.Contains("Folder")
    };
}
