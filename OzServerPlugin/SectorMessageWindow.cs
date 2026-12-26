using System;
using System.Windows.Forms;
using OzServerPlugin.Wpf;

namespace OzServerPlugin;

// Shared chrome for the plugin's message dialogs, matching OzServerSectorsWindow: vatSys's window
// frame around a WPF MessageView - the message in a sunken pane, in MMI.eurofont_winverysml, and a
// row of buttons along the bottom.
//
// The dialog is a fixed landscape width, so a sector list wraps into few lines. Its height follows
// the message, between the pane's MinHeight and MaxHeight (see MessageView.xaml); a longer message
// scrolls.
//
// Subclasses supply only the buttons: SectorConflictPromptWindow asks Yes/No and
// SectorNoticeWindow reports with a single OK (or, for the update notice, a single Restart).
public abstract class SectorMessageWindow : WpfForm
{
    readonly MessageView _view;

    protected SectorMessageWindow(string message, string caption)
    {
        Text = caption;
        MiddleClickClose = false;
        HasCloseButton = true;
        HideOnClose = false;

        // CenterScreen, not CenterParent, which only takes effect for ShowDialog. These windows are
        // shown with Show(): a modal dialog blocks the vatSys UI thread while the controller is
        // working traffic.
        StartPosition = FormStartPosition.CenterScreen;

        _view = new MessageView(message);
        SetView(_view, sizeToContent: true);
    }

    // One button along the bottom, after any added before it - so AddButton(Accept), AddButton(Reject)
    // puts Accept on the left.
    protected void AddButton(string text, Action onClick) => _view.AddButton(text, onClick);
}
