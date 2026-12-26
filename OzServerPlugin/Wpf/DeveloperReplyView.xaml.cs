namespace OzServerPlugin.Wpf;

// See DeveloperReplyView.xaml. DeveloperReplyWindow wires up the buttons.
public partial class DeveloperReplyView : VatSysView
{
    public DeveloperReplyView(string subject, int maxLength)
    {
        InitializeComponent();
        Subject.Text = subject;
        Reply.MaxLength = maxLength;
        ScrollBarHost.Attach(Reply, "PART_ContentHost");
    }
}
