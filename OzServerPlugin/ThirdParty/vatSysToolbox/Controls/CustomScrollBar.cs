using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using vatsys;

namespace vatSysToolbox.Controls;

/// <summary>
/// A scroll bar with the vatSys style. Set <see cref="ScrollViewer"/> to the scroll viewer that it controls.
/// </summary>
/// <remarks>
/// Changed from upstream (see README.md): built in code rather than from its own XAML, and named in no XAML of
/// the plugin's - put it in a host from code. When an update is applied as vatSys starts, two builds of the
/// plugin are loaded at once, and XAML gets the plugin's own types (this one, and the parts its XAML named)
/// from the first build loaded, so a scroll bar from XAML failed to load in every window (15 Dec 2026). See
/// OzServerPlugin.Wpf.VatSysView.
/// </remarks>
public class CustomScrollBar : UserControl
{
    bool _isDragging;
    Point _lastMousePosition;

    readonly Chevron PART_ScrollUpButton;
    readonly Chevron PART_ScrollDownButton;
    readonly Grid PART_Track;
    readonly Border PART_Thumb;

    /// <summary>
    /// Identifies the <see cref="ScrollViewer"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty ScrollViewerProperty =
        DependencyProperty.Register(
            nameof(ScrollViewer),
            typeof(ScrollViewer),
            typeof(CustomScrollBar),
            new PropertyMetadata(null, OnScrollViewerChanged));

    /// <summary>
    /// The scroll viewer that the scroll bar controls.
    /// </summary>
    public ScrollViewer? ScrollViewer
    {
        get => (ScrollViewer?)GetValue(ScrollViewerProperty);
        set => SetValue(ScrollViewerProperty, value);
    }

