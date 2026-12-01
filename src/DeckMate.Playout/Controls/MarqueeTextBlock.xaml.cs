using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeckMate.Playout.Controls;

/// <summary>
/// Shows text normally when it fits; when it's wider than the control, slowly scrolls back and forth
/// so all of it is readable. Built on ScrollViewer rather than a manually-measured RenderTransform:
/// ScrollViewer's own ScrollableWidth (ExtentWidth - ViewportWidth) is computed natively by WPF's
/// layout system against the TextBlock's true full-content width, which a hand-rolled Measure() call
/// kept getting wrong across several attempts (the text itself was being arranged/clipped smaller than
/// its natural width before the transform ever got applied, so no calculated distance could reveal it).
/// </summary>
public partial class MarqueeTextBlock : UserControl
{
    private const double PixelsPerTick = 1.2;
    private const int TickIntervalMs = 30;
    private const int PauseTicks = 40; // ~1.2s pause at each end before reversing

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(MarqueeTextBlock),
        new PropertyMetadata(string.Empty, OnTextChanged));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private readonly DispatcherTimer _timer;
    private double _offset;
    private int _direction = 1;
    private int _pauseTicksRemaining;

    public MarqueeTextBlock()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TickIntervalMs) };
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => ResetAndEvaluate();
        SizeChanged += (_, _) => ResetAndEvaluate();
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (MarqueeTextBlock)d;
        control.PART_Text.Text = (string)e.NewValue;
        control.ResetAndEvaluate();
    }

    private void ResetAndEvaluate()
    {
        _offset = 0;
        _direction = 1;
        _pauseTicksRemaining = PauseTicks;
        PART_Scroll.ScrollToHorizontalOffset(0);

        // Defer to after layout settles so ScrollableWidth reflects the final, real extent.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _timer.Stop();
            if (PART_Scroll.ScrollableWidth > 0)
                _timer.Start();
        });
    }

    private void Tick()
    {
        var maxOffset = PART_Scroll.ScrollableWidth;
        if (maxOffset <= 0)
        {
            _timer.Stop();
            return;
        }

        if (_pauseTicksRemaining > 0)
        {
            _pauseTicksRemaining--;
            return;
        }

        _offset += _direction * PixelsPerTick;

        if (_offset >= maxOffset)
        {
            _offset = maxOffset;
            _direction = -1;
            _pauseTicksRemaining = PauseTicks;
        }
        else if (_offset <= 0)
        {
            _offset = 0;
            _direction = 1;
            _pauseTicksRemaining = PauseTicks;
        }

        PART_Scroll.ScrollToHorizontalOffset(_offset);
    }
}
