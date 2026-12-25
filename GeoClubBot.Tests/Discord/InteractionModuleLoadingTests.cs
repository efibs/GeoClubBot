using System.Text.RegularExpressions;
using Configuration;
using Constants;
using Discord;
using Discord.Interactions;
using Entities;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.AI;
using GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using GeoClubBot.Tests.TestBuilders;
using NSubstitute;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using Xunit;

namespace GeoClubBot.Tests.Discord;

/// <summary>
/// Every interaction module must load, and every slash command must fit Discord's limits.
///
/// Modules are only loaded when the bot connects, which no other test does — the end-to-end host strips
/// the gateway. A module that does not load, or a description one character over the limit, therefore
/// only shows when the deployed bot starts and every command registration fails with it.
/// </summary>
public sealed partial class InteractionModuleLoadingTests
{
    private const int MaxDescriptionLength = 100;

    [Fact]
    public async Task Every_module_loads_and_every_command_fits_discords_limits()
    {
        // Discord.Net builds every module once while loading it, so each constructor dependency must resolve.
        using var modules = await LoadedInteractionModules.LoadAsync();
        var service = modules.Service;

        service.SlashCommands.Should().NotBeEmpty();

        var problems = new List<string>();

        foreach (var group in service.Modules.Where(m => m.IsSlashGroup))
        {
            Check(problems, $"group /{group.SlashGroupName}", group.SlashGroupName, group.Description);
        }

        foreach (var command in service.SlashCommands)
        {
            var path = $"/{string.Join(' ', GroupNames(command.Module).Append(command.Name))}";
            Check(problems, path, command.Name, command.Description);

            foreach (var parameter in command.Parameters)
            {
                Check(problems, $"{path} {parameter.Name}", parameter.Name, parameter.Description);
            }
        }

        problems.Should().BeEmpty();
    }

    /// <summary>
    /// Discord must refuse what <c>ActivityViews:MaxDaysBack</c> would reject (#646), and leaving the option out
    /// must stay within the limit.
    /// </summary>
    [Theory]
    [InlineData(null, 14, 7)]
    [InlineData(30, 30, 7)]
    [InlineData(5, 5, 5)]
    public async Task Every_last_days_command_offers_only_the_configured_days(int? configured, int max, int defaultDays)
    {
        using var modules = configured is { } days
            ? await LoadedInteractionModules.LoadAsync(new ActivityViewsConfiguration { MaxDaysBack = days })
            : await LoadedInteractionModules.LoadAsync();

        var options = modules.Service.SlashCommands
            .Select(command => (Path: string.Join(' ', GroupNames(command.Module).Append(command.Name)), command.Parameters))
            .Where(command => command.Path.Contains("last-days"))
            .ToDictionary(command => command.Path, command => command.Parameters.Single(p => p.Name == "days"));

        options.Keys.Should().BeEquivalentTo(
            "my-activity last-days", "member-activity last-days by-nickname", "member-activity last-days by-user");
        options.Values.Should().AllSatisfy(option =>
        {
            option.MinValue.Should().Be(1);
            option.MaxValue.Should().Be(max);
            option.DefaultValue.Should().Be(defaultDays);
            option.Description.Should().Be($"How many days back to include, up to {max}");
        });
    }

