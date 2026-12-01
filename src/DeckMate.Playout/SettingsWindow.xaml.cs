using System.Windows;
using DeckMate.Core;
using DeckMate.Playout.ViewModels;

namespace DeckMate.Playout;

/// <summary>
/// Interaction logic for SettingsWindow.xaml
/// </summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        if (DataContext is SettingsWindowViewModel vm)
            vm.SettingsSaved += _ => Close();
    }

    /// <summary>Lets MainWindow apply the saved settings live to the running decks.</summary>
    public event Action<AppSettings>? SettingsSaved
    {
        add { if (DataContext is SettingsWindowViewModel vm) vm.SettingsSaved += value; }
        remove { if (DataContext is SettingsWindowViewModel vm) vm.SettingsSaved -= value; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsWindowViewModel vm)
        {
            if (!vm.TryApplyPasswordChange(NewPasswordBox.Password, ConfirmPasswordBox.Password, out var error))
            {
                MessageBox.Show(error, "Admin Password", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            vm.SaveCommand.Execute(null);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
