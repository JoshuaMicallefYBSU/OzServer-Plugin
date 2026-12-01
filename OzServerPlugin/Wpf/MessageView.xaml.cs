using System;
using System.Windows;
using System.Windows.Controls;

namespace OzServerPlugin.Wpf;

// See MessageView.xaml.
public partial class MessageView : VatSysView
{
    // Each button is at least this wide, and otherwise as wide as its label on one line plus
    // ButtonTextPadding either side - a fixed width wrapped a longer label ("Close vatSys") onto two
    // lines.
    const double ButtonMinWidth = 110;
    const double ButtonHeight = 30;
    const double ButtonGap = 8;
    const double ButtonTextPadding = 12;

    public MessageView(string message)
    {
        InitializeComponent();
        Message.Text = message;

        // The scroll bar is there only when there is something to scroll, as the WinForms
        // RichTextBox's was.
        Scroller.ScrollChanged += (_, _) =>
            ScrollBar.Visibility = Scroller.ScrollableHeight > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Laid out left to right in the order given, so AddButton(Accept), AddButton(Reject) puts
    // Accept on the left.
    public Button AddButton(string text, Action onClick)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = text, Margin = new Thickness(ButtonTextPadding, 0, ButtonTextPadding, 0) },
            MinWidth = ButtonMinWidth,
            Height = ButtonHeight,
            Margin = new Thickness(Buttons.Children.Count == 0 ? 0 : ButtonGap, 0, 0, 0)
        };
        button.Click += (_, _) => onClick();
        Buttons.Children.Add(button);
        return button;
    }
}
