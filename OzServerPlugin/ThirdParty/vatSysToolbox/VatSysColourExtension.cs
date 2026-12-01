using System.Windows.Markup;
using System.Windows.Media;
using vatsys;

namespace vatSysToolbox;

/// <summary>
/// Gives a vatSys colour from the profile as a brush.
/// </summary>
/// <remarks>
/// Vendored from vatSysToolbox (MIT) without its design-time fallback - see README.md.
/// The colour is a name, and not a <see cref="Colours.Identities"/> value. If the name is not a vatSys colour,
/// the view fails when it loads.
/// </remarks>
/// <example>
/// <code>
/// &lt;TextBlock Foreground="{local:VatSysColour InteractiveText}" /&gt;
/// </code>
/// </example>
[MarkupExtensionReturnType(typeof(SolidColorBrush))]
public class VatSysColourExtension : MarkupExtension
{
    public VatSysColourExtension()
    {
    }

    /// <param name="identity">The name of a <see cref="Colours.Identities"/> value (for example, <c>InteractiveText</c>).</param>
    public VatSysColourExtension(string identity)
    {
        Identity = identity;
    }

    /// <summary>
    /// The name of a <see cref="Colours.Identities"/> value (for example, <c>InteractiveText</c>).
    /// </summary>
    [ConstructorArgument("identity")]
    public string Identity { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (!Enum.TryParse<Colours.Identities>(Identity, out var identity) ||
            !Enum.IsDefined(typeof(Colours.Identities), identity))
            throw new ArgumentException($"{Identity} is not a vatSys colour.", nameof(Identity));

        return VatSysColours.GetColour(identity);
    }
}
