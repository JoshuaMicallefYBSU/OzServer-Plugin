using System.Windows;
using System.Windows.Controls;
using vatSysToolbox.Controls;

namespace OzServerPlugin.Wpf;

// Puts vatSys's scroll bar (vatSysToolbox's CustomScrollBar) where a template leaves room for one.
//
// The ListBox template (Styles.xaml) and the multi-line TextBox (Theme.xaml) draw their scroll bar
// beside an inner ScrollViewer, and name neither CustomScrollBar nor any other type of the plugin's
// own: an empty Border, PartName, stands in its place - see VatSysView.NoOwnTypesInXaml. A control
// with one of those templates calls Attach once; the scroll bar is made by this build, in code,
// whenever the template is applied. A view's own XAML does the same with a named Border, filled in
// its code-behind.
public static class ScrollBarHost
{
    public const string PartName = "PART_ScrollBarHost";

    // scrollViewerPart: the template's ScrollViewer the bar scrolls - PART_ScrollViewer in the
    // ListBox's, PART_ContentHost in the TextBox's.
    public static void Attach(Control control, string scrollViewerPart)
    {
        // Loaded comes after the template is applied, every time the control enters a window.
        control.Loaded += (_, _) => Fill(control, scrollViewerPart);
        Fill(control, scrollViewerPart);
    }

    // A scroll bar for scroller, in host. For a host in the view's own XAML.
    public static CustomScrollBar Fill(Decorator host, ScrollViewer scroller)
    {
        var bar = new CustomScrollBar { ScrollViewer = scroller };
        host.Child = bar;
        return bar;
    }

    static void Fill(Control control, string scrollViewerPart)
    {
        if (control.Template?.FindName(PartName, control) is not Decorator { Child: null } host
            || control.Template.FindName(scrollViewerPart, control) is not ScrollViewer scroller)
            return;

        Fill(host, scroller);
    }
}
