using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeckMate.Core;

namespace DeckMate.Playout.ViewModels;

public partial class DecadeSettingsViewModel : ObservableObject
{
    public ObservableCollection<DecadeOption> Decades { get; }

    [ObservableProperty]
    private string _newDecade = "";

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveDecadeCommand))]
    private DecadeOption? _selectedDecade;

    public DecadeSettingsViewModel(IEnumerable<int>? decades)
    {
        Decades = new(LibraryDecadeSettings.Normalize(decades).Select(d => new DecadeOption(d, $"{d}'s")));
    }

    [RelayCommand]
    private void AddDecade()
    {
        var text = NewDecade.Trim().TrimEnd('s', 'S').TrimEnd('\'', '’');
        if (!int.TryParse(text, out var year) || year < 1000 || year > 9990 || year % 10 != 0)
        {
            StatusText = "Enter a four-digit decade ending in 0, such as 1940 or 2030.";
            return;
        }
        if (Decades.Any(d => d.Year == year))
        {
            StatusText = $"{year}'s is already in the list.";
            return;
        }
        var option = new DecadeOption(year, $"{year}'s");
        var index = Decades.TakeWhile(d => d.Year < year).Count();
        Decades.Insert(index, option);
        SelectedDecade = option;
        NewDecade = "";
        StatusText = "Changes apply when you save.";
    }

    private bool CanRemove() => SelectedDecade is not null && Decades.Contains(SelectedDecade);

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void RemoveDecade()
    {
        if (!CanRemove()) return;
        var index = Decades.IndexOf(SelectedDecade!);
        Decades.RemoveAt(index);
        SelectedDecade = Decades.Count > 0 ? Decades[Math.Min(index, Decades.Count - 1)] : null;
        StatusText = "Changes apply when you save.";
    }

    public List<int> ToSettings() => LibraryDecadeSettings.Normalize(Decades.Select(d => d.Year!.Value)).ToList();
}
