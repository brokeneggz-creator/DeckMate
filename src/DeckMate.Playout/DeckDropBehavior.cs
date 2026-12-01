using System.Windows;
using DeckMate.Playout.ViewModels;

namespace DeckMate.Playout;

/// <summary>Attached behavior enabling drag-and-drop of an MP3 file straight onto a deck card to quick-load it.</summary>
public static class DeckDropBehavior
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(DeckDropBehavior), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetEnabled(UIElement element, bool value) => element.SetValue(EnabledProperty, value);
    public static bool GetEnabled(UIElement element) => (bool)element.GetValue(EnabledProperty);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;

        if ((bool)e.NewValue)
        {
            element.DragOver += OnDragOver;
            element.Drop += OnDrop;
        }
        else
        {
            element.DragOver -= OnDragOver;
            element.Drop -= OnDrop;
        }
    }

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private static void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        if (sender is FrameworkElement { DataContext: DeckViewModel deck })
            deck.LoadFile(files[0]);
    }
}
