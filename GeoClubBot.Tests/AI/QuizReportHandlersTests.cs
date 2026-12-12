using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>The 🚩 under quiz questions (#582): who retires a question, and how an admin brings it back.</summary>
public sealed class QuizReportHandlersTests
{
    private readonly IAiQuizRoundRepository _rounds = Substitute.For<IAiQuizRoundRepository>();
    private readonly IAiQuizReportRepository _reports = Substitute.For<IAiQuizReportRepository>();
    private readonly IAiQuizItemRepository _items = Substitute.For<IAiQuizItemRepository>();
    private readonly IAiQuizMessages _messages = Substitute.For<IAiQuizMessages>();
    private readonly FakeTimeProvider _time = new(QuizRounds.AskedAt.AddMinutes(2));
    private readonly AiQuizConfiguration _settings = new();
    private readonly AiQuizRound _round = QuizRounds.Round();
    private readonly List<AiQuizReport> _stored = [];
    private AiQuizRetiredQuestion? _retired;

    public QuizReportHandlersTests()
    {
        _rounds.ReadAsync(_round.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<AiQuizRound?>(_round));
        _reports.ReadAsync(_round.ChunkId, _round.Kind, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<AiQuizReport>>([.. _stored]));
        _reports.ReadRetiredAsync(_round.ChunkId, _round.Kind, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(_retired));
        _reports.When(reports => reports.Add(Arg.Any<AiQuizReport>())).Do(call => _stored.Add(call.Arg<AiQuizReport>()));
        _reports.When(reports => reports.Retire(Arg.Any<AiQuizRetiredQuestion>())).Do(call => _retired = call.Arg<AiQuizRetiredQuestion>());
        _reports.When(reports => reports.Reinstate(Arg.Any<AiQuizRetiredQuestion>())).Do(_ => _retired = null);
        _messages.PostReportAsync(Arg.Any<QuizReportNotice>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
    }

    [Fact]
    public async Task OneMembersReport_IsKept_ButRetiresNothing()
    {
        var result = await Report(7);

        result.Value.Retired.Should().BeFalse();
        result.Value.Reports.Should().Be(1);
        _stored.Should().ContainSingle(report => report.UserId == 7 && report.Reason == AiQuizReportReason.TooEasy);
        _retired.Should().BeNull();
    }

    [Fact]
    public async Task ASecondMembersReport_RetiresTheQuestion()
    {
        await Report(7);

        var result = await Report(8);

        result.Value.Retired.Should().BeTrue();
        _retired.Should().NotBeNull();
        _retired!.ChunkId.Should().Be(_round.ChunkId);
        _retired.Kind.Should().Be(_round.Kind);
    }

    [Fact]
    public async Task AnAdminsReport_RetiresTheQuestionAtOnce()
    {
        var result = await Report(9, isAdmin: true);

        result.Value.Retired.Should().BeTrue();
    }

    [Fact]
    public async Task AMember_ReportsAQuestionOnce()
    {
        await Report(7);

        var again = await Report(7);

        again.IsFailure.Should().BeTrue();
        again.Error.Code.Should().Be(QuizErrorCodes.AlreadyReported);
        _stored.Should().ContainSingle();
    }

    [Fact]
    public async Task AReport_IsPostedForTheAdmins_OnlyWhenAChannelIsSet()
    {
        await Report(7);
        await _messages.DidNotReceiveWithAnyArgs().PostReportAsync(default!, default);

        _settings.Reports.ChannelId = 555;
        await Report(8);

        await _messages.Received(1).PostReportAsync(
            Arg.Is<QuizReportNotice>(notice => notice.ChannelId == 555 && notice.Retired && notice.Reports == 2 && notice.Report.UserId == 8),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reinstating_DismissesTheReportsSoFar_SoOnlyNewOnesCount()
    {
        await Report(7);
        await Report(8);

        var reinstated = await SetRetired(retire: false);

        reinstated.Value.Should().BeTrue();
        _retired.Should().BeNull();
        _stored.Should().OnlyContain(report => report.DismissedAtUtc != null);

        (await Report(10)).Value.Retired.Should().BeFalse("the two reports before were answered by the reinstatement");
        (await Report(11)).Value.Retired.Should().BeTrue();
    }

    [Fact]
    public async Task AnAdmin_RetiresAQuestion_Once()
    {
        (await SetRetired(retire: true)).Value.Should().BeTrue();
        (await SetRetired(retire: true)).Value.Should().BeFalse();
        _retired!.Reason.Should().BeNull();
    }

    private Task<Result<QuizReportOutcome>> Report(ulong userId, bool isAdmin = false) =>
        new ReportQuizQuestionHandler(_rounds, _reports, _messages, Options.Create(_settings), _time, NullLogger<ReportQuizQuestionHandler>.Instance)
            .Handle(new ReportQuizQuestionCommand(_round.Id, userId, isAdmin, AiQuizReportReason.TooEasy), CancellationToken.None);

    private Task<Result<bool>> SetRetired(bool retire) =>
        new SetQuizQuestionRetiredHandler(_items, _reports, _time)
            .Handle(new SetQuizQuestionRetiredCommand(_round.ChunkId, _round.Kind, 1, retire), CancellationToken.None);
}
