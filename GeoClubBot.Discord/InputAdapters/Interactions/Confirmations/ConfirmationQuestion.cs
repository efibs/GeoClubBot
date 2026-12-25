using MediatR;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;

/// <summary>What the bot asks before it deletes or ends something that cannot be brought back (#657).</summary>
/// <param name="Text">Names exactly what goes: the member, the date, how many.</param>
/// <param name="OnYes">
/// Does it and says what happened. It runs in the scope of the Yes button, long after the command's own scope
/// ended, so use only the <see cref="ISender"/> it is given and plain values. The use case must check again
/// that the thing still exists.
/// </param>
/// <param name="FailureMessage">The reply when <paramref name="OnYes"/> throws.</param>
/// <param name="IsOwnMatter">
/// The asker acts on their own things, which no lost role or permission can take from them.
/// </param>
public sealed record ConfirmationQuestion(
    string Text,
    Func<ISender, CancellationToken, Task<ConfirmationOutcome>> OnYes,
    string FailureMessage,
    bool IsOwnMatter = false);

/// <summary>What is said after a Yes.</summary>
/// <param name="IsPublic">Shown to the whole channel, as some commands always answered; else to the asker alone.</param>
public sealed record ConfirmationOutcome(IReadOnlyList<string> Messages, bool IsPublic = false)
{
    public static ConfirmationOutcome Private(string message) => new([message]);

    public static ConfirmationOutcome Public(string message) => new([message], IsPublic: true);
}
