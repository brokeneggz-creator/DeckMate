using System.Windows;
using System.Windows.Input;
using DeckMate.Core;

namespace DeckMate.Playout;

/// <summary>Modal password gate shown before opening Settings when an admin password is set.</summary>
public partial class PasswordPromptWindow : Window
{
    private readonly string _expectedHash;

    public PasswordPromptWindow(string expectedHash)
    {
        InitializeComponent();
        _expectedHash = expectedHash;
        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => TryAccept();

    private void PasswordInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) TryAccept();
    }

    private void TryAccept()
    {
        if (PasswordHasher.Verify(PasswordInput.Password, _expectedHash))
        {
            DialogResult = true;
        }
        else
        {
            ErrorText.Visibility = Visibility.Visible;
            PasswordInput.Clear();
            PasswordInput.Focus();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