    /// <summary>
    /// The quiz buttons' ids must reach their handlers. A wildcard in Discord.Net needs at least one
    /// character, so an id with an empty part silently matched nothing (#479).
    /// </summary>
    [Theory]
    [InlineData(null, false, null, false)]
    [InlineData(null, true, AiQuizDifficulty.Easy, false)]
    [InlineData("Vietnam", false, AiQuizDifficulty.Hard, true)]
    [InlineData("South Africa", true, null, true)]
    public async Task Every_quiz_button_reaches_its_handler(string? country, bool lesserKnownOnly, AiQuizDifficulty? difficulty, bool revealed)
    {
        using var modules = await LoadedInteractionModules.LoadAsync();
        var service = modules.Service;

        var round = QuizRounds.Round(askedCountry: country, askedDifficulty: difficulty, lesserKnownOnly: lesserKnownOnly);
        if (revealed)
        {
            round.Reveal(QuizRounds.AskedAt);
        }

        var buttonIds = AiQuizFormatter.Buttons(round).Components
            .OfType<ActionRowComponent>()
            .SelectMany(row => row.Components)
            .OfType<ButtonComponent>()
            .Select(button => button.CustomId)
            .Concat([ComponentIds.AiQuizRightButtonId, ComponentIds.AiQuizWrongButtonId, "ai-quiz-again:0:"])
            .Concat(ButtonIdsOf(AiQuizFormatter.ReportReasons(round.Id)))
            .Concat(ButtonIdsOf(AiQuizFormatter.RetireButtons(round.ChunkId, round.Kind, retired: false)))
            .Concat(ButtonIdsOf(AiQuizFormatter.RetireButtons(round.ChunkId, round.Kind, retired: true)))
            .Concat(ButtonIdsOf(AiQuizReviewFormatter.Buttons(Review(round, retired: false), QuizReviewQueue.ToReview)))
            .Concat(ButtonIdsOf(AiQuizReviewFormatter.Buttons(Review(round, retired: true), QuizReviewQueue.Retired)))
            .Append(AiQuizFormatter.SeriesStopId(Guid.NewGuid()))
            .ToList();

        buttonIds.Should().HaveCount(revealed ? 21 : 22);
        foreach (var id in buttonIds)
        {
            var interaction = Substitute.For<IComponentInteraction>();
            interaction.Data.CustomId.Returns(id);

            service.SearchComponentCommand(interaction).IsSuccess.Should().BeTrue($"the button id '{id}' must reach a handler");
        }
    }

    private static QuizReview Review(AiQuizRound round, bool retired)
    {
        var item = AiQuizItem.Create(round.ChunkId, 1, "hash", null, null, null, round.AskedAtUtc,
            [AiQuizItemQuestion.Create(round.Kind, round.CorrectOption, ["A", "B", "C"], round.Difficulty)]);
        return new QuizReview(retired ? QuizReviewQueue.Retired : QuizReviewQueue.ToReview, item, item.Questions[0], round, [],
            retired ? AiQuizRetiredQuestion.Create(round.ChunkId, round.Kind, 1, null, round.AskedAtUtc) : null, 0, 2);
    }

    private static IEnumerable<string> ButtonIdsOf(MessageComponent component) =>
        component.Components.OfType<ActionRowComponent>().SelectMany(row => row.Components).OfType<ButtonComponent>().Select(button => button.CustomId);

    /// <summary>
    /// Discord takes a command's default permissions from its top-level group only, so a subcommand's own
    /// <c>[DefaultMemberPermissions]</c> restricts nothing: every member could run the /ai admin commands
    /// until #81. A subcommand that needs more than its group must check at run time.
    /// </summary>
    [Fact]
    public async Task No_subcommand_relies_on_a_permission_discord_ignores()
    {
        using var modules = await LoadedInteractionModules.LoadAsync();

        var ignored = modules.Service.SlashCommands
            .Where(command => !command.IsTopLevelCommand && command.DefaultMemberPermissions is { } own && own != 0)
            .Where(command =>
            {
                var group = TopLevelGroup(command.Module);
                var registered = group.DefaultMemberPermissions ?? 0;
                var checkedAtRun = command.Preconditions.OfType<RequireUserPermissionAttribute>()
                    .Select(p => p.GuildPermission ?? 0)
                    .Aggregate((GuildPermission)0, (all, p) => all | p);
                return (command.DefaultMemberPermissions!.Value & ~(registered | checkedAtRun)) != 0;
            })
            .Select(command => $"/{string.Join(' ', GroupNames(command.Module).Append(command.Name))}")
            .ToList();

        ignored.Should().BeEmpty("Discord ignores these subcommands' [DefaultMemberPermissions]; use [RequireUserPermission]");
    }

