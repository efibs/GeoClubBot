using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Xunit;

namespace GeoClubBot.Tests.Domain;

/// <summary>When reports retire a quiz question (#582).</summary>
public sealed class AiQuizReportRuleTests
{
    private static readonly AiQuizReportRule Rule = new(MembersToRetire: 2);
    private readonly AiQuizRound _round = QuizRounds.Round();

    [Fact]
    public void OneMember_IsNotEnough() => Rule.Retires([Report(7)]).Should().BeFalse();

    [Fact]
    public void TwoDifferentMembers_Are() => Rule.Retires([Report(7), Report(8)]).Should().BeTrue();

    [Fact]
    public void AnAdmin_IsEnoughAlone() => Rule.Retires([Report(9, byAdmin: true)]).Should().BeTrue();

    [Fact]
    public void DismissedReports_NoLongerCount()
    {
        var dismissed = Report(7);
        dismissed.Dismiss(QuizRounds.AskedAt);
        var admin = Report(9, byAdmin: true);
        admin.Dismiss(QuizRounds.AskedAt);

        Rule.Retires([dismissed, admin, Report(8)]).Should().BeFalse();
    }

    private AiQuizReport Report(ulong userId, bool byAdmin = false) =>
        AiQuizReport.Create(_round, userId, byAdmin, AiQuizReportReason.Unclear, QuizRounds.AskedAt);
}
