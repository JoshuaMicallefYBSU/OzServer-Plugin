using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using OzServerPlugin.Wpf;

namespace OzServerPlugin;

// Where a controller types their answer to a developer message (DeveloperMessages). Laid out like
// SectorMessageWindow - a sunken box holding the text, a row of buttons beneath (DeveloperReplyView)
// - with a text box in place of the message. Send stays open on a failure, with the reason, so
// nothing typed is lost.
public class DeveloperReplyWindow : WpfForm
{
    public const int MaxLength = 1000;

    readonly DeveloperReplyView _view;
    readonly Func<string, Task<string?>> _sendReply;

    // sendReply answers null when the reply arrived, otherwise the reason it did not.
    public DeveloperReplyWindow(string title, Func<string, Task<string?>> sendReply)
    {
        _sendReply = sendReply;

        Name = nameof(DeveloperReplyWindow);
        Text = "Reply to OzServer message";
        MiddleClickClose = false;
        HasCloseButton = true;
        HideOnClose = false;
        StartPosition = FormStartPosition.CenterScreen;

        _view = new DeveloperReplyView($"Re: {title}", MaxLength);
        // Fire-and-forget: SendAsync catches everything itself. Started under vatSys's context
        // (UiThread.FromWpf), so its continuations come back on the WinForms message loop.
        _view.SendButton.Click += (_, _) => UiThread.FromWpf(() => _ = SendAsync());
        _view.CancelButton.Click += (_, _) => UiThread.FromWpf(Close);
        SetView(_view, sizeToContent: true);

        FocusWhenShown(_view.Reply);
    }

    // Raised once the reply has reached OzServer, just before this window closes.
    public event Action? Sent;

    async Task SendAsync()
    {
        var body = _view.Reply.Text.Trim();
        if (body.Length == 0)
        {
            _view.Status.Text = "Type a reply first.";
            return;
        }

        _view.SendButton.IsEnabled = false;
        _view.Status.Text = "Sending...";

        string? failure;
        try
        {
            failure = await _sendReply(body);
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }

        if (IsDisposed)
            return;

        if (failure == null)
        {
            Sent?.Invoke();
            Close();
            return;
        }

        _view.SendButton.IsEnabled = true;
        _view.Status.Text = $"Not sent: {failure}";
    }
}
