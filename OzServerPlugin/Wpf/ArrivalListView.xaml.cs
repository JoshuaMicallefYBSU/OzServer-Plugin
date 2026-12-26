using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using vatSysToolbox;

namespace OzServerPlugin.Wpf;

// See ArrivalListView.xaml. ArrivalListWindow puts the strips into Scroller.
public partial class ArrivalListView : VatSysView
{
    // Made here and put into the XAML's hosts, not named in the XAML - see VatSysView.NoOwnTypesInXaml.
    public ArrivalBadge ConnectedBadge { get; } = new();
    public ArrivalBadge FmpBadge { get; } = new();

    public ArrivalListView()
    {
        InitializeComponent();
        ConnectedBadgeHost.Child = ConnectedBadge;
        FmpBadgeHost.Child = FmpBadge;
        ScrollBarHost.Fill(ScrollBarSlot, Scroller);
    }
}

// One badge above the list: a flat block of colour with its text centred, in vatSys's window font,
// shrunk to fit when the badge is too narrow for it. Its hover text is WPF's own tooltip, which
// holds steady anywhere over it.
public sealed class ArrivalBadge : Border
{
    readonly TextBlock _text = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        FontFamily = VatSysFont.Family,
        FontWeight = VatSysFont.Weight,
        FontSize = VatSysFonts.WinSmall
    };

    public ArrivalBadge()
    {
        Child = new Viewbox { Child = _text, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(2, 0, 2, 0) };
        ToolTipService.SetInitialShowDelay(this, 300);
        ToolTipService.SetBetweenShowDelay(this, 100);
        ToolTipService.SetShowDuration(this, 30000);
    }

    public void Set(string text, Color back, Color fore, string tooltip)
    {
        if (_text.Text != text)
            _text.Text = text;
        if ((Background as SolidColorBrush)?.Color != back)
            Background = Frozen(back);
        if ((_text.Foreground as SolidColorBrush)?.Color != fore)
            _text.Foreground = Frozen(fore);
        // Replaced only when it differs, so a tooltip that is up is not hidden and shown again.
        if (ToolTip as string != tooltip)
            ToolTip = tooltip;
    }

    static SolidColorBrush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }
}
