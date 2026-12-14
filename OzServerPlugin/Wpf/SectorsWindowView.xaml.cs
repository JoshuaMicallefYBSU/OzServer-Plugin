namespace OzServerPlugin.Wpf;

// See SectorsWindowView.xaml. OzServerSectorsWindow fills the lists and wires up the buttons.
public partial class SectorsWindowView : VatSysView
{
    // Made here and put into the XAML's hosts, not named in the XAML - see VatSysView.NoOwnTypesInXaml.
    public SectorTree OwnedTree { get; } = new();
    public SectorTree RequestedTree { get; } = new();
    public SectorTree AvailableTree { get; } = new();

    public SectorsWindowView()
    {
        InitializeComponent();
        OwnedTreeHost.Child = OwnedTree;
        RequestedTreeHost.Child = RequestedTree;
        AvailableTreeHost.Child = AvailableTree;
    }
}
