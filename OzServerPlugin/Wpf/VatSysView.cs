using System.Windows;
using System.Windows.Controls;

namespace OzServerPlugin.Wpf;

// The base of every view in the plugin (each window's WPF content). There is no WPF Application in
// vatSys to hold app-wide resources, so the theme is merged into each view's own resources, here,
// before the derived view's InitializeComponent runs - which is what lets its XAML use the theme's
// StaticResources anywhere, the root element's own attributes included.
public class VatSysView : UserControl
{
    // One instance for every view: its styles, templates and brushes are sealed or frozen once used,
    // so sharing it costs nothing and saves parsing Styles.xaml for every window opened.
    static Theme? _theme;

    public VatSysView()
    {
        _theme ??= new Theme();
        Resources.MergedDictionaries.Add(_theme);
        Style = (Style)_theme["ViewStyle"];
    }
}
