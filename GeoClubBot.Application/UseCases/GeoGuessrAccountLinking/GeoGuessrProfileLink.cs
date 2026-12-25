using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace UseCases.UseCases.GeoGuessrAccountLinking;

/// <summary>Reads and writes links to GeoGuessr profiles; shared by Discord and the dashboard (#639).</summary>
public static partial class GeoGuessrProfileLink
{
    /// <summary>What members are told when <see cref="TryParseUserId"/> finds no profile in what they gave.</summary>
    public const string InvalidMessage =
        "That is not a link to a GeoGuessr profile. It should look like " +
        "https://www.geoguessr.com/user/62c353a29d0d57e7b9a3383f; the id at its end is enough, too.";

    /// <summary>
    /// The user id (lower case) in a profile link of any form: with or without scheme, <c>www</c>, language,
    /// trailing slash, query or fragment, inside <c>&lt;&gt;</c>, or just the id itself.
    /// </summary>
    public static bool TryParseUserId(string? input, [NotNullWhen(true)] out string? userId)
    {
        var text = (input ?? string.Empty).Trim();
        if (text.StartsWith('<') && text.EndsWith('>'))
        {
            text = text[1..^1].Trim();
        }

        var match = ProfileRegex().Match(text);
        userId = match.Success ? match.Groups["id"].Value.ToLowerInvariant() : null;
        return match.Success;
    }

    public static string For(string userId) => $"https://www.geoguessr.com/user/{userId}";

    [GeneratedRegex(
        @"^(?:(?:https?://)?(?:www\.)?geoguessr\.com/(?:[a-z]{2}(?:-[a-z]{2,4})?/)?user/(?<id>[0-9a-f]{24})/?(?:[?#]\S*)?|(?<id>[0-9a-f]{24}))\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProfileRegex();
}
