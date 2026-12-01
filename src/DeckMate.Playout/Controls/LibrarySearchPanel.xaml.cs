using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Data;
using DeckMate.Core;
using DeckMate.Playout.ViewModels;
using DeckMate.Playout.Converters;

namespace DeckMate.Playout.Controls;

/// <summary>
/// Interaction logic for LibrarySearchPanel.xaml. Hosted either inside the standalone
/// LibrarySearchWindow ("split" mode) or embedded directly in MainWindow ("merge" mode) — the two
/// modes use separate instances, each with its own LibrarySearchViewModel querying the same DB.
/// </summary>
public partial class LibrarySearchPanel : UserControl
{
    private Point _dragStartPoint;
    private bool _isDragInProgress;

    public LibrarySearchPanel()
    {
        InitializeComponent();
        RebuildColumns();
        DataContextChanged += (_, _) => RebuildColumns();
    }

    private void RebuildColumns()
    {
        if (DataContext is not LibrarySearchViewModel vm) return;
        ResultsGrid.Columns.Clear();
        foreach (var name in vm.VisibleColumns.GetVisibleColumns())
        {
            var property = name switch
            {
                "Duration" => nameof(Track.DurationMs), "Intro" => nameof(Track.IntroMs),
                "Year" => nameof(Track.ReleaseYear), "Folder" => nameof(Track.FolderName),
                "Australian" => nameof(Track.IsAustralian),
                _ => name
            };
            var binding = new Binding(property);
            if (name is "Explicit" or "Australian")
            {
                ResultsGrid.Columns.Add(new DataGridCheckBoxColumn
                {
                    Header = name, Binding = binding, SortMemberPath = property,
                    Width = new DataGridLength(name == "Australian" ? 78 : 65), IsReadOnly = true
                });
                continue;
            }
            if (name is "Duration" or "Intro") binding.Converter = new DurationMsToTimeConverter();
            ResultsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = name, Binding = binding, SortMemberPath = property,
                Width = name switch
                {
                    "Title" or "Artist" => new DataGridLength(2, DataGridLengthUnitType.Star),
                    "Duration" => new DataGridLength(65),
                    "Intro" or "Year" => new DataGridLength(50),
                    _ => new DataGridLength(1, DataGridLengthUnitType.Star)
                }
            });
        }
    }

    private void ResultsGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
    }

    private void ResultsGrid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        // DoDragDrop below runs its own nested message loop while it blocks, which lets WPF
        // dispatch further MouseMove messages back into this very handler before the first call
        // returns — without this guard that reentrant call crashes the app.
        if (_isDragInProgress || e.LeftButton != MouseButtonState.Pressed) return;

        var current = e.GetPosition(null);
        if (Math.Abs(current.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        if (FindAncestor<DataGridRow>((DependencyObject)e.OriginalSource) is not { } row) return;
        if (row.DataContext is not Track track) return;

        _isDragInProgress = true;
        try
        {
            // Reuses DeckDropBehavior's existing file-drop handler — a deck doesn't need to know or
            // care whether a dropped file came from Windows Explorer or from this search list.
            var data = new DataObject(DataFormats.FileDrop, new[] { track.FilePath });
            DragDrop.DoDragDrop(row, data, DragDropEffects.Copy);
        }
        finally
        {
            _isDragInProgress = false;
        }
    }

    private static T? FindAncestor<T>(DependencyObject current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }
}
