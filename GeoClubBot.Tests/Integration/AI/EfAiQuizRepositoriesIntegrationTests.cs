using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Infrastructure.OutputAdapters.DataAccess.Migrations;
using Infrastructure.OutputAdapters.Repositories;
using Microsoft.EntityFrameworkCore;
using UseCases.OutputPorts.Repositories;
using Xunit;

namespace GeoClubBot.Tests.Integration.AI;

/// <summary>
/// The quiz's ratings and rounds against a real PostgreSQL (#491): the draw's filters and order, and the
/// leaderboard's sums. Each test files its pictures under a country of its own and plays with member ids of
/// its own, so the shared container is reused safely.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public sealed class EfAiQuizRepositoriesIntegrationTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Draw_KeepsToKindDifficultyCountryAndGeneration_NeverAskedFirst()
    {
        var country = $"country-{Guid.NewGuid():N}";
        var asked = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Easy);
        var neverAsked = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Medium);
        var tooHard = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Hard);
        var regional = Item(country, AiQuizQuestionKind.Region, AiQuizDifficulty.Easy);
        var oldGeneration = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Easy, version: 0);
        var plonkIt = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Easy, sourceType: "plonkit");
        var elsewhere = Item($"country-{Guid.NewGuid():N}", AiQuizQuestionKind.Country, AiQuizDifficulty.Easy);

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            foreach (var item in new[] { asked, neverAsked, tooHard, regional, oldGeneration, plonkIt, elsewhere })
            {
                await items.ReplaceAsync(item);
            }

            new EfAiQuizRoundRepository(dbContext).Add(RoundOf(asked.ChunkId));
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);

            var drawn = await items.DrawAsync(
                new QuizItemDraw([AiQuizQuestionKind.Country], [AiQuizDifficulty.Easy, AiQuizDifficulty.Medium], 1, [country], "plonkit"), 10);

            drawn.Select(item => item.ChunkId).Should().Equal(neverAsked.ChunkId, asked.ChunkId);
            drawn[0].Questions.Should().ContainSingle().Which.Decoys.Should().Equal("Latvia", "Lithuania", "Finland");

            var regionalDrawn = await items.DrawAsync(new QuizItemDraw([AiQuizQuestionKind.Region], [AiQuizDifficulty.Easy], 1, [country]), 10);
            regionalDrawn.Select(item => item.ChunkId).Should().Equal(regional.ChunkId);

            // With no country named, a country and a regional question are drawn together (#538).
            var eitherDrawn = await items.DrawAsync(
                new QuizItemDraw([AiQuizQuestionKind.Country, AiQuizQuestionKind.Region], [AiQuizDifficulty.Easy], 1, [country]), 10);
            eitherDrawn.Select(item => item.ChunkId).Should().BeEquivalentTo([regional.ChunkId, asked.ChunkId, plonkIt.ChunkId]);
        }
    }

    [Fact]
    public async Task Learning_TalliesGuessesByKind_AndTheDrawFollowsTheLearnedDifficulty()
    {
        var country = $"country-{Guid.NewGuid():N}";
        var monaco = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Hard);
        var now = DateTimeOffset.UtcNow;

        await using (var dbContext = fixture.CreateDbContext())
        {
            await new EfAiQuizItemRepository(dbContext).ReplaceAsync(monaco);
            var rounds = new EfAiQuizRoundRepository(dbContext);
            var first = RoundOf(monaco.ChunkId);
            var second = RoundOf(monaco.ChunkId);
            rounds.Add(first);
            rounds.Add(second);
            for (var member = 1UL; member <= 3; member++)
            {
                first.Guess(member, first.CorrectIndex, now);
            }

            second.Guess(4, second.CorrectIndex, now);
            second.Guess(5, (second.CorrectIndex + 1) % AiQuizRound.OptionCount, now);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var tallies = await new EfAiQuizRoundRepository(dbContext).ReadTalliesAsync(monaco.ChunkId);
            tallies.Should().Equal(new Dictionary<AiQuizQuestionKind, QuizTally> { [AiQuizQuestionKind.Country] = new(5, 4) });

            var items = new EfAiQuizItemRepository(dbContext);
            var question = await items.ReadQuestionAsync(monaco.ChunkId, AiQuizQuestionKind.Country);
            question!.Learn(5, 4, new AiQuizDifficultyLearning(5, 70, 40));
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            (await items.DrawAsync(new QuizItemDraw([AiQuizQuestionKind.Country], [AiQuizDifficulty.Hard], 1, [country]), 10)).Should().BeEmpty();

            var easy = await items.DrawAsync(new QuizItemDraw([AiQuizQuestionKind.Country], [AiQuizDifficulty.Easy], 1, [country]), 10);
            var question = easy.Should().ContainSingle().Which.Questions.Should().ContainSingle().Which;
            question.Difficulty.Should().Be(AiQuizDifficulty.Easy);
            question.RatedDifficulty.Should().Be(AiQuizDifficulty.Hard);
            (question.Guesses, question.RightGuesses).Should().Be((5, 4));
        }
    }

    [Fact]
    public async Task Replace_KeepsOneRatingPerPicture_AndHashesAreReadByGeneration()
    {
        var country = $"country-{Guid.NewGuid():N}";
        var first = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Easy, version: 1);
        var again = AiQuizItem.Create(first.ChunkId, 2, "new-hash", country, null, "model", QuizRounds.AskedAt, []);

        await using (var dbContext = fixture.CreateDbContext())
        {
            await new EfAiQuizItemRepository(dbContext).ReplaceAsync(first);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            await new EfAiQuizItemRepository(dbContext).ReplaceAsync(again);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            (await items.ReadContentHashesAsync([first.ChunkId], 1)).Should().BeEmpty();
            (await items.ReadContentHashesAsync([first.ChunkId], 2)).Should().Equal(new Dictionary<Guid, string> { [first.ChunkId] = "new-hash" });

            await items.RemoveAsync([first.ChunkId]);
            (await items.ReadContentHashesAsync([first.ChunkId], 2)).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Withhold_TakesTheQuestionsOfTheKinds_KeepsTheRating_AndNotesWhyOnce()
    {
        var country = $"country-{Guid.NewGuid():N}";
        var picture = Item(country, AiQuizQuestionKind.Region, AiQuizDifficulty.Easy, version: 1);
        var other = Item(country, AiQuizQuestionKind.Region, AiQuizDifficulty.Easy, version: 1);
        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.AiQuizItems.AddRange(picture, other);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            await items.WithholdAsync([picture.ChunkId], [AiQuizQuestionKind.Country, AiQuizQuestionKind.Region], "an inset map");
            await items.WithholdAsync([picture.ChunkId], [AiQuizQuestionKind.Country, AiQuizQuestionKind.Region], "an inset map");
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            (await items.DrawAsync(new QuizItemDraw([AiQuizQuestionKind.Region], [AiQuizDifficulty.Easy], 1, [country]), 10))
                .Should().ContainSingle().Which.ChunkId.Should().Be(other.ChunkId);
            (await items.ReadContentHashesAsync([picture.ChunkId], 1)).Should().ContainKey(picture.ChunkId);
            dbContext.AiQuizItems.Single(item => item.ChunkId == picture.ChunkId).Withheld.Should().Equal("an inset map");
        }
    }

    [Fact]
    public async Task ReadAskable_FindsThePicturesOfThisRatingWithAQuestion()
    {
        var country = $"country-{Guid.NewGuid():N}";
        var askable = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Easy, version: 2);
        var older = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Easy, version: 1);
        var unaskable = AiQuizItem.Create(Guid.NewGuid(), 2, "hash", country, null, "model", QuizRounds.AskedAt, []);
        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.AiQuizItems.AddRange(askable, older, unaskable);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            (await new EfAiQuizItemRepository(dbContext).ReadAskableAsync([askable.ChunkId, older.ChunkId, unaskable.ChunkId, Guid.NewGuid()], 2))
                .Should().BeEquivalentTo([askable.ChunkId]);
        }
    }

    [Fact]
    public async Task RetiredQuestions_AreNeverDrawn_AndReportsAreKeptOnePerMember()
    {
        var country = $"country-{Guid.NewGuid():N}";
        var kept = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Easy);
        var retired = Item(country, AiQuizQuestionKind.Country, AiQuizDifficulty.Easy);
        var round = RoundOf(retired.ChunkId);

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            await items.ReplaceAsync(kept);
            await items.ReplaceAsync(retired);
            new EfAiQuizRoundRepository(dbContext).Add(round);
            var reports = new EfAiQuizReportRepository(dbContext);
            reports.Add(AiQuizReport.Create(round, 7, false, AiQuizReportReason.GivesAnswerAway, QuizRounds.AskedAt));
            reports.Add(AiQuizReport.Create(round, 8, false, AiQuizReportReason.Unclear, QuizRounds.AskedAt));
            reports.Retire(AiQuizRetiredQuestion.Create(retired.ChunkId, AiQuizQuestionKind.Country, 8, AiQuizReportReason.Unclear, QuizRounds.AskedAt));
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var drawn = await new EfAiQuizItemRepository(dbContext)
                .DrawAsync(new QuizItemDraw([AiQuizQuestionKind.Country], [AiQuizDifficulty.Easy], 1, [country]), 10);
            drawn.Select(item => item.ChunkId).Should().Equal(kept.ChunkId);

            var reports = new EfAiQuizReportRepository(dbContext);
            (await reports.ReadAsync(retired.ChunkId, AiQuizQuestionKind.Country)).Select(report => report.UserId).Should().Equal(7UL, 8UL);
            (await reports.ReadRetiredAsync([kept.ChunkId, retired.ChunkId])).Should().Equal((retired.ChunkId, AiQuizQuestionKind.Country));

            reports.Add(AiQuizReport.Create(round, 7, false, AiQuizReportReason.TooEasy, QuizRounds.AskedAt));
            var twice = async () => await dbContext.SaveChangesAsync();
            await twice.Should().ThrowAsync<DbUpdateException>("a member reports a question once");
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var reports = new EfAiQuizReportRepository(dbContext);
            reports.Reinstate((await reports.ReadRetiredAsync(retired.ChunkId, AiQuizQuestionKind.Country))!);
            await dbContext.SaveChangesAsync();

            var drawn = await new EfAiQuizItemRepository(dbContext)
                .DrawAsync(new QuizItemDraw([AiQuizQuestionKind.Country], [AiQuizDifficulty.Easy], 1, [country]), 10);
            drawn.Should().HaveCount(2, "a reinstated question is asked again");
        }
    }

    [Fact]
    public async Task TheReviewList_PutsReportedQuestionsFirst_ThenNewRatings_AndLeavesOutReviewedAndRetiredOnes()
    {
        // A rating generation of its own keeps other tests' questions off this list.
        var version = Random.Shared.Next(1_000_000, int.MaxValue);
        var country = $"country-{Guid.NewGuid():N}";
        AiQuizItem Rated(int minutesAgo) =>
            AiQuizItem.Create(Guid.NewGuid(), version, "hash", country, "guide", "model", QuizRounds.AskedAt.AddMinutes(-minutesAgo),
                [AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Easy,
                    "A red reflector on a black band means Estonia.", ["White reflectors.", "", "Yellow bands."])],
                "EESTI", ["a map"]);

        var older = Rated(30);
        var newer = Rated(10);
        var reportedOnce = Rated(50);
        var reportedTwice = Rated(60);
        var reviewed = Rated(5);
        var reviewedButReportedAgain = Rated(70);
        var retired = Rated(1);
        var retiredAt = DateTimeOffset.UtcNow.AddYears(50);

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            foreach (var item in new[] { older, newer, reportedOnce, reportedTwice, reviewed, reviewedButReportedAgain, retired })
            {
                await items.ReplaceAsync(item);
            }

            reviewed.Questions[0].MarkReviewed(1, QuizRounds.AskedAt);
            reviewedButReportedAgain.Questions[0].MarkReviewed(1, QuizRounds.AskedAt);
            var reports = new EfAiQuizReportRepository(dbContext);
            var dismissed = AiQuizReport.Create(RoundOf(reviewed.ChunkId), 7, false, AiQuizReportReason.TooEasy, QuizRounds.AskedAt);
            dismissed.Dismiss(QuizRounds.AskedAt);
            reports.Add(dismissed);
            reports.Add(AiQuizReport.Create(RoundOf(reportedOnce.ChunkId), 7, false, AiQuizReportReason.TooEasy, QuizRounds.AskedAt));
            reports.Add(AiQuizReport.Create(RoundOf(reportedTwice.ChunkId), 7, false, AiQuizReportReason.TooEasy, QuizRounds.AskedAt));
            reports.Add(AiQuizReport.Create(RoundOf(reportedTwice.ChunkId), 8, false, AiQuizReportReason.Unclear, QuizRounds.AskedAt));
            reports.Add(AiQuizReport.Create(RoundOf(reviewedButReportedAgain.ChunkId), 8, false, AiQuizReportReason.Unclear, QuizRounds.AskedAt.AddDays(1)));
            reports.Add(AiQuizReport.Create(RoundOf(retired.ChunkId), 8, true, AiQuizReportReason.WrongAnswer, QuizRounds.AskedAt));
            reports.Retire(AiQuizRetiredQuestion.Create(retired.ChunkId, AiQuizQuestionKind.Country, 8, AiQuizReportReason.WrongAnswer, retiredAt));
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            var order = new List<Guid>();
            for (var skip = 0; await items.ReadReviewAsync(QuizReviewQueue.ToReview, version, skip) is { } entry; skip++)
            {
                entry.Count.Should().Be(5);
                order.Add(entry.Item.ChunkId);
            }

            order.Should().Equal(reportedTwice.ChunkId, reportedOnce.ChunkId, reviewedButReportedAgain.ChunkId, newer.ChunkId, older.ChunkId);

            var first = (await items.ReadReviewAsync(QuizReviewQueue.ToReview, version, 0))!;
            first.Item.PictureText.Should().Be("EESTI");
            first.Item.Withheld.Should().Equal("a map");
            first.Question.HowToTell.Should().Be("A red reflector on a black band means Estonia.");
            first.Question.DecoyNotes.Should().Equal("White reflectors.", string.Empty, "Yellow bands.");

            var retiredEntry = (await items.ReadReviewAsync(QuizReviewQueue.Retired, version, 0))!;
            retiredEntry.Item.ChunkId.Should().Be(retired.ChunkId, "the newest retirement comes first");
            retiredEntry.Question.Kind.Should().Be(AiQuizQuestionKind.Country);

            var reports = new EfAiQuizReportRepository(dbContext);
            reports.Reinstate((await reports.ReadRetiredAsync(retired.ChunkId, AiQuizQuestionKind.Country))!);
            await dbContext.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Practice_ReadsDueQuestionsByCountryAndTopic_AndTheRevealJobLeavesPracticeRoundsBe()
    {
        var member = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var bollards = Guid.NewGuid();
        var poles = Guid.NewGuid();
        var estonia = AiQuizPracticeCard.Missed(member, bollards, AiQuizQuestionKind.Country, "Estonia", QuizRounds.AskedAt.AddDays(-3));
        var brazil = AiQuizPracticeCard.Missed(member, poles, AiQuizQuestionKind.Region, "Brazil", QuizRounds.AskedAt.AddDays(-2));
        var later = AiQuizPracticeCard.Missed(member, Guid.NewGuid(), AiQuizQuestionKind.Country, "Estonia", QuizRounds.AskedAt);
        var learnt = AiQuizPracticeCard.Missed(member, Guid.NewGuid(), AiQuizQuestionKind.Country, "Latvia", QuizRounds.AskedAt.AddDays(-40));
        foreach (var at in new[] { -39, -36, -29, -8 })
        {
            learnt.Answered(right: true, QuizRounds.AskedAt.AddDays(at));
        }

        var practised = QuizRounds.Round();
        practised.ForPractice(member);

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.AiQuizItems.Add(AiQuizItem.Create(bollards, 1, "hash", null, null, "model", QuizRounds.AskedAt, [], topic: AiQuizTopic.Bollards));
            dbContext.AiQuizItems.Add(AiQuizItem.Create(poles, 1, "hash", null, null, "model", QuizRounds.AskedAt, [], topic: AiQuizTopic.UtilityPoles));
            var practice = new EfAiQuizPracticeRepository(dbContext);
            new[] { estonia, brazil, later, learnt }.ToList().ForEach(practice.Add);
            new EfAiQuizRoundRepository(dbContext).Add(practised);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var practice = new EfAiQuizPracticeRepository(dbContext);
            var now = QuizRounds.AskedAt;
            (await practice.ReadDueAsync(member, now, null, null, 10)).Select(card => card.ChunkId).Should().Equal(bollards, poles);
            (await practice.ReadDueAsync(member, now, "estonia", null, 10)).Select(card => card.ChunkId).Should().Equal(bollards);
            (await practice.ReadDueAsync(member, now, null, AiQuizTopic.UtilityPoles, 10)).Select(card => card.ChunkId).Should().Equal(poles);
            (await practice.ReadProgressAsync(member, now)).Should().Be(new QuizPracticeProgress(2, 3, 1));
            (await practice.ReadChunkIdsAsync(member)).Should().HaveCount(4);

            var due = await new EfAiQuizRoundRepository(dbContext).ReadDueAsync(practised.RevealAtUtc.AddYears(1), 1000);
            due.Should().NotContain(round => round.Id == practised.Id);
        }
    }

    [Fact]
    public async Task Answers_ReadWhatTheMemberPicked_AndThePicturesTopic()
    {
        var member = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var round = QuizRounds.Round();
        var wrong = (round.CorrectIndex + 1) % round.Options.Count;
        round.Guess(member, wrong, QuizRounds.AskedAt.AddMinutes(1));
        round.Guess(member + 1, round.CorrectIndex, QuizRounds.AskedAt.AddMinutes(1));

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.AiQuizItems.Add(AiQuizItem.Create(round.ChunkId, 1, "hash", null, null, "model", QuizRounds.AskedAt, [], topic: AiQuizTopic.Bollards));
            new EfAiQuizRoundRepository(dbContext).Add(round);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var answers = await new EfAiQuizRoundRepository(dbContext).ReadAnswersAsync(member);

            answers.Should().ContainSingle().Which.Should().Be(new QuizAnswerRecord(
                round.Kind, "Estonia", null, AiQuizTopic.Bollards, false, round.Options[wrong]), "a \"which country\" round's country is its answer");
        }
    }

    [Fact]
    public async Task DailyStreaks_CountDaysInARowAnsweredRight_AndADayIsPostedOnce()
    {
        // Far in the future, so the daily questions other tests post never come after these.
        var first = new DateOnly(2900 + Random.Shared.Next(0, 90), 1, 1);
        var member = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var other = member + 1;
        var days = Enumerable.Range(0, 4).Select(offset =>
        {
            var round = QuizRounds.Round();
            round.MakeDaily(first.AddDays(offset), QuizRounds.AskedAt.AddDays(1));
            return round;
        }).ToList();
        days[0].Guess(member, (days[0].CorrectIndex + 1) % 4, QuizRounds.AskedAt.AddMinutes(1));
        days[1].Guess(member, days[1].CorrectIndex, QuizRounds.AskedAt.AddMinutes(1));
        days[2].Guess(member, days[2].CorrectIndex, QuizRounds.AskedAt.AddMinutes(1));
        days[2].Guess(other, days[2].CorrectIndex, QuizRounds.AskedAt.AddMinutes(1));
        days.Take(3).ToList().ForEach(round => round.Reveal(QuizRounds.AskedAt.AddDays(1)));

        await using (var dbContext = fixture.CreateDbContext())
        {
            var rounds = new EfAiQuizRoundRepository(dbContext);
            days.ForEach(rounds.Add);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var rounds = new EfAiQuizRoundRepository(dbContext);
            (await rounds.ReadDailyStreaksAsync([member, other, other + 1])).Should().BeEquivalentTo(new Dictionary<ulong, int>
            {
                [member] = 2,
                [other] = 1
            }, "today's question is still open, and a wrong answer before ends the run");
            (await rounds.HasDailyAsync(first.AddDays(3))).Should().BeTrue();
            (await rounds.HasDailyAsync(first.AddDays(4))).Should().BeFalse();

            var twice = QuizRounds.Round();
            twice.MakeDaily(first, QuizRounds.AskedAt.AddDays(1));
            rounds.Add(twice);
            var save = () => dbContext.SaveChangesAsync();
            await save.Should().ThrowAsync<DbUpdateException>("one daily question a day");
        }
    }

    [Fact]
    public async Task ASeries_KeepsItsQuestionsInOrder_WhichTheRevealJobLeavesToIt()
    {
        var series = AiQuizSeries.Create(100, 1, 3, TimeSpan.FromSeconds(60), QuizRounds.AskedAt);
        var questions = Enumerable.Range(0, 3).Select(_ => QuizRounds.Round()).ToList();
        for (var i = 0; i < questions.Count; i++)
        {
            questions[i].JoinSeries(series.Id, 3 - i, 3);
        }

        questions[2].Open(QuizRounds.AskedAt, TimeSpan.FromSeconds(60), new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50));

        await using (var dbContext = fixture.CreateDbContext())
        {
            new EfAiQuizSeriesRepository(dbContext).Add(series);
            var rounds = new EfAiQuizRoundRepository(dbContext);
            questions.ForEach(rounds.Add);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var rounds = new EfAiQuizRoundRepository(dbContext);
            var read = await rounds.ReadSeriesAsync(series.Id);
            read.Select(round => round.SeriesPosition).Should().Equal(1, 2, 3);
            read[0].IsQueued.Should().BeFalse();
            read[0].Speed.Should().Be(new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50));
            read.Skip(1).Should().OnlyContain(round => round.IsQueued && round.SeriesSize == 3);

            (await rounds.ReadDueAsync(QuizRounds.AskedAt.AddDays(1), 1000)).Select(round => round.SeriesId).Should().NotContain(series.Id);
            (await new EfAiQuizSeriesRepository(dbContext).ReadRunningAsync()).Select(running => running.Id).Should().Contain(series.Id);

            rounds.Remove(read.Skip(1));
            (await new EfAiQuizSeriesRepository(dbContext).ReadAsync(series.Id))!.End(QuizRounds.AskedAt.AddMinutes(1), 1);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            (await new EfAiQuizRoundRepository(dbContext).ReadSeriesAsync(series.Id)).Should().ContainSingle();
            (await new EfAiQuizSeriesRepository(dbContext).ReadRunningAsync()).Select(running => running.Id).Should().NotContain(series.Id);
            (await new EfAiQuizSeriesRepository(dbContext).ReadAsync(series.Id))!.StoppedByUserId.Should().Be(1);
        }
    }

    [Fact]
    public async Task ATopic_DrawsOnlyPicturesTaggedWithIt()
    {
        var country = $"country-{Guid.NewGuid():N}";
        AiQuizItem Tagged(AiQuizTopic? topic) =>
            AiQuizItem.Create(Guid.NewGuid(), 1, "hash", country, "guide", "model", QuizRounds.AskedAt,
                [AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Easy)],
                topic: topic);
        var bollards = Tagged(AiQuizTopic.Bollards);
        var poles = Tagged(AiQuizTopic.UtilityPoles);
        var untagged = Tagged(null);

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            await items.ReplaceAsync(bollards);
            await items.ReplaceAsync(poles);
            await items.ReplaceAsync(untagged);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var items = new EfAiQuizItemRepository(dbContext);
            var draw = new QuizItemDraw([AiQuizQuestionKind.Country], [AiQuizDifficulty.Easy], 1, [country]);
            (await items.DrawAsync(draw with { Topic = AiQuizTopic.Bollards }, 10)).Select(item => item.ChunkId).Should().Equal(bollards.ChunkId);
            (await items.DrawAsync(draw with { Topic = AiQuizTopic.Bollards }, 10)).Single().Topic.Should().Be(AiQuizTopic.Bollards);
            (await items.DrawAsync(draw, 10)).Should().HaveCount(3);
        }
    }

    [Fact]
    public async Task Streaks_AreTheLatestGuessesRun_AndTheLongest()
    {
        var member = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var stranger = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var now = DateTimeOffset.UtcNow;

        await using (var dbContext = fixture.CreateDbContext())
        {
            var rounds = new EfAiQuizRoundRepository(dbContext);
            var streak = 0;
            var answers = new[] { true, true, true, false, true };
            for (var index = 0; index < answers.Length; index++)
            {
                var round = QuizRounds.Round();
                rounds.Add(round);
                var guess = round.Guess(member, answers[index] ? round.CorrectIndex : 0, now.AddMinutes(index), streak)!;
                streak = guess.Streak;
            }

            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var streaks = await new EfAiQuizRoundRepository(dbContext).ReadStreaksAsync([member, stranger]);

            streaks.Should().ContainKey(member).WhoseValue.Should().Be(new QuizStreak(1, 3));
            streaks.Should().NotContainKey(stranger, "who never guessed has no streak");
        }
    }

    [Fact]
    public async Task TheStreakBackfill_CountsEachRunOfRightGuesses_FromTheWrongOneBefore()
    {
        var member = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var now = DateTimeOffset.UtcNow;
        var answers = new[] { true, true, false, true, true, true, false, true };
        var roundIds = new List<Guid>();

        await using (var dbContext = fixture.CreateDbContext())
        {
            var rounds = new EfAiQuizRoundRepository(dbContext);
            for (var index = 0; index < answers.Length; index++)
            {
                var round = QuizRounds.Round();
                rounds.Add(round);
                round.Guess(member, answers[index] ? round.CorrectIndex : 0, now.AddMinutes(index));
                roundIds.Add(round.Id);
            }

            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            // Rolled back, so the other tests' rows keep the streaks they were saved with.
            await using var transaction = await dbContext.Database.BeginTransactionAsync();
            await dbContext.Database.ExecuteSqlRawAsync(_20261211202126_AddQuizAnswerStreaks.BackfillStreaksSql);

            var streaks = await dbContext.AiQuizGuesses
                .AsNoTracking()
                .Where(guess => guess.UserId == member)
                .OrderBy(guess => guess.AnsweredAtUtc)
                .Select(guess => guess.Streak)
                .ToListAsync();
            await transaction.RollbackAsync();

            streaks.Should().Equal(1, 2, 0, 1, 2, 3, 0, 1);
        }
    }

    [Fact]
    public async Task Rounds_KeepTheSpeedRuleTheyWerePostedWith()
    {
        var timed = QuizRounds.Round(speed: new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50));
        var template = QuizRounds.Round();
        var untimed = AiQuizRound.Create(template.ChunkId, template.Kind, template.Difficulty, template.Options, template.CorrectIndex, null,
            template.Guide, template.Section, template.Explanation, template.SourceUrl, template.ImageUrl, null, false, null, 100, 1,
            QuizRounds.AskedAt, TimeSpan.FromMinutes(10), howToTell: "A red reflector means Estonia.", optionNotes: ["a", "", "c", "d"]);

        await using (var dbContext = fixture.CreateDbContext())
        {
            var rounds = new EfAiQuizRoundRepository(dbContext);
            rounds.Add(timed);
            rounds.Add(untimed);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var rounds = new EfAiQuizRoundRepository(dbContext);
            (await rounds.ReadAsync(timed.Id))!.Speed.Should().Be(new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50));
            var read = (await rounds.ReadAsync(untimed.Id))!;
            read.Speed.Should().BeNull();
            read.HowToTell.Should().Be("A red reflector means Estonia.", "the round keeps the line it was asked with (#583)");
            read.OptionNotes.Should().Equal("a", string.Empty, "c", "d");
            (await rounds.ReadAsync(timed.Id))!.OptionNotes.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Rounds_KeepGuesses_DueRevealsAndScores()
    {
        var alice = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var bob = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var carol = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var now = DateTimeOffset.UtcNow;

        var recentHard = QuizRounds.Round(difficulty: AiQuizDifficulty.Hard);
        var old = QuizRounds.Round(difficulty: AiQuizDifficulty.Easy);
        Guid recentId;

        await using (var dbContext = fixture.CreateDbContext())
        {
            var rounds = new EfAiQuizRoundRepository(dbContext);
            rounds.Add(recentHard);
            rounds.Add(old);
            recentHard.Guess(alice, recentHard.CorrectIndex, now);
            recentHard.Guess(bob, 0, now);
            old.Guess(bob, old.CorrectIndex, now.AddDays(-30));
            recentId = recentHard.Id;
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var rounds = new EfAiQuizRoundRepository(dbContext);

            var read = await rounds.ReadAsync(recentId);
            read!.Guesses.Should().HaveCount(2);
            read.Options.Should().Equal("Latvia", "Estonia", "Lithuania", "Finland");

            read.Guess(alice, 0, now).Should().BeNull("one guess each");

            // A guess on a round read back, as the guess command makes it, is stored beside the others.
            read.Guess(carol, read.CorrectIndex, now).Should().NotBeNull();
            await dbContext.SaveChangesAsync();

            var allTime = await rounds.ReadScoresAsync(null);
            allTime.Single(line => line.UserId == alice).Should().Be(new QuizScoreLine(alice, 30, 1, 1));
            allTime.Single(line => line.UserId == bob).Should().Be(new QuizScoreLine(bob, 0, 1, 2), "a wrong hard answer lost 10 of the easy one's 10");
            allTime.Single(line => line.UserId == carol).Should().Be(new QuizScoreLine(carol, 30, 1, 1));

            var recent = await rounds.ReadScoresAsync(now.AddDays(-7));
            recent.Single(line => line.UserId == bob).Should().Be(new QuizScoreLine(bob, -10, 0, 1));

            var due = await rounds.ReadDueAsync(QuizRounds.AskedAt.AddMinutes(11), 1000);
            due.Select(round => round.Id).Should().Contain(recentId);
            due.Single(round => round.Id == recentId).Reveal(now);
            await dbContext.SaveChangesAsync();
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var due = await new EfAiQuizRoundRepository(dbContext).ReadDueAsync(QuizRounds.AskedAt.AddMinutes(11), 1000);
            due.Select(round => round.Id).Should().NotContain(recentId);
        }
    }

    private static AiQuizItem Item(string country, AiQuizQuestionKind kind, AiQuizDifficulty difficulty, int version = 1, string? sourceType = "guide") =>
        AiQuizItem.Create(Guid.NewGuid(), version, "hash", country, sourceType, "model", QuizRounds.AskedAt,
            [AiQuizItemQuestion.Create(kind, "Estonia", ["Latvia", "Lithuania", "Finland"], difficulty)]);

    private static AiQuizRound RoundOf(Guid chunkId)
    {
        var template = QuizRounds.Round();
        return AiQuizRound.Create(chunkId, template.Kind, template.Difficulty, template.Options, template.CorrectIndex, null, template.Guide,
            template.Section, template.Explanation, template.SourceUrl, template.ImageUrl, null, false, null, 100, 1, QuizRounds.AskedAt,
            TimeSpan.FromMinutes(10));
    }
}
