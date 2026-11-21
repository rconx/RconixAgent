using System.Globalization;
using System.Reflection;
using CounterStrikeSharp.API.Modules.Utils;
using NSubstitute;
using RconixAgent.Game;
using RconixAgent.Localization;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Localization;

public sealed class LocalizationTests
{
    private static readonly string[] PluralForms = ["one", "few", "many", "other"];

    private static IReadOnlyDictionary<string, string> English =>
        Translations.Embedded.GetTexts(Translations.FallbackLanguage)!;

    /// <summary>
    /// The keys of <see cref="Messages"/>, but for the plural keys, which lang files hold per plural form.
    /// </summary>
    private static IEnumerable<string> PlainKeys() => typeof(Messages)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral)
        .Select(field => (string)field.GetRawConstantValue()!)
        .Except(Messages.PluralKeys);

    [Fact]
    public void EnglishHasEveryMessage()
    {
        IReadOnlyDictionary<string, string> english = English;

        Assert.All(PlainKeys(), key => Assert.True(english.ContainsKey(key), $"en.json lacks {key}"));
        Assert.All(Messages.PluralKeys, key =>
        {
            Assert.True(english.ContainsKey(key + ".one"), $"en.json lacks {key}.one");
            Assert.True(english.ContainsKey(key + ".other"), $"en.json lacks {key}.other");
        });
    }

    public static IEnumerable<object[]> EmbeddedLanguages() =>
        Translations.Embedded.Languages.Order(StringComparer.Ordinal).Select(language => new object[] { language });

    [Theory]
    [InlineData("ru")]
    [InlineData("uk")]
    [InlineData("pl")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("tr")]
    [InlineData("pt")]
    public void LanguageIsEmbeddedInThePlugin(string language)
    {
        Assert.Contains(language, Translations.Embedded.Languages);
    }

    [Theory]
    [InlineData("de-AT", "Spieler kicken")]
    [InlineData("es-MX", "Expulsar jugador")]
    [InlineData("pt-BR", "Expulsar jogador")]
    [InlineData("pt", "Expulsar jogador")]
    [InlineData("pt-PT", "Expulsar jogador")]
    [InlineData("tr-TR", "Oyuncu at")]
    [InlineData("it", "Kick player")]
    public void RegionalLanguageUsesTheFileOfItsLanguage(string language, string text)
    {
        Assert.Equal(text, Translations.Embedded.Localize(CultureInfo.GetCultureInfo(language), Messages.AdminMenuKickPlayer));
    }

    [Theory]
    [MemberData(nameof(EmbeddedLanguages))]
    public void EveryLanguageHasOnlyKnownMessages(string language)
    {
        HashSet<string> known = [.. PlainKeys(), .. Messages.PluralKeys.SelectMany(key => PluralForms.Select(form => $"{key}.{form}"))];

        Assert.All(Translations.Embedded.GetTexts(language)!.Keys,
            key => Assert.True(known.Contains(key), $"{language}.json has the unused key {key}"));
    }

    [Theory]
    [MemberData(nameof(EmbeddedLanguages))]
    public void EveryLanguageHasEveryMessageWithTheSamePlaceholdersAsEnglish(string language)
    {
        IReadOnlyDictionary<string, string> texts = Translations.Embedded.GetTexts(language)!;

        Assert.All(PlainKeys(), key =>
        {
            Assert.True(texts.TryGetValue(key, out string? text), $"{language}.json lacks {key}");
            Assert.Equal(Placeholders(English[key]), Placeholders(text));
        });
    }

    /// <summary>
    /// Every count takes a plural form the language has, so that no duration falls back to another form.
    /// </summary>
    [Theory]
    [MemberData(nameof(EmbeddedLanguages))]
    public void EveryLanguageHasThePluralFormsItNeeds(string language)
    {
        IReadOnlyDictionary<string, string> texts = Translations.Embedded.GetTexts(language)!;
        CultureInfo culture = CultureInfo.GetCultureInfo(language);

        Assert.All(Messages.PluralKeys, key =>
        {
            for (long count = 0; count <= 200; count++)
            {
                string formKey = $"{key}.{LocalizationExtensions.PluralCategory(culture, count)}";
                Assert.True(texts.ContainsKey(formKey), $"{language}.json lacks {formKey}, needed for {count}");
            }
        });
    }

    [Fact]
    public void RussianDurationsAreDescribed()
    {
        IGameServer game = GameIn("ru");

        Assert.Equal("1 месяц 2 недели 5 дней", game.DescribeDuration(1, 49 * 86400));
        Assert.Equal("21 час 22 минуты", game.DescribeDuration(1, 21 * 3600 + 22 * 60));
        Assert.Equal("1д 6ч", game.ShortDuration(1, 108000));
    }

    private static string[] Placeholders(string text) =>
        [.. System.Text.RegularExpressions.Regex.Matches(text, @"\{\d+\}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1))
            .Select(match => match.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("en", 0, "other")]
    [InlineData("en", 1, "one")]
    [InlineData("en", 2, "other")]
    [InlineData("de", 1, "one")]
    [InlineData("fr", 0, "one")]
    [InlineData("fr", 2, "other")]
    [InlineData("pt-BR", 0, "one")]
    [InlineData("pt-PT", 0, "other")]
    [InlineData("ru", 1, "one")]
    [InlineData("ru", 3, "few")]
    [InlineData("ru", 5, "many")]
    [InlineData("ru", 11, "many")]
    [InlineData("ru", 12, "many")]
    [InlineData("ru", 21, "one")]
    [InlineData("ru", 22, "few")]
    [InlineData("ru", 111, "many")]
    [InlineData("uk", 24, "few")]
    [InlineData("pl", 1, "one")]
    [InlineData("pl", 21, "many")]
    [InlineData("pl", 22, "few")]
    [InlineData("cs", 3, "few")]
    [InlineData("cs", 5, "other")]
    [InlineData("zh", 1, "other")]
    public void PluralFormsFollowTheLanguage(string language, long count, string form)
    {
        Assert.Equal(form, LocalizationExtensions.PluralCategory(CultureInfo.GetCultureInfo(language), count));
    }

    [Fact]
    public void MissingPluralFormFallsBackToOther()
    {
        Translations translations = new(new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["ru"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["duration.days.one"] = "{0} день",
                ["duration.days.other"] = "{0} дн."
            }
        });
        CultureInfo russian = CultureInfo.GetCultureInfo("ru");

        Assert.Equal("1 день", translations.Plural(russian, Messages.DurationDays, 1));
        Assert.Equal("5 дн.", translations.Plural(russian, Messages.DurationDays, 5));
    }

    [Fact]
    public void ChatRepliesStartWithThePrefixAndHaveTheirColorTagsReplaced()
    {
        using GameThread gameThread = new();
        IGameServer game = TestGameServer.Create(gameThread);

        string reply = game.Chat(1, Messages.KickSelf);

        Assert.Equal($"{LocalizationExtensions.ChatPrefix}{ChatColors.LightRed}You cannot kick yourself.", reply);
    }

    [Fact]
    public void EnglishIsEmbeddedInThePlugin()
    {
        Assert.Contains(Translations.FallbackLanguage, Translations.Embedded.Languages);
    }

    [Theory]
    [InlineData("ru-RU", "Пинать")]
    [InlineData("ru", "Пинать")]
    [InlineData("de", "Kick player")]
    public void TextsAreLookedUpInTheLanguageThenItsParentsThenEnglish(string language, string text)
    {
        Translations translations = new(new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["en"] = new Dictionary<string, string>(StringComparer.Ordinal) { [Messages.AdminMenuKickPlayer] = "Kick player" },
            ["ru"] = new Dictionary<string, string>(StringComparer.Ordinal) { [Messages.AdminMenuKickPlayer] = "Пинать" }
        });

        Assert.Equal(text, translations.Localize(CultureInfo.GetCultureInfo(language), Messages.AdminMenuKickPlayer));
    }

    [Fact]
    public void MissingKeyIsReturnedAsIs()
    {
        Assert.Equal("no.such.key", Translations.Embedded.Localize(CultureInfo.GetCultureInfo("en"), "no.such.key"));
    }

    private static IGameServer GameIn(string language)
    {
        IGameServer game = Substitute.For<IGameServer>();
        game.GetLanguage(Arg.Any<int?>()).Returns(CultureInfo.GetCultureInfo(language));
        return game;
    }
}
