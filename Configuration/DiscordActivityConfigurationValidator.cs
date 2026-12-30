using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Configuration;

/// <summary>
/// Fails start-up on a guide that could never be opened, instead of when a member clicks its tab. The
/// OAuth credentials stay unchecked: dev and test hosts boot without them.
/// </summary>
public sealed partial class DiscordActivityConfigurationValidator : IValidateOptions<DiscordActivityConfiguration>
{
    private const string GuidesKey = $"{DiscordActivityConfiguration.SectionName}:{nameof(DiscordActivityConfiguration.Guides)}";

    public ValidateOptionsResult Validate(string? name, DiscordActivityConfiguration options)
    {
        var problems = new List<string>();
        var keys = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < options.Guides.Count; i++)
        {
            var guide = options.Guides[i];
            var path = $"{GuidesKey}:{i}";

            if (!KeyPattern().IsMatch(guide.Key))
            {
                problems.Add($"{path}:{nameof(guide.Key)} must be lower-case letters, digits and single hyphens, but is \"{guide.Key}\".");
            }
            else if (!keys.Add(guide.Key))
            {
                problems.Add($"{path}:{nameof(guide.Key)} \"{guide.Key}\" is used by another guide.");
            }

            if (string.IsNullOrWhiteSpace(guide.Name))
            {
                problems.Add($"{path}:{nameof(guide.Name)} is required.");
            }

            if (!Uri.TryCreate(guide.BaseUrl, UriKind.Absolute, out var url)
                || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            {
                problems.Add($"{path}:{nameof(guide.BaseUrl)} must be an http or https address, but is \"{guide.BaseUrl}\".");
            }
        }

        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }

    [GeneratedRegex(@"\A[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial Regex KeyPattern();
}
