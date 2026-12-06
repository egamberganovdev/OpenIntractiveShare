using System.Windows.Markup;

namespace OpenInteractiveShare.Pc.Localization;

/// <summary>
/// XAML markup extension that resolves a resource key through <see cref="Strings"/>,
/// for example <c>{loc:Loc Key=ConnectButton}</c>.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) => Strings.Get(Key);
}
