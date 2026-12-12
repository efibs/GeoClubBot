using Constants;
using Discord;
using Discord.Interactions;
using UseCases.UseCases.AI.Quiz;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AI;

/// <summary>The 🚩 under each quiz question, and the admins' Retire / Reinstate buttons (#582).</summary>
public partial class AiModule
{
    [ComponentInteraction($"{ComponentIds.AiQuizReportButtonId}:*", ignoreGroupNames: true)]
    public Task QuizReportAsync(string roundId) =>
        ExecuteAsync(async _ =>
        {
            if (!Guid.TryParseExact(roundId, "N", out var id))
            {
                await FollowupAsync("That button is no question I know.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            await FollowupAsync("🚩 What is wrong with this question?", components: AiQuizFormatter.ReportReasons(id), ephemeral: true)
                .ConfigureAwait(false);
        }, ephemeral: true, failureMessage: "The report could not be started just now.");

    [ComponentInteraction($"{ComponentIds.AiQuizReportReasonButtonId}:*:*", ignoreGroupNames: true)]
    public Task QuizReportReasonAsync(string roundId, string reason) =>
        ExecuteAsync(async ct =>
        {
            if (AiQuizFormatter.ReadReportReason(roundId, reason) is not { } report)
            {
                await FollowupAsync("That button is no reason I know.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            var result = await Mediator.Send(new ReportQuizQuestionCommand(report.RoundId, Context.User.Id, IsQuizAdmin(), report.Reason), ct)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                await FollowupFailureAsync(result.Error).ConfigureAwait(false);
                return;
            }

            await FollowupAsync(AiQuizFormatter.ReportThanks(result.Value, report.Reason), ephemeral: true).ConfigureAwait(false);
        }, ephemeral: true, failureMessage: "Your report could not be recorded just now.");

    [ComponentInteraction($"{ComponentIds.AiQuizRetireButtonId}:*:*", ignoreGroupNames: true)]
    public Task QuizRetireAsync(string chunkId, string kind) => SetRetiredAsync(chunkId, kind, retire: true);

    [ComponentInteraction($"{ComponentIds.AiQuizReinstateButtonId}:*:*", ignoreGroupNames: true)]
    public Task QuizReinstateAsync(string chunkId, string kind) => SetRetiredAsync(chunkId, kind, retire: false);

    private Task SetRetiredAsync(string chunkId, string kind, bool retire) =>
        ExecuteAsync(async ct =>
        {
            if (!IsQuizAdmin())
            {
                await FollowupAsync("Only admins can retire or reinstate quiz questions.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            if (AiQuizFormatter.ReadQuestionId(chunkId, kind) is not { } question)
            {
                await FollowupAsync("That button is no question I know.", ephemeral: true).ConfigureAwait(false);
                return;
            }

            var result = await Mediator.Send(new SetQuizQuestionRetiredCommand(question.ChunkId, question.Kind, Context.User.Id, retire), ct)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                await FollowupFailureAsync(result.Error).ConfigureAwait(false);
                return;
            }

            // The button under the report turns into its opposite, so the next admin sees the state.
            if (Context.Interaction is IComponentInteraction { Message: { } message })
            {
                await message.ModifyAsync(properties =>
                        properties.Components = AiQuizFormatter.RetireButtons(question.ChunkId, question.Kind, retired: retire))
                    .ConfigureAwait(false);
            }

            await FollowupAsync(
                    retire
                        ? result.Value ? "🗑️ Retired: it won't be asked again." : "It was retired already."
                        : result.Value ? "♻️ Reinstated: it is asked again, and its reports no longer count." : "It was not retired; its reports no longer count.",
                    ephemeral: true)
                .ConfigureAwait(false);
        }, ephemeral: true, failureMessage: "The question could not be changed just now.");

    private bool IsQuizAdmin() => IsQuizAdmin(Context.User);

    /// <summary>Whether the member may reveal any question and retire questions: Administrator or Manage Messages.</summary>
    internal static bool IsQuizAdmin(IUser user) =>
        user is IGuildUser member && (member.GuildPermissions.Administrator || member.GuildPermissions.ManageMessages);
}
