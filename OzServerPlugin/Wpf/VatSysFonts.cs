using vatsys;

namespace OzServerPlugin.Wpf;

// The sizes of vatSys's Terminus fonts, for WPF. All share vatSysToolbox's VatSysFont.Family and
// weight; only the size differs. vatSys sizes them in pixels, which are WPF units while vatSys runs
// without DPI scaling - as it does, so that its own GDI drawing is not blurred.
//
// Which vatSys draws with what:
//  - Small (MMI.eurofont_sml, 18): GenericButton's text, and the testing notice.
//  - WinSmall (MMI.eurofont_winsml, 16): BaseForm's font, which its lists, labels and title inherit.
//  - WinVerySmall (MMI.eurofont_winverysml, 14): the plugin's message dialogs.
public static class VatSysFonts
{
    public static double Small { get; } = MMI.eurofont_sml.Size;
    public static double WinSmall { get; } = MMI.eurofont_winsml.Size;
    public static double WinVerySmall { get; } = MMI.eurofont_winverysml.Size;
}
