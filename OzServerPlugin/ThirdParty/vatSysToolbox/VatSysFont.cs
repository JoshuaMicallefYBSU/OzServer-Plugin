using System.Windows;
using System.Windows.Media;
using vatsys;

namespace vatSysToolbox;

/// <summary>
/// The font that vatSys uses for its windows (<see cref="MMI.eurofont_winsml"/>).
/// </summary>
/// <remarks>Vendored from vatSysToolbox (MIT) without its design-time fallback - see README.md.</remarks>
public static class VatSysFont
{
    /// <summary>
    /// The font family.
    /// </summary>
    public static FontFamily Family { get; } = new(MMI.eurofont_winsml.FontFamily.Name);

    /// <summary>
    /// The font size. vatSys sizes its fonts in pixels, which are WPF units while vatSys runs without DPI scaling.
    /// </summary>
    public static double Size { get; } = MMI.eurofont_winsml.Size;

    /// <summary>
    /// The font weight.
    /// </summary>
    public static FontWeight Weight { get; } = MMI.eurofont_winsml.Bold ? FontWeights.Bold : FontWeights.Regular;
}
