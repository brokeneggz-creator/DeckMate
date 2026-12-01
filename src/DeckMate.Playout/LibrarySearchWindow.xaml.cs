using System.Windows;

namespace DeckMate.Playout;

/// <summary>
/// Interaction logic for LibrarySearchWindow.xaml — a thin shell hosting LibrarySearchPanel for
/// "split" mode (see Windows > Split Library and Decks in MainWindow).
/// </summary>
public partial class LibrarySearchWindow : Window
{
    public LibrarySearchWindow()
    {
        InitializeComponent();
    }
}
