using System.Globalization;
using System.Reflection;
using System.Text.Json;
using CounterStrikeSharp.API.Modules.Utils;

namespace RconixAgent.Localization;

/// <summary>
/// The texts of <see cref="Messages"/> per language, from the lang/&lt;language&gt;.json files embedded in the plugin,
/// so that it installs without a lang folder. A text is looked up in the language, then in its parents, e.g. pt-BR then
/// pt, then in English; a key no language has is returned as is.
/// </summary>
public sealed class Translations
{
    public const string FallbackLanguage = "en";

    private const string ResourcePrefix = "lang.";
    private const string ResourceSuffix = ".json";

    private static readonly Lazy<Translations> EmbeddedTranslations = new(LoadEmbedded);

    /// <summary>
    /// The chat colors by their tags, such as {green}, which texts use in place of the control characters.
    /// </summary>
    private static readonly IReadOnlyList<(string Tag, string Color)> ColorTags = typeof(ChatColors)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => ($"{{{field.Name}}}", field.GetValue(null)?.ToString() ?? ""))
        .ToList();

    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _languages;

    /// <param name="languages">The texts by language name, such as "en" or "pt", then by key, with color tags.</param>
    public Translations(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> languages)
    {
        _languages = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach ((string language, IReadOnlyDictionary<string, string> texts) in languages)
        {
            _languages[language] = texts.ToDictionary(pair => pair.Key, pair => ReplaceColorTags(pair.Value), StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// The translations embedded in the plugin.
    /// </summary>
    public static Translations Embedded => EmbeddedTranslations.Value;

    public IEnumerable<string> Languages => _languages.Keys;

    /// <summary>
    /// The texts of the language, with their color tags replaced; null if there are none.
    /// </summary>
    public IReadOnlyDictionary<string, string>? GetTexts(string language) =>
        _languages.GetValueOrDefault(language);

    /// <summary>
    /// Translates the message into the language, replacing its placeholders, such as {0}, with the arguments.
    /// </summary>
    public string Localize(CultureInfo culture, string key, params object[] args)
    {
        for (CultureInfo current = culture; !string.IsNullOrEmpty(current.Name); current = current.Parent)
        {
            if (TryGetText(current.Name, key, out string? text))
            {
                return string.Format(current, text, args);
            }
        }
        return TryGetText(FallbackLanguage, key, out string? fallback)
            ? string.Format(CultureInfo.InvariantCulture, fallback, args)
            : key;
    }

    /// <summary>
    /// Translates a key of <see cref="Messages.PluralKeys"/> in the plural form that the count takes in the language,
    /// falling back to the "other" form when the lang file lacks that form.
    /// </summary>
    public string Plural(CultureInfo culture, string key, long count)
    {
        string formKey = $"{key}.{LocalizationExtensions.PluralCategory(culture, count)}";
        string text = Localize(culture, formKey, count);
        return string.Equals(text, formKey, StringComparison.Ordinal) ? Localize(culture, key + ".other", count) : text;
    }

    private bool TryGetText(string language, string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? text)
    {
        text = null;
        return _languages.TryGetValue(language, out IReadOnlyDictionary<string, string>? texts) &&
               texts.TryGetValue(key, out text);
    }

    private static string ReplaceColorTags(string text)
    {
        foreach ((string tag, string color) in ColorTags)
        {
            text = text.Replace(tag, color, StringComparison.OrdinalIgnoreCase);
        }
        return text;
    }

    /// <summary>
    /// Reads the lang/&lt;language&gt;.json files embedded in the plugin, as resources named lang.&lt;language&gt;.json.
    /// </summary>
    private static Translations LoadEmbedded()
    {
        Assembly assembly = typeof(Translations).Assembly;
        Dictionary<string, IReadOnlyDictionary<string, string>> languages = new(StringComparer.OrdinalIgnoreCase);
        foreach (string name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) ||
                !name.EndsWith(ResourceSuffix, StringComparison.Ordinal))
            {
                continue;
            }

            using Stream stream = assembly.GetManifestResourceStream(name)!;
            string language = name[ResourcePrefix.Length..^ResourceSuffix.Length];
            languages[language] = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                                  ?? throw new InvalidDataException($"The translations {name} are empty");
        }
        return new Translations(languages);
    }
}
