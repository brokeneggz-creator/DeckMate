using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeckMate.Core;
using DeckMate.Playout.ViewModels;

namespace DeckMate.Playout;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    
    

    private LibrarySearchWindow? _librarySearchWindow;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => FitToHalfScreen();
        Closed += (_, _) => (DataContext as DeckGridViewModel)?.Dispose();
    }

    private void FitToHalfScreen()
    {
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        var work = SystemParameters.WorkArea;
        MinWidth = Math.Min(680, 960 / dpi.DpiScaleX);
        MinHeight = Math.Min(660, work.Height);
        Width = Math.Min(960 / dpi.DpiScaleX, work.Width / 2);
        Height = work.Height;
        Left = work.Left;
        Top = work.Top;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
        => (DataContext as DeckGridViewModel)?.RefreshAll();

    private void Exit_Click(object sender, RoutedEventArgs e)
        => Application.Current.Shutdown();

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        var passwordHash = SettingsStore.Load().AdminPasswordHash;
        if (!string.IsNullOrEmpty(passwordHash))
        {
            var prompt = new PasswordPromptWindow(passwordHash) { Owner = this };
            if (prompt.ShowDialog() != true) return;
        }

        var settingsWindow = new SettingsWindow { Owner = this };
        settingsWindow.SettingsSaved += settings =>
        {
            (DataContext as DeckGridViewModel)?.ApplySettings(settings);
            EmbeddedLibraryBorder.Child = new Controls.LibrarySearchPanel();
            if (_librarySearchWindow is { IsLoaded: true })
                _librarySearchWindow.Content = new Controls.LibrarySearchPanel();
        };
        settingsWindow.ShowDialog();
    }

    /// <summary>Embeds the library panel in this window and closes the standalone popup if it's open.</summary>
    private void MergeWindows_Click(object sender, RoutedEventArgs e)
    {
        if (_librarySearchWindow is { IsLoaded: true })
        {
            _librarySearchWindow.Close();
            _librarySearchWindow = null;
        }

        LibraryRow.Height = new GridLength(230); LibraryRow.MinHeight = 180;
        EmbeddedLibraryBorder.Visibility = Visibility.Visible;
        
    }

    /// <summary>Hides the embedded panel and shows the library search as its own window instead.</summary>
    private void SplitWindows_Click(object sender, RoutedEventArgs e)
    {
        EmbeddedLibraryBorder.Visibility = Visibility.Collapsed;
        LibraryRow.MinHeight = 0; LibraryRow.Height = new GridLength(0);
        

        if (_librarySearchWindow is null || !_librarySearchWindow.IsLoaded)
        {
            _librarySearchWindow = new LibrarySearchWindow { Owner = this };
            _librarySearchWindow.Closed += (_, _) => _librarySearchWindow = null;
            _librarySearchWindow.Show();
        }
        else
        {
            _librarySearchWindow.Activate();
        }
    }

    private void Scrubber_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider { DataContext: DeckViewModel deck })
            deck.BeginScrub();
    }

    private void Scrubber_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Slider { DataContext: DeckViewModel deck } slider)
            deck.CompleteScrub(slider.Value);
    }
}