    /// <summary>
    /// Makes a scroll bar.
    /// </summary>
    public CustomScrollBar()
    {
        // What upstream's CustomScrollBar.xaml laid out: a sunken bevel round a WindowButtonSelected
        // well, a chevron button at each end, and between them the track with a raised thumb.
        PART_ScrollUpButton = MakeChevron(Direction.Up);
        PART_ScrollDownButton = MakeChevron(Direction.Down);
        PART_ScrollDownButton.Background = System.Windows.Media.Brushes.Transparent;
        Grid.SetRow(PART_ScrollDownButton, 2);

        PART_Thumb = new Border
        {
            Background = VatSysColours.GetColour(Colours.Identities.WindowBackground),
            Height = 20,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new BeveledBorder
            {
                BevelType = BevelType.Raised,
                BorderThickness = Bevel.BorderThickness,
                Child = new Border { Background = VatSysColours.GetColour(Colours.Identities.WindowBackground) }
            }
        };

        PART_Track = new Grid
        {
            Background = System.Windows.Media.Brushes.Transparent,
            Margin = new Thickness(0, 1, 0, 1),
            Children = { PART_Thumb }
        };
        Grid.SetRow(PART_Track, 1);

        var layout = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = new GridLength(14) },
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
                new RowDefinition { Height = new GridLength(14) }
            },
            Children = { PART_ScrollUpButton, PART_Track, PART_ScrollDownButton }
        };

        Content = new BeveledBorder
        {
            BevelType = BevelType.Sunken,
            BorderThickness = Bevel.BorderThickness,
            Child = new Border
            {
                Background = VatSysColours.GetColour(Colours.Identities.WindowButtonSelected),
                Padding = new Thickness(1),
                Child = layout
            }
        };

        // Wired once, here: upstream wired them on every Loaded, so a scroll bar taken out of the
        // tree and put back scrolled twice per click.
        PART_ScrollUpButton.MouseLeftButtonDown += OnUpButtonClick;
        PART_ScrollDownButton.MouseLeftButtonDown += OnDownButtonClick;
        PART_Thumb.MouseLeftButtonDown += OnThumbMouseDown;
        PART_Thumb.MouseLeftButtonUp += OnThumbMouseUp;
        PART_Thumb.MouseMove += OnThumbMouseMove;

        Loaded += UserControl_Loaded;
    }

    // Each button is 16 x 16 with the padding and the track's margin, as in vatSys; the chevrons are
    // 12 x 12 at its centre. (vatSys's are 13 x 13, 1 pixel right of centre.)
    static Chevron MakeChevron(Direction direction) => new()
    {
        Width = 12,
        Height = 12,
        Direction = direction,
        Foreground = VatSysColours.GetColour(Colours.Identities.WindowBackground),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        // Force initial update
        Dispatcher.BeginInvoke(new Action(() => UpdateScrollBar()));
        UpdateScrollBar();
    }

    static void OnScrollViewerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CustomScrollBar scrollBar)
        {
            if (e.OldValue is ScrollViewer oldScrollViewer)
            {
                oldScrollViewer.ScrollChanged -= scrollBar.OnScrollChanged;
            }

            if (e.NewValue is ScrollViewer newScrollViewer)
            {
                newScrollViewer.ScrollChanged += scrollBar.OnScrollChanged;
            }

            scrollBar.UpdateScrollBar();
        }
    }

    void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        UpdateScrollBar();
    }

    void OnUpButtonClick(object sender, MouseButtonEventArgs e)
    {
        ScrollViewer?.LineUp();
    }

    void OnDownButtonClick(object sender, MouseButtonEventArgs e)
    {
        ScrollViewer?.LineDown();
    }

    void OnThumbMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (PART_Thumb != null && PART_Track != null)
        {
            _isDragging = true;
            _lastMousePosition = e.GetPosition(PART_Thumb);
            PART_Thumb.CaptureMouse();
        }
    }

    void OnThumbMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (PART_Thumb != null && _isDragging)
        {
            _isDragging = false;
            PART_Thumb.ReleaseMouseCapture();
        }
    }

    void OnThumbMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDragging && PART_Track != null && ScrollViewer != null && ScrollViewer.ScrollableHeight > 0)
        {
            var currentTrackPosition = e.GetPosition(PART_Track);
            var trackHeight = PART_Track.ActualHeight;
            var thumbHeight = PART_Thumb?.ActualHeight ?? 20;
            var scrollableTrackHeight = trackHeight - thumbHeight;

            if (scrollableTrackHeight > 0)
            {
                // Calculate where the thumb should be positioned
                // currentTrackPosition.Y is where the mouse is relative to track
                // _lastMousePosition.Y is the offset within the thumb where the mouse was clicked
                var desiredThumbTop = currentTrackPosition.Y - _lastMousePosition.Y;

                // Clamp to valid range
                var clampedThumbTop = Math.Max(0, Math.Min(scrollableTrackHeight, desiredThumbTop));

                // Convert thumb position to scroll offset
                var scrollRatio = clampedThumbTop / scrollableTrackHeight;
                var newScrollOffset = scrollRatio * ScrollViewer.ScrollableHeight;

                ScrollViewer.ScrollToVerticalOffset(newScrollOffset);
            }
        }
    }

    void UpdateScrollBar()
    {
        if (PART_Thumb == null || PART_Track == null)
            return;

        // Always show the thumb for this UI style
        PART_Thumb.Visibility = Visibility.Visible;

        if (ScrollViewer == null)
        {
            // Default thumb when no ScrollViewer
            PART_Thumb.Height = 20;
            PART_Thumb.Margin = new Thickness(1, 0, 1, 0);
            return;
        }

        var viewportHeight = ScrollViewer.ViewportHeight;
        var contentHeight = ScrollViewer.ExtentHeight;
        var scrollOffset = ScrollViewer.VerticalOffset;

        // Calculate thumb size and position
        var trackHeight = PART_Track.ActualHeight;

        if (trackHeight <= 0)
        {
            // Track not ready yet
            return;
        }

        double thumbHeight;
        double thumbPosition;

        if (contentHeight <= viewportHeight || ScrollViewer.ScrollableHeight <= 0)
        {
            // No scrolling needed - thumb takes full track height
            thumbHeight = trackHeight;
            thumbPosition = 0;
        }
        else
        {
            // Calculate proportional thumb based on viewport to content ratio
            var ratio = viewportHeight / contentHeight;
            thumbHeight = Math.Max(20, ratio * trackHeight); // Minimum 20px height
            var scrollableHeight = trackHeight - thumbHeight;
            thumbPosition = scrollableHeight * (scrollOffset / ScrollViewer.ScrollableHeight);
        }

        PART_Thumb.Height = thumbHeight;
        PART_Thumb.Margin = new Thickness(1, thumbPosition, 1, 0);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        UpdateScrollBar();
    }
}
