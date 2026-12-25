using Discord;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace GeoClubBot.Tests.Discord;

/// <summary>
/// The question before a destructive action (#657): only a Yes of the member who was asked, in time and with the
/// rights they had, does anything, and only once. Whatever ends it takes the buttons away.
/// </summary>
public sealed class ConfirmationPromptsTests
{
    private const ulong Asker = 1;
    private const ulong AdminRole = 11;

    private readonly FakeTimeProvider _time = new();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly ConfirmationPrompts _prompts;
    private readonly IUserMessage _message = Substitute.For<IUserMessage>();

    private int _runs;
    private string? _askedId;

    public ConfirmationPromptsTests() => _prompts = new ConfirmationPrompts(_time, NullLogger<ConfirmationPrompts>.Instance);

    [Fact]
    public async Task Asks_privately_with_a_yes_and_a_cancel_button_and_does_nothing_yet()
    {
        var interaction = await AskAsync();

        await interaction.Received(1).FollowupAsync("Remove it?", ephemeral: true, allowedMentions: AllowedMentions.None,
            components: Arg.Is<MessageComponent>(c => Labels(c).SequenceEqual(new[] { "Yes", "Cancel" })));
        _runs.Should().Be(0);
    }

    [Fact]
    public async Task Yes_runs_it_once_and_puts_the_outcome_in_place_of_the_question()
    {
        await AskAsync();

        var press = await AnswerAsync(yes: true);
        press.LastText.Should().Be("Removed.");
        press.ButtonsLeft.Should().BeFalse();

        var second = await AnswerAsync(yes: true);
        _runs.Should().Be(1);
        second.ButtonsLeft.Should().BeFalse();
        second.LastText.Should().BeNull("the message may already say what the first press did");
        await second.Interaction.Received(1).FollowupAsync(
            ConfirmationPrompts.NoLongerOpen, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [Fact]
    public async Task A_public_outcome_is_a_message_of_its_own()
    {
        await AskAsync(outcome: ConfirmationOutcome.Public("Excuse removed."));

        var press = await AnswerAsync(yes: true);

        press.LastText.Should().Be(ConfirmationPrompts.Done);
        await press.Interaction.Received(1).FollowupAsync(
            "Excuse removed.", ephemeral: false, allowedMentions: AllowedMentions.None);
    }

    [Fact]
    public async Task A_long_private_outcome_goes_on_privately()
    {
        await AskAsync(outcome: new ConfirmationOutcome(["Part 1", "Part 2"]));

        var press = await AnswerAsync(yes: true);

        press.LastText.Should().Be("Part 1");
        await press.Interaction.Received(1).FollowupAsync("Part 2", ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [Fact]
    public async Task Cancel_changes_nothing_and_takes_the_buttons_away()
    {
        await AskAsync();

        var press = await AnswerAsync(yes: false);

        press.LastText.Should().Be(ConfirmationPrompts.Canceled);
        press.ButtonsLeft.Should().BeFalse();
        await AnswerAsync(yes: true);
        _runs.Should().Be(0);
    }

    [Fact]
    public async Task Without_an_answer_in_time_the_question_ends()
    {
        await AskAsync();
        var shown = new MessageProperties();
        var closed = new TaskCompletionSource();
        _message.ModifyAsync(Arg.Any<Action<MessageProperties>>(), Arg.Any<RequestOptions>()).Returns(call =>
        {
            call.Arg<Action<MessageProperties>>()(shown);
            closed.SetResult();
            return Task.CompletedTask;
        });

        _time.Advance(ConfirmationPrompts.AnswerTime);
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        shown.Content.Value.Should().Be(ConfirmationPrompts.Expired);
        shown.Components.Value.Components.Should().BeEmpty();
        await AnswerAsync(yes: true);
        _runs.Should().Be(0);
    }

    [Fact]
    public async Task Someone_else_cannot_answer_but_the_question_stays_open()
    {
        await AskAsync();

        var press = await AnswerAsync(yes: true, user: Member(2, [AdminRole]));
        await press.Interaction.Received(1).FollowupAsync(
            ConfirmationPrompts.NotAsked, ephemeral: true, allowedMentions: AllowedMentions.None);
        _runs.Should().Be(0);

        await AnswerAsync(yes: true);
        _runs.Should().Be(1);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Whoever_lost_a_role_or_permission_since_may_no_longer_go_ahead(bool keepsRole, bool keepsPermission)
    {
        await AskAsync();

        var press = await AnswerAsync(yes: true, user: Member(Asker, keepsRole ? [AdminRole] : [], administrator: keepsPermission));

        press.LastText.Should().Be(ConfirmationPrompts.RightsChanged);
        press.ButtonsLeft.Should().BeFalse();
        _runs.Should().Be(0);
    }

    [Fact]
    public async Task A_lost_role_does_not_matter_for_ones_own_things()
    {
        await AskAsync(isOwnMatter: true);

        await AnswerAsync(yes: true, user: Member(Asker, [], administrator: false));

        _runs.Should().Be(1);
    }

    [Fact]
    public async Task A_failure_is_told_in_the_questions_own_words()
    {
        await AskAsync(failure: new InvalidOperationException("internals"));

        (await AnswerAsync(yes: true)).LastText.Should().Be("It could not be removed.");
    }

    private async Task<IDiscordInteraction> AskAsync(
        ConfirmationOutcome? outcome = null, bool isOwnMatter = false, Exception? failure = null)
    {
        var interaction = Substitute.For<IDiscordInteraction>();
        var user = Member(Asker, [AdminRole]);
        interaction.User.Returns(user);
        interaction.FollowupAsync(default!, ephemeral: default, allowedMentions: default!, components: default!)
            .ReturnsForAnyArgs(call =>
            {
                _askedId = Ids(call.Arg<MessageComponent>()).First().Split(':')[1];
                return _message;
            });

        await _prompts.AskAsync(interaction, new ConfirmationQuestion(
            "Remove it?",
            (sender, _) =>
            {
                sender.Should().BeSameAs(_sender, "the command's own scope is long gone");
                _runs++;
                return failure is null
                    ? Task.FromResult(outcome ?? ConfirmationOutcome.Private("Removed."))
                    : throw failure;
            },
            "It could not be removed.",
            isOwnMatter));
        return interaction;
    }

    private async Task<Press> AnswerAsync(bool yes, IUser? user = null)
    {
        var interaction = Substitute.For<IDiscordInteraction>();
        user ??= Member(Asker, [AdminRole]);
        interaction.User.Returns(user);
        var press = new Press(interaction);
        interaction.ModifyOriginalResponseAsync(Arg.Any<Action<MessageProperties>>(), Arg.Any<RequestOptions>()).Returns(call =>
        {
            call.Arg<Action<MessageProperties>>()(press.Shown);
            return _message;
        });

        await _prompts.AnswerAsync(interaction, _askedId!, yes, _sender, CancellationToken.None);
        return press;
    }

    private static IGuildUser Member(ulong id, ulong[] roles, bool administrator = true)
    {
        var user = Substitute.For<IGuildUser>();
        user.Id.Returns(id);
        user.RoleIds.Returns(roles);
        user.GuildPermissions.Returns(administrator ? GuildPermissions.All : GuildPermissions.None);
        return user;
    }

    private static IEnumerable<ButtonComponent> ButtonsOf(MessageComponent component) =>
        component.Components.OfType<ActionRowComponent>().SelectMany(row => row.Components).OfType<ButtonComponent>();

    private static IEnumerable<string> Labels(MessageComponent component) => ButtonsOf(component).Select(b => b.Label);

    private static IEnumerable<string> Ids(MessageComponent component) => ButtonsOf(component).Select(b => b.CustomId);

    private sealed record Press(IDiscordInteraction Interaction)
    {
        public MessageProperties Shown { get; } = new();

        public string? LastText => Shown.Content.IsSpecified ? Shown.Content.Value : null;

        public bool ButtonsLeft => !Shown.Components.IsSpecified || Shown.Components.Value.Components.Count > 0;
    }
}
