using System.Windows;
using System.Windows.Controls;

namespace OzServerPlugin.Wpf;

// The base of every view in the plugin (each window's WPF content). There is no WPF Application in
// vatSys to hold app-wide resources, so the theme is merged into each view's own resources, here,
// before the derived view's InitializeComponent runs - which is what lets its XAML use the theme's
// StaticResources anywhere, the root element's own attributes included.
//
// NoOwnTypesInXaml: no XAML of the plugin's may create, or style by type, a control of the plugin's
// own (SectorTree, ArrivalBadge, ...). Put a plain host (a Border) in the XAML and fill it in the
// code-behind. When an update is applied as vatSys starts (LaunchHandover), two builds named
// OzServerPlugin are loaded at once, and WPF resolves the plugin's types in XAML to the first one,
// the outgoing build - whatever version the resource names. The incoming build's view then cannot
// cast that control to its own type: vatSys closed on opening the Sectors window after 0.3.8.7
// handed over to 0.3.8.8 (14 Dec 2026), and the Arrival List did the same. The root element (this
// class) and x:Static values are safe: the root is the view itself, and a static is only a value.
//
// "The plugin's own" includes vatSysToolbox (ThirdParty), which is compiled into the same DLL. Its
// CustomScrollBar was still named in every window's XAML and templates in 0.3.8.9, and failed in
// all of them after a launch-time update (15 Dec 2026); it is now built in code and put in place by
// ScrollBarHost. Its plain controls (BeveledBorder, Chevron) and VatSysColour may stay in XAML: the
// outgoing build's copy of a type with no XAML of its own, that nothing casts, draws the same.
// tools\HandoverTest's "windows" scenario opens every view with two builds loaded.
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
