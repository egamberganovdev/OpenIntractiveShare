using System.Globalization;
using System.Resources;

namespace OpenInteractiveShare.Pc.Localization;

/// <summary>
/// Access to the embedded UI strings defined in <c>Localization/Strings.resx</c>.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Manager = new(
        "OpenInteractiveShare.Pc.Localization.Strings",
        typeof(Strings).Assembly);

    /// <summary>
    /// Culture used for number and date formatting. Pinned to Uzbek (Latin,
    /// Uzbekistan) so diagnostics keep a stable appearance regardless of the OS
    /// culture. The UI language is selected separately by the resource lookup.
    /// </summary>
    public static CultureInfo Culture { get; set; } = CultureInfo.GetCultureInfo("uz-Latn-UZ");

    /// <summary>Returns the resource for <paramref name="key"/>, or the key itself when it is missing.</summary>
    public static string Get(string key) => Manager.GetString(key) ?? key;

    /// <summary>Returns the <paramref name="key"/> resource formatted with <paramref name="args"/>.</summary>
    public static string Format(string key, params object?[] args) =>
        string.Format(Culture, Get(key), args);
}
