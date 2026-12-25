using Constants;
using Discord;
using Discord.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AI;

public partial class AiModule
{
    /// <summary>The admins' look through quiz questions (#585): reported ones first, then new ratings; or the retired ones.</summary>
    [Group("quiz-admin", "Look after the quiz's questions")]
    public class AiQuizAdminModule(ISender mediator, ILogger<AiQuizAdminModule> logger) : ClubBotInteractionModule(mediator, logger)
    {
        public enum ReviewList
        {
            [ChoiceDisplay("to review: reported, then new")]
            ToReview,

            [ChoiceDisplay("retired, to reinstate")]
            Retired
        }

        [SlashCommand("review", "Admin: Look through quiz questions one at a time: keep or retire them")]
        [RequireUserPermission(GuildPermission.ManageMessages)]
        [HelpDetail("Shows each question privately with its picture, answers, what the rating left out and why, members' guesses and reports. **Keep** takes it off the list until it is reported again; **Retire** stops it being asked; `list: retired` walks the retired ones to **Reinstate**.")]
        public Task ReviewAsync([Summary(description: "Which questions: to review (default) or retired")] ReviewList list = ReviewList.ToReview) =>
            ExecuteAsync(async ct =>
            {
                var queue = list == ReviewList.Retired ? QuizReviewQueue.Retired : QuizReviewQueue.ToReview;
                await ShowAsync(queue, 0, edit: false, ct).ConfigureAwait(false);
            }, ephemeral: true, failureMessage: "The review could not be read just now.");

        [SlashCommand("daily-now", "Admin: Post today's daily quiz question now, if it is not out yet")]
        [RequireUserPermission(GuildPermission.ManageMessages)]
        [HelpDetail("The daily question is posted on its schedule in its own channel, once a day, and stays open until the next. This posts today's ahead of time, for instance after the bot was down; a day whose question is out is left alone.")]
        public Task DailyNowAsync() =>
            ExecuteAsync(async ct =>
            {
                var result = await Mediator.Send(new PostDailyQuizCommand(), ct).ConfigureAwait(false);
                if (result.IsFailure)
                {
                    await FollowupFailureAsync(result.Error).ConfigureAwait(false);
                    return;
                }

                await FollowupAsync(result.Value.MessageId is { } messageId
                        ? $"Posted: https://discord.com/channels/{Context.Guild?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "@me"}/{result.Value.ChannelId.ToString(System.Globalization.CultureInfo.InvariantCulture)}/{messageId.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
                        : "Drawn, but it could not be posted in its channel: check the bot may write there.",
                        ephemeral: true)
                    .ConfigureAwait(false);
            }, ephemeral: true, failureMessage: "The daily question could not be posted just now.");

        [ComponentInteraction($"{ComponentIds.AiQuizReviewButtonId}:*:*:*:*:*", ignoreGroupNames: true)]
        public Task ReviewButtonAsync(string action, string queue, string position, string chunkId, string kind) =>
            ExecuteAsync(async ct =>
            {
                if (!IsQuizAdmin(Context.User))
                {
                    await FollowupAsync("Only admins can review quiz questions.", ephemeral: true).ConfigureAwait(false);
                    return;
                }

                if (AiQuizReviewFormatter.Read(action, queue, position, chunkId, kind) is not { } button)
                {
                    await FollowupAsync("That button is no review step I know.", ephemeral: true).ConfigureAwait(false);
                    return;
                }

                // Kept, retired or reinstated, the question leaves its list, so the next one takes its place.
                var next = button.Position;
                var outcome = button.Action switch
                {
                    AiQuizReviewFormatter.KeepAction => await Mediator.Send(new KeepQuizQuestionCommand(button.ChunkId, button.Kind, Context.User.Id), ct)
                        .ConfigureAwait(false),
                    AiQuizReviewFormatter.RetireAction => await Mediator
                        .Send(new SetQuizQuestionRetiredCommand(button.ChunkId, button.Kind, Context.User.Id, Retire: true), ct).ConfigureAwait(false),
                    AiQuizReviewFormatter.ReinstateAction => await Mediator
                        .Send(new SetQuizQuestionRetiredCommand(button.ChunkId, button.Kind, Context.User.Id, Retire: false), ct).ConfigureAwait(false),
                    _ => (Utilities.Result<bool>?)null
                };

                if (outcome is null)
                {
                    next++;
                }
                else if (outcome is { IsFailure: true } failed)
                {
                    await FollowupFailureAsync(failed.Error).ConfigureAwait(false);
                }

                await ShowAsync(button.Queue, next, edit: true, ct).ConfigureAwait(false);
            }, ephemeral: true, failureMessage: "The review could not go on just now.");

        private async Task ShowAsync(QuizReviewQueue queue, int position, bool edit, CancellationToken cancellationToken)
        {
            var result = await Mediator.Send(new ReadQuizReviewQuery(queue, position), cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                await FollowupFailureAsync(result.Error).ConfigureAwait(false);
                return;
            }

            var review = result.Value;
            var text = AiQuizReviewFormatter.Text(review, queue);
            var picture = AiQuizReviewFormatter.Picture(review);
            var buttons = AiQuizReviewFormatter.Buttons(review, queue);
            if (edit)
            {
                await ModifyOriginalResponseAsync(properties =>
                {
                    properties.Content = text;
                    properties.Embeds = picture is null ? Array.Empty<Embed>() : new[] { picture };
                    properties.Components = buttons;
                    properties.AllowedMentions = AllowedMentions.None;
                }).ConfigureAwait(false);
                return;
            }

            await FollowupAsync(text, embed: picture, components: buttons, ephemeral: true, allowedMentions: AllowedMentions.None).ConfigureAwait(false);
        }
    }
}