    /// <summary>
    /// A command refused on use, in a group Discord lists for everyone, must say so in the list (#645); one
    /// that everyone may run, or that Discord hides from those who may not, must not claim it.
    /// </summary>
    [Fact]
    public async Task Exactly_the_commands_members_see_but_may_not_run_are_marked_as_admin()
    {
        using var modules = await LoadedInteractionModules.LoadAsync();

        var commands = modules.Service.SlashCommands
            .Select(command => (
                Path: $"/{string.Join(' ', GroupNames(command.Module).Append(command.Name))}",
                Restricted: IsListedButRefused(command),
                Marked: command.Description.StartsWith(BotManual.AdminPrefix, StringComparison.Ordinal)))
            .ToList();

        commands.Where(c => c.Restricted).Should().NotBeEmpty();
        commands.Where(c => c.Restricted && !c.Marked).Select(c => c.Path)
            .Should().BeEmpty($"members see these commands but may not run them: start their descriptions with '{BotManual.AdminPrefix}'");
        commands.Where(c => c.Marked && !c.Restricted).Select(c => c.Path)
            .Should().BeEmpty("everyone who sees these commands may run them");
    }

    /// <summary>Whether running the command takes a permission that Discord does not already ask for to list it.</summary>
    private static bool IsListedButRefused(SlashCommandInfo command)
    {
        var registered = command.IsTopLevelCommand
            ? (command.DefaultMemberPermissions ?? 0) | (command.Module.DefaultMemberPermissions ?? 0)
            : TopLevelGroup(command.Module).DefaultMemberPermissions ?? 0;

        var preconditions = command.Preconditions.AsEnumerable();
        for (ModuleInfo? module = command.Module; module is not null; module = module.Parent)
        {
            preconditions = preconditions.Concat(module.Preconditions);
        }

        return preconditions.OfType<RequireUserPermissionAttribute>()
            .Any(p => ((p.GuildPermission ?? 0) & ~registered) != 0);
    }

    [Theory]
    [InlineData(ComponentIds.HelpFeatureMenuId)]
    [InlineData("help-page:ai:1")]
    [InlineData("help-page:activity-checks:0")]
    public async Task Every_help_component_reaches_its_handler(string id)
    {
        using var modules = await LoadedInteractionModules.LoadAsync();

        var interaction = Substitute.For<IComponentInteraction>();
        interaction.Data.CustomId.Returns(id);

        modules.Service.SearchComponentCommand(interaction).IsSuccess.Should().BeTrue($"the id '{id}' must reach a handler");
    }

    [Fact]
    public async Task The_confirmation_buttons_reach_their_handlers()
    {
        using var modules = await LoadedInteractionModules.LoadAsync();

        var ids = ButtonIdsOf(ConfirmationPrompts.Buttons(Guid.NewGuid().ToString("N"))).ToList();

        ids.Should().HaveCount(2);
        foreach (var id in ids)
        {
            var interaction = Substitute.For<IComponentInteraction>();
            interaction.Data.CustomId.Returns(id);
            modules.Service.SearchComponentCommand(interaction).IsSuccess.Should().BeTrue($"the id '{id}' must reach a handler");
        }
    }

    private static ModuleInfo TopLevelGroup(ModuleInfo module)
    {
        ModuleInfo? group = null;
        for (ModuleInfo? current = module; current is not null; current = current.Parent)
        {
            if (current.IsSlashGroup)
            {
                group = current;
            }
        }

        return group ?? module;
    }

    private static IEnumerable<string> GroupNames(ModuleInfo? module)
    {
        var names = new List<string>();
        for (; module is not null; module = module.Parent)
        {
            if (module.IsSlashGroup)
            {
                names.Insert(0, module.SlashGroupName);
            }
        }

        return names;
    }

    private static void Check(List<string> problems, string path, string name, string? description)
    {
        if (!NameRegex().IsMatch(name))
        {
            problems.Add($"{path}: name '{name}' must be 1-32 lowercase letters, digits, '-' or '_'.");
        }

        if (string.IsNullOrEmpty(description) || description.Length > MaxDescriptionLength)
        {
            problems.Add($"{path}: description must be 1-{MaxDescriptionLength} characters, but is {description?.Length ?? 0}.");
        }
    }

    [GeneratedRegex(@"^[-_\p{Ll}\p{Lo}\p{N}]{1,32}$")]
    private static partial Regex NameRegex();
}
