using System.Globalization;
using RconixAgent.Game;
using static CounterStrikeSharp.API.Modules.Utils.ChatColors;

namespace RconixAgent.Localization;

/// <summary>
/// Builds the texts shown to a player, or to the server console for a null slot, in the language the game server
/// reports for them (<see cref="IGameServer.GetLanguage"/>), with the <see cref="Translations.Embedded"/> translations.
/// Must be used on the main game thread.
/// </summary>
public static class LocalizationExtensions
{
    /// <summary>
    /// Starts every chat reply; the leading space makes the game render the color that follows it.
    /// </summary>
    public static readonly string ChatPrefix = $" {LightBlue}[Rconix]{Default} ";

    private const long SecondsPerMonth = 30 * 86400;

    /// <summary>
    /// Translates the message with the key of <see cref="Messages"/>, replacing its color tags, such as {green}, with
    /// chat colors, and its placeholders, such as {0}, with the arguments; see <see cref="Translations.Localize"/>.
    /// </summary>
    public static string Localize(this IGameServer game, int? slot, string key, params object[] args) =>
        Translations.Embedded.Localize(game.GetLanguage(slot), key, args);

    /// <summary>
    /// A chat reply: the translated message after <see cref="ChatPrefix"/>.
    /// </summary>
    public static string Chat(this IGameServer game, int? slot, string key, params object[] args) =>
        ChatPrefix + game.Localize(slot, key, args);

    /// <inheritdoc cref="Translations.Plural"/>
    public static string Plural(this IGameServer game, int? slot, string key, long count) =>
        Translations.Embedded.Plural(game.GetLanguage(slot), key, count);

    /// <summary>
    /// Describes a ban duration in words, such as "1 week 2 days" or "Permanent"; a month is 30 days.
    /// </summary>
    public static string DescribeDuration(this IGameServer game, int? slot, long seconds)
    {
        if (seconds <= 0)
        {
            return game.Localize(slot, Messages.DurationPermanent);
        }

        (string Key, long Seconds)[] units =
        [
            (Messages.DurationMonths, SecondsPerMonth), (Messages.DurationWeeks, 7 * 86400), (Messages.DurationDays, 86400),
            (Messages.DurationHours, 3600), (Messages.DurationMinutes, 60), (Messages.DurationSeconds, 1)
        ];
        List<string> parts = [];
        foreach ((string key, long unitSeconds) in units)
        {
            long count = seconds / unitSeconds;
            seconds %= unitSeconds;
            if (count > 0)
            {
                parts.Add(game.Plural(slot, key, count));
            }
        }
        return string.Join(' ', parts);
    }

    /// <summary>
    /// Describes a ban duration in short, such as "1mo 1d 2h 30m", a month being 30 days; empty if it is permanent.
    /// </summary>
    public static string ShortDuration(this IGameServer game, int? slot, long seconds)
    {
        (string Key, long Seconds)[] units =
        [
            (Messages.ShortMonths, SecondsPerMonth), (Messages.ShortDays, 86400), (Messages.ShortHours, 3600),
            (Messages.ShortMinutes, 60), (Messages.ShortSeconds, 1)
        ];
        List<string> parts = [];
        foreach ((string key, long unitSeconds) in units)
        {
            long count = Math.Max(seconds, 0) / unitSeconds;
            seconds %= unitSeconds;
            if (count > 0)
            {
                parts.Add(game.Localize(slot, key, count));
            }
        }
        return string.Join(' ', parts);
    }

    /// <summary>
    /// The CLDR plural category of a whole number in the language: "one", "few", "many" or "other". Covers the
    /// languages whose rules for whole numbers differ from English; the others take "one" for 1 and "other" otherwise,
    /// which a lang file can still make "other" alone by giving the same text to both.
    /// </summary>
    internal static string PluralCategory(CultureInfo culture, long count)
    {
        long n = Math.Abs(count);
        switch (culture.TwoLetterISOLanguageName)
        {
            case "ru" or "uk" or "be":
                // 1, 21, 31… / 2–4, 22–24… / the rest, 11–14 included
                return n % 10 == 1 && n % 100 != 11 ? "one" : FewOrMany(n);
            case "pl":
                return n == 1 ? "one" : FewOrMany(n);
            case "cs" or "sk":
                if (n == 1)
                {
                    return "one";
                }
                return n is >= 2 and <= 4 ? "few" : "other";
            case "fr":
                return n <= 1 ? "one" : "other";
            case "pt" when !string.Equals(culture.Name, "pt-PT", StringComparison.Ordinal):
                return n <= 1 ? "one" : "other";
            case "zh" or "ja" or "ko" or "vi" or "th" or "id" or "ms":
                return "other";
            default:
                return n == 1 ? "one" : "other";
        }
    }

    /// <summary>
    /// The Slavic "few" for numbers ending in 2–4 but not 12–14, "many" for the rest.
    /// </summary>
    private static string FewOrMany(long n) => n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? "few" : "many";
}
