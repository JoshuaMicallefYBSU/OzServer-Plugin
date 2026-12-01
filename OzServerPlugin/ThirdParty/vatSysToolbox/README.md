# vatSysToolbox (vendored)

The WPF hosting and theming pieces of [vatSysToolbox](https://github.com/YuKitsune/vatSysToolbox)
by Eoin Motherway, MIT licensed (see `LICENSE`), copied from commit `20b0012` (2026-11-21).

Copied as source rather than taken as the `vatSysToolbox` NuGet package because the package is
published only to a GitHub Packages feed that needs a personal access token, and the toolbox's
README requires merging it into the plugin DLL with ILRepack. The plugin ships as the single
`OzServerPlugin.dll`, so the source is compiled straight into it instead.

What is here, and what changed from upstream:

- `Styles.xaml` - unchanged. The plugin's additions are in `Wpf\Theme.xaml`, which merges it.
- `VatSysColours.cs`, `VatSysColourExtension.cs`, `VatSysFont.cs` - the design-time fallbacks are
  removed. Upstream decides it is in the XAML designer when the process is not named `vatSys`,
  which is also true of `tools\WindowShots`, and that harness must draw with the profile's real
  colours and fonts.
- `Controls\` - `Bevel`, `BevelType`, `BeveledBorder`, `Chevron` and `CustomScrollBar`, unchanged.
- `Converters\` - unchanged.

Not copied: the dependency-injection helpers, `WindowManager`, `PopupForm`, messaging, the work
queue, and `DpiAwareness` (which writes vatSys's DPI compatibility flag and restarts vatSys). The
plugin's own `WpfForm` (in `Wpf\`) is based on the toolbox's `VatSysForm`.
