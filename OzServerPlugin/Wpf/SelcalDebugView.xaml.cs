namespace OzServerPlugin.Wpf;

// See SelcalDebugView.xaml. SelcalDebugWindow wires up the controls.
public partial class SelcalDebugView : VatSysView
{
    public SelcalDebugView()
    {
        InitializeComponent();
        ScrollBarHost.Attach(Samples, "PART_ScrollViewer");
        ScrollBarHost.Attach(Output, "PART_ContentHost");
    }
}
