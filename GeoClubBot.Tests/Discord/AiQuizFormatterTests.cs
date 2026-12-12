using Discord;
using Entities;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.AI;
using GeoClubBot.Tests.TestBuilders;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using Xunit;

namespace GeoClubBot.Tests.Discord;

/// <summary>The quiz's messages (#491): nothing of the answer shows until it is revealed.</summary>
public sealed class AiQuizFormatterTests
{
    [Fact]
    public void Question_AsksWithoutGivingTheAnswerAway()
    {
        var round = QuizRounds.Round();

        var text = AiQuizFormatter.Question(round);

        text.Should().StartWith("🧩 **Guide quiz** · 🟡 Medium (20 points, wrong −7 points)\n**Which country is this?**\n");
        text.Should().Contain("one guess each").And.Contain("nobody has guessed yet").And.Contain("<t:");
        text.Should().NotContain("Estonia").And.NotContain("plonkit", "the guide's words and link give the answer away");
    }

    [Theory]
    [InlineData(AiQuizQuestionKind.Region, "**Where in Mongolia was this picture taken?**")]
    [InlineData(AiQuizQuestionKind.Clue, "**What in this picture is typical of Mongolia?**")]
    public void Question_WithinACountry_AsksWhatTheCountryLeavesOpen(AiQuizQuestionKind kind, string asked)
    {
        var text = AiQuizFormatter.Question(QuizRounds.Round(kind, AiQuizDifficulty.Hard, countryName: "Mongolia"));

        text.Should().StartWith($"🧩 **Guide quiz** · Mongolia · 🔴 Hard (30 points, wrong −10 points)\n{asked}");
    }

    [Fact]
    public void Question_CountsGuessesAndRightOnes()
    {
        var round = QuizRounds.Round();
        round.Guess(2, 1, QuizRounds.AskedAt);
        round.Guess(3, 0, QuizRounds.AskedAt);

        AiQuizFormatter.Question(round).Should().Contain("2 guessed · 1 right");
    }

    [Fact]
    public void Revealed_ShowsTheAnswerTheTallyAndTheGuide()
    {
        var round = QuizRounds.Round();
        round.Guess(2, 1, QuizRounds.AskedAt);
        round.Guess(3, 0, QuizRounds.AskedAt);
        round.Reveal(QuizRounds.AskedAt.AddMinutes(10));

        var text = AiQuizFormatter.Revealed(round);

        text.Should().Contain("✅ **Estonia** · 1 of 2 got it\n⚡ Fastest: <@2> 0 s\n> Estonian bollards carry a red reflector on a black band.\n-# PlonkIt › Bollards · <https://www.plonkit.net/estonia#bollards>");
    }

    [Fact]
    public void Verdict_TellsAWrongGuessTheAnswer_AndTheScore()
    {
        var round = QuizRounds.Round();
        var guess = round.Guess(2, 0, QuizRounds.AskedAt)!;
        var outcome = new QuizGuessOutcome(round, guess, new QuizScoreLine(2, 5, 3, 4), new QuizScoreLine(2, 2, 1, 2), 7);

        var text = AiQuizFormatter.Verdict(outcome);

        text.Should().StartWith("❌ Not quite: you picked **Latvia**, it is **Estonia**. −7 points.\n> Estonian bollards");
        text.Should().EndWith("-# You: 5 points (3 of 4 right) all time · 2 points (1 of 2 right) in the last 7 days. Keep it to yourself until the answer is out!");
    }

    [Fact]
    public void Verdict_ScoresARightGuessByDifficulty()
    {
        var round = QuizRounds.Round(difficulty: AiQuizDifficulty.Hard);
        var guess = round.Guess(2, 1, QuizRounds.AskedAt)!;

        AiQuizFormatter.Verdict(new QuizGuessOutcome(round, guess, new QuizScoreLine(2, 3, 1, 1), new QuizScoreLine(2, 3, 1, 1), 7))
            .Should().StartWith("✅ Right: **Estonia**! +30 points: answered after 0 s.");
    }

    [Fact]
    public void Verdict_SaysWhatASlowRightAnswerScored_OfItsValue()
    {
        var round = QuizRounds.Round(speed: new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50));
        var guess = round.Guess(2, round.CorrectIndex, QuizRounds.AskedAt.AddSeconds(315))!;

        AiQuizFormatter.Verdict(new QuizGuessOutcome(round, guess, new QuizScoreLine(2, 15, 1, 1), new QuizScoreLine(2, 15, 1, 1), 7))
            .Should().StartWith("✅ Right: **Estonia**! +15 points of 20: answered after 5 min 15 s.");
    }

    [Fact]
    public void Question_StatesTheSpeedRule_WhenTheRoundHasOne()
    {
        AiQuizFormatter.Question(QuizRounds.Round(speed: new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50)))
            .Should().Contain("only you see whether you were right. Full points for 30 s, then down to 50 % by the reveal.\n");
        AiQuizFormatter.Question(QuizRounds.Round()).Should().NotContain("Full points");
    }

    [Fact]
    public void Revealed_NamesTheFastestRightAnswers()
    {
        var round = QuizRounds.Round();
        round.Guess(5, round.CorrectIndex, QuizRounds.AskedAt.AddSeconds(75));
        round.Guess(6, 0, QuizRounds.AskedAt.AddSeconds(5));
        round.Guess(7, round.CorrectIndex, QuizRounds.AskedAt.AddSeconds(12));
        round.Reveal(QuizRounds.AskedAt.AddMinutes(10));

        AiQuizFormatter.Revealed(round).Should().Contain("⚡ Fastest: <@7> 12 s · <@5> 1 min 15 s\n");
    }

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(59, "59 s")]
    [InlineData(120, "2 min")]
    [InlineData(3_725, "1 h 2 min")]
    [InlineData(7_200, "2 h")]
    public void Duration_IsShort(int seconds, string expected) =>
        AiQuizFormatter.Duration(TimeSpan.FromSeconds(seconds)).Should().Be(expected);

    [Fact]
    public void Verdict_CelebratesAMilestone_WithTheBonusApart()
    {
        var round = QuizRounds.Round();
        var guess = round.Guess(2, round.CorrectIndex, QuizRounds.AskedAt, streakBefore: 4, new AiQuizStreakBonus([5, 10, 20], 50))!;
        var line = new QuizScoreLine(2, 30, 5, 5);

        var text = AiQuizFormatter.Verdict(new QuizGuessOutcome(round, guess, line, line, 7, 4, 5, 10));

        text.Should().StartWith("✅ Right: **Estonia**! +20 points: answered after 0 s.\n🔥 **5 in a row!** +10 points bonus.\n");
    }

    [Fact]
    public void Verdict_CountsTheRun_TowardsTheNextMilestone()
    {
        var round = QuizRounds.Round();
        var guess = round.Guess(2, round.CorrectIndex, QuizRounds.AskedAt, streakBefore: 2)!;
        var line = new QuizScoreLine(2, 20, 3, 3);

        AiQuizFormatter.Verdict(new QuizGuessOutcome(round, guess, line, line, 7, 2, 3, 5))
            .Should().Contain("\n🔥 3 in a row · bonus at 5.\n");
    }

    [Fact]
    public void Verdict_SaysAWrongAnswerEndsTheRun()
    {
        var round = QuizRounds.Round();
        var guess = round.Guess(2, 0, QuizRounds.AskedAt, streakBefore: 4)!;
        var line = new QuizScoreLine(2, 20, 4, 5);

        AiQuizFormatter.Verdict(new QuizGuessOutcome(round, guess, line, line, 7, 4, 4))
            .Should().Contain("−7 points.\nYour run of 4 right answers in a row ends here.\n");
    }

    [Fact]
    public void Leaderboard_ShowsRunsGoingOn_AndTheMembersOwnStreak()
    {
        var streaks = new Dictionary<ulong, QuizStreak> { [1] = new(6, 9), [2] = new(1, 3) };
        var board = new QuizLeaderboard(
            [new QuizScoreLine(1, 90, 8, 9), new QuizScoreLine(2, 40, 3, 5)],
            [],
            7,
            (new QuizScoreLine(2, 40, 3, 5), 2),
            null,
            streaks,
            2);

        var text = AiQuizFormatter.Leaderboard(board);

        text.Should().Contain("🥇 <@1> · 90 points (8 of 9 right) · 🔥 6\n🥈 <@2> · 40 points (3 of 5 right)\n");
        text.Should().EndWith("\n🔥 Your streak: 1 right in a row · best 3");
    }

    [Fact]
    public void Buttons_OfferFourAnswers_ThenRevealAndAnother()
    {
        var round = QuizRounds.Round();

        var rows = AiQuizFormatter.Buttons(round).Components.OfType<ActionRowComponent>().ToList();

        rows.Should().HaveCount(2);
        rows[0].Components.OfType<ButtonComponent>().Select(button => button.Label).Should().Equal("Latvia", "Estonia", "Lithuania", "Finland");
        rows[0].Components.OfType<ButtonComponent>().Should().OnlyContain(button => button.Style == ButtonStyle.Secondary && !button.IsDisabled,
            "the right answer must look like the others");
        rows[1].Components.OfType<ButtonComponent>().Select(button => button.Label).Should().Equal("Reveal", "Another", "Report");
    }

    [Fact]
    public void Buttons_OnceRevealed_DisableTheAnswers_AndMarkTheRightOne()
    {
        var round = QuizRounds.Round();
        round.Reveal(QuizRounds.AskedAt);

        var rows = AiQuizFormatter.Buttons(round).Components.OfType<ActionRowComponent>().ToList();

        var answers = rows[0].Components.OfType<ButtonComponent>().ToList();
        answers.Should().OnlyContain(button => button.IsDisabled);
        answers[1].Style.Should().Be(ButtonStyle.Success);
        rows[1].Components.OfType<ButtonComponent>().Select(button => button.Label).Should().Equal("Another", "Report");
    }

    [Fact]
    public void Leaderboard_SharesRanksOnTies_AndSaysWhereTheMemberStands()
    {
        var board = new QuizLeaderboard(
            [new QuizScoreLine(1, 9, 4, 5), new QuizScoreLine(2, 9, 5, 6), new QuizScoreLine(3, 4, 2, 2)],
            [],
            7,
            (new QuizScoreLine(3, 4, 2, 2), 3),
            null);

        var text = AiQuizFormatter.Leaderboard(board);

        text.Should().Contain("🥇 <@1> · 9 points (4 of 5 right)\n🥇 <@2> · 9 points (5 of 6 right)\n🥉 <@3> · 4 points (2 of 2 right)");
        text.Should().Contain("**Last 7 days**\nNobody has scored yet.");
        text.Should().EndWith("You: #3 with 4 points (2 of 2 right) all time · no answers in the last 7 days");
    }

    [Fact]
    public void Leaderboard_NamesTheScoring_AndShowsANegativeTotal()
    {
        var board = new QuizLeaderboard([new QuizScoreLine(1, -7, 0, 1)], [], 7, (new QuizScoreLine(1, -7, 0, 1), 1), null);

        var text = AiQuizFormatter.Leaderboard(board);

        text.Should().Contain("-# A right answer scores 10 points when easy, 20 when medium, 30 when hard; a wrong one loses a third of that.");
        text.Should().Contain("🥇 <@1> · −7 points (0 of 1 right)");
    }

    [Fact]
    public void TheHowToTell_LeadsTheExplanation_InTheVerdictAndTheReveal()
    {
        var template = QuizRounds.Round();
        var round = AiQuizRound.Create(template.ChunkId, template.Kind, template.Difficulty, template.Options, template.CorrectIndex, null,
            template.Guide, template.Section, template.Explanation, template.SourceUrl, template.ImageUrl, null, false, null, 100, 1,
            QuizRounds.AskedAt, TimeSpan.FromMinutes(10), howToTell: "A red reflector on a black band means Estonia.");
        round.Reveal(QuizRounds.AskedAt.AddMinutes(10));

        AiQuizFormatter.Revealed(round).Should().Contain(
            "💡 *How to tell:* A red reflector on a black band means Estonia.\n> Estonian bollards carry a red reflector on a black band.\n-# PlonkIt");
        AiQuizFormatter.Revealed(QuizRounds.Round()).Should().NotContain("How to tell");
    }

    [Fact]
    public void AWrongGuess_IsToldWhyItsAnswerIsWrong_AndTheRevealTellsAll()
    {
        var template = QuizRounds.Round();
        var notes = template.Options.Select((option, index) => index == template.CorrectIndex ? "Never shown." : $"{option} has white reflectors.").ToList();
        notes[(template.CorrectIndex + 1) % 4] = string.Empty;
        var round = AiQuizRound.Create(template.ChunkId, template.Kind, template.Difficulty, template.Options, template.CorrectIndex, null,
            template.Guide, template.Section, template.Explanation, template.SourceUrl, template.ImageUrl, null, false, null, 100, 1,
            QuizRounds.AskedAt, TimeSpan.FromMinutes(10), optionNotes: notes);
        var picked = (template.CorrectIndex + 2) % 4;
        var silent = (template.CorrectIndex + 1) % 4;
        var guess = round.Guess(7, picked, QuizRounds.AskedAt.AddSeconds(5))!;

        var verdict = AiQuizFormatter.Verdict(new QuizGuessOutcome(round, guess, new QuizScoreLine(7, -7, 0, 1), new QuizScoreLine(7, -7, 0, 1), 30));
        verdict.Should().Contain($"🔎 *Why not {round.Options[picked]}:* {round.Options[picked]} has white reflectors.");

        round.Reveal(QuizRounds.AskedAt.AddMinutes(10));
        var revealed = AiQuizFormatter.Revealed(round);
        revealed.Should().Contain($"❌ *{round.Options[picked]}:* {round.Options[picked]} has white reflectors.");
        revealed.Should().NotContain("Never shown").And.NotContain($"❌ *{round.Options[silent]}:*");

        var silentGuess = AiQuizRound.Create(template.ChunkId, template.Kind, template.Difficulty, template.Options, template.CorrectIndex, null,
            template.Guide, template.Section, template.Explanation, template.SourceUrl, template.ImageUrl, null, false, null, 100, 1,
            QuizRounds.AskedAt, TimeSpan.FromMinutes(10), optionNotes: notes);
        var quiet = silentGuess.Guess(8, silent, QuizRounds.AskedAt.AddSeconds(5))!;
        AiQuizFormatter.Verdict(new QuizGuessOutcome(silentGuess, quiet, new QuizScoreLine(7, -7, 0, 1), new QuizScoreLine(7, -7, 0, 1), 30))
            .Should().NotContain("Why not");
    }

    [Fact]
    public void ASeriesQuestion_SaysWhereInTheSeriesItIs_AndOffersStopInsteadOfAnother()
    {
        var seriesId = Guid.NewGuid();
        var round = QuizRounds.Round();
        round.JoinSeries(seriesId, 3, 10);
        round.Open(QuizRounds.AskedAt, TimeSpan.FromSeconds(60), new AiQuizSpeedRule(TimeSpan.FromSeconds(30), 50));

        var text = AiQuizFormatter.Question(round);
        text.Should().StartWith("🎬 **Quiz series 3/10** · 🟡 Medium");
        text.Should().EndWith(", then the next question follows");
        var buttons = AiQuizFormatter.Buttons(round).Components.OfType<ActionRowComponent>().SelectMany(row => row.Components).OfType<ButtonComponent>().ToList();
        buttons.Select(button => button.Label).Should().NotContain("Another");
        buttons.Single(button => button.Label == "Stop series").CustomId.Should().Be($"ai-quiz-series-stop:{seriesId:N}");
        AiQuizFormatter.ReadSeriesId($"{seriesId:N}").Should().Be(seriesId);
        AiQuizFormatter.ReadSeriesId("nonsense").Should().BeNull();

        round.Reveal(QuizRounds.AskedAt.AddSeconds(60));
        AiQuizFormatter.Buttons(round).Components.OfType<ActionRowComponent>().SelectMany(row => row.Components).OfType<ButtonComponent>()
            .Select(button => button.Label).Should().NotContain(["Stop series", "Another", "Reveal"]);
    }

    [Fact]
    public void APracticeQuestion_ShowsNoPoints_AndTheQueue()
    {
        var round = QuizRounds.Round();
        round.ForPractice(7);

        var text = AiQuizFormatter.PracticeQuestion(new QuizPracticeQuestion(round, IsReview: true, new QuizPracticeProgress(2, 5, 1)));

        text.Should().StartWith("🎯 **Practice** · 🟡 Medium\n");
        text.Should().Contain("🔁 Back from your practice queue");
        text.Should().EndWith("-# No points, only you see it · your queue: 2 due · 5 coming back · 1 learnt");
    }

    [Fact]
    public void APracticeVerdict_SaysWhenTheQuestionComesBack()
    {
        var round = QuizRounds.Round();
        round.ForPractice(7);
        var card = AiQuizPracticeCard.Missed(7, round.ChunkId, round.Kind, "Estonia", QuizRounds.AskedAt);

        var text = AiQuizFormatter.PracticeVerdict(new QuizPracticeOutcome(round, 0, Right: false, card));

        text.Should().StartWith("❌ Not quite: you picked **Latvia**, it is **Estonia**.");
        text.Should().EndWith($"-# 🔁 It comes back <t:{card.DueAtUtc.ToUnixTimeSeconds()}:R>.");
        AiQuizFormatter.PracticeVerdict(new QuizPracticeOutcome(round, 1, Right: true, null)).Should().EndWith("it stays out of your practice queue.");
    }

    [Fact]
    public void ThePracticeNextButton_CarriesTheFilters()
    {
        var id = AiQuizFormatter.PracticeNextId("Brazil", true, AiQuizDifficulty.Hard, AiQuizTopic.Bollards);

        id.Should().StartWith("ai-quiz-practice-next:");
        AiQuizFormatter.ReadAgainFilters(id["ai-quiz-practice-next:".Length..])
            .Should().Be(("Brazil", true, AiQuizDifficulty.Hard, AiQuizTopic.Bollards));
    }

    [Fact]
    public void Stats_ListAccuracyAndMisses_WithAPractiseHint()
    {
        var stats = QuizStats.Of(7,
        [
            new QuizAnswerRecord(AiQuizQuestionKind.Country, "Latvia", null, AiQuizTopic.Bollards, false, "Lithuania"),
            new QuizAnswerRecord(AiQuizQuestionKind.Country, "Estonia", null, AiQuizTopic.Bollards, true, "Estonia"),
            new QuizAnswerRecord(AiQuizQuestionKind.Region, "Brazil", "Bahia", null, true, "Bahia")
        ]);

        AiQuizFormatter.Stats(stats, own: true).Should().Be(
            "📊 **Quiz stats** · yours\n" +
            "3 answers, 2 right (67 %)\n\n" +
            "**🌍 By country**\n- Brazil: 1 of 1 (100 %)\n- Estonia: 1 of 1 (100 %)\n- Latvia: 0 of 1 (0 %)\n\n" +
            "**🗺️ Where in the country**\n- Bahia (Brazil): 1 of 1 (100 %)\n\n" +
            "**🏷️ By topic**\n- Bollards: 1 of 2 (50 %)\n\n" +
            "**❌ Missed most**\n- Latvia: 1 miss of 1\n\n" +
            "**🔀 Taken for another country**\n- Latvia taken for Lithuania\n\n" +
            "-# Practise: `/ai quiz country:Latvia`");
    }

    [Fact]
    public void Stats_OfSomeoneElse_NameThem_AndOfNobodyYet_SaySo()
    {
        AiQuizFormatter.Stats(QuizStats.Of(8, []), own: false).Should().Be(
            "📊 **Quiz stats** · <@8>\nThey have not answered a quiz question yet.");
        AiQuizFormatter.Stats(QuizStats.Of(7, []), own: true).Should().EndWith("try `/ai quiz`.");
    }

    [Fact]
    public void TheDailyQuestion_IsHeadedByItsDay_AndOffersNoOther()
    {
        var round = QuizRounds.Round();
        round.MakeDaily(new DateOnly(2026, 11, 21), QuizRounds.AskedAt.AddDays(1));

        var text = AiQuizFormatter.Question(round);
        text.Should().StartWith("📅 **Daily quiz** · 21 November · 🟡 Medium");
        text.Should().Contain("Get it right day after day for a daily streak.");
        text.Should().NotContain("Full points for");
        AiQuizFormatter.Buttons(round).Components.OfType<ActionRowComponent>().SelectMany(row => row.Components).OfType<ButtonComponent>()
            .Select(button => button.Label).Should().NotContain("Another");
    }

    [Theory]
    [InlineData(true, 4, "📅 Daily streak: **5 days** in a row.")]
    [InlineData(true, 0, "📅 Daily streak: **1 day** in a row.")]
    [InlineData(false, 4, "📅 Your daily streak of 4 days ends here.")]
    public void TheVerdictOnTheDailyQuestion_ShowsTheDailyStreak(bool right, int before, string expected)
    {
        var round = QuizRounds.Round();
        round.MakeDaily(new DateOnly(2026, 11, 21), QuizRounds.AskedAt.AddDays(1));
        var guess = round.Guess(7, right ? round.CorrectIndex : 0, QuizRounds.AskedAt.AddHours(3))!;
        var line = new QuizScoreLine(7, guess.Points, right ? 1 : 0, 1);

        AiQuizFormatter.Verdict(new QuizGuessOutcome(round, guess, line, line, 7, DailyStreakBefore: before)).Should().Contain(expected);
    }

    [Fact]
    public void TheLeaderboard_ShowsDailyStreaksOfTwoOrMore_AndTheMembersOwn()
    {
        var board = new QuizLeaderboard([new QuizScoreLine(7, 50, 3, 4), new QuizScoreLine(8, 20, 1, 1)], [], 7,
            (new QuizScoreLine(8, 20, 1, 1), 2), null, null, 8, new Dictionary<ulong, int> { [7] = 3, [8] = 1 });

        var text = AiQuizFormatter.Leaderboard(board);
        text.Should().Contain("🥇 <@7> · 50 points (3 of 4 right) · 📅 3\n");
        text.Should().Contain("🥈 <@8> · 20 points (1 of 1 right)\n");
        text.Should().EndWith("📅 Your daily streak: 1 day");
    }

    [Fact]
    public void TheLastSeriesQuestion_SaysTheScoreboardFollows()
    {
        var round = QuizRounds.Round();
        round.JoinSeries(Guid.NewGuid(), 5, 5);
        round.Open(QuizRounds.AskedAt, TimeSpan.FromSeconds(60), null);

        AiQuizFormatter.Question(round).Should().EndWith(", then the scoreboard");
    }

    [Fact]
    public void ASeriesOpening_SaysHowItRuns_AndWhenFewerQuestionsFit()
    {
        var series = AiQuizSeries.Create(100, 42, 4, TimeSpan.FromSeconds(60), QuizRounds.AskedAt);

        AiQuizFormatter.SeriesStart(new QuizSeriesStart(series, QuizRounds.Round(), 10)).Should().Be(
            "🎬 **Quiz series**: 4 questions, 1 min each, started by <@42>.\n"
            + "Each answer is shown when its time is up and the next question follows at once; the scoreboard comes at the end.\n"
            + "-# Only 4 of the 10 questions asked for fit that choice.\n");
        AiQuizFormatter.SeriesStart(new QuizSeriesStart(series, QuizRounds.Round(), 4)).Should().NotContain("Only");
    }

    [Fact]
    public void ASeriesScoreboard_RanksTheSeriesAlone_AndSaysWhoStoppedIt()
    {
        var series = AiQuizSeries.Create(100, 42, 10, TimeSpan.FromSeconds(60), QuizRounds.AskedAt);
        series.End(QuizRounds.AskedAt.AddMinutes(5), 42);

        AiQuizFormatter.SeriesEnd(new QuizSeriesScoreboard(series, 4, [new QuizScoreLine(7, 50, 3, 4), new QuizScoreLine(8, 20, 1, 1)])).Should().Be(
            "⏹️ **Quiz series stopped** by <@42> after 4 of 10 questions\n"
            + "🥇 <@7> · 50 points (3 of 4 right)\n"
            + "🥈 <@8> · 20 points (1 of 1 right)\n"
            + "-# Every answer also counts on the quiz leaderboard.");

        var over = AiQuizSeries.Create(100, 42, 3, TimeSpan.FromSeconds(60), QuizRounds.AskedAt);
        over.End(QuizRounds.AskedAt.AddMinutes(3));
        AiQuizFormatter.SeriesEnd(new QuizSeriesScoreboard(over, 3, [])).Should().StartWith("🏁 **Quiz series over**: 3 questions\nNobody answered.");
    }

    [Fact]
    public void ATopicsQuestion_NamesTheTopic_AndAnotherAsksTheSame()
    {
        var template = QuizRounds.Round();
        var round = AiQuizRound.Create(template.ChunkId, template.Kind, template.Difficulty, template.Options, template.CorrectIndex, null,
            template.Guide, template.Section, template.Explanation, template.SourceUrl, template.ImageUrl, null, false, null, 100, 1,
            QuizRounds.AskedAt, TimeSpan.FromMinutes(10), askedTopic: AiQuizTopic.UtilityPoles);

        AiQuizFormatter.Question(round).Should().StartWith("🧩 **Guide quiz** · Utility poles · 🟡 Medium");
        AiQuizFormatter.Buttons(round).Components.OfType<ActionRowComponent>().SelectMany(row => row.Components).OfType<ButtonComponent>()
            .Single(button => button.Label == "Another").CustomId.Should().Be("ai-quiz-again:0:0:t1:");
    }

    [Fact]
    public void ReportReasons_RoundTrip_ThroughTheirButtons()
    {
        var round = Guid.NewGuid();

        var buttons = AiQuizFormatter.ReportReasons(round).Components.OfType<ActionRowComponent>().Single().Components.OfType<ButtonComponent>().ToList();

        buttons.Select(button => button.Label).Should().Equal("Gives the answer away", "Wrong answer", "Too easy", "Unclear");
        foreach (var button in buttons)
        {
            button.CustomId.Length.Should().BeLessThanOrEqualTo(100);
            var parts = button.CustomId.Split(':');
            parts[0].Should().Be(Constants.ComponentIds.AiQuizReportReasonButtonId);
            AiQuizFormatter.ReadReportReason(parts[1], parts[2])!.Value.RoundId.Should().Be(round);
        }

        AiQuizFormatter.ReadReportReason(round.ToString("N"), "9").Should().BeNull();
    }

    [Fact]
    public void RetireButtons_CarryTheQuestion_AndShowTheOppositeOfItsState()
    {
        var chunk = Guid.NewGuid();

        var retire = AiQuizFormatter.RetireButtons(chunk, AiQuizQuestionKind.Region, retired: false).Components
            .OfType<ActionRowComponent>().Single().Components.OfType<ButtonComponent>().Single();
        var reinstate = AiQuizFormatter.RetireButtons(chunk, AiQuizQuestionKind.Region, retired: true).Components
            .OfType<ActionRowComponent>().Single().Components.OfType<ButtonComponent>().Single();

        retire.Label.Should().Be("Retire");
        reinstate.Label.Should().Be("Reinstate");
        var parts = retire.CustomId.Split(':');
        AiQuizFormatter.ReadQuestionId(parts[1], parts[2]).Should().Be((chunk, AiQuizQuestionKind.Region));
    }

    [Fact]
    public void ReportNotice_ShowsTheAdminsTheQuestionTheAnswerAndWhy()
    {
        var round = QuizRounds.Round();
        var report = AiQuizReport.Create(round, 8, byAdmin: false, AiQuizReportReason.GivesAnswerAway, QuizRounds.AskedAt);

        var text = AiQuizFormatter.ReportNotice(new QuizReportNotice(round, report, 2, Retired: true, 555));

        text.Should().Be(
            "🚩 **Quiz report** · Gives the answer away · by <@8>\n"
            + "**Which country is this?** 🟡 Medium\n"
            + "✅ Estonia · ❌ Latvia, Lithuania, Finland\n"
            + "-# PlonkIt › Bollards · <https://www.plonkit.net/estonia#bollards>\n"
            + "**Retired**: it won't be asked again. · 2 reports");
    }

    [Theory]
    [InlineData(true, "🚩 Thanks: reported as *too easy*. The question is retired and won't be asked again.")]
    [InlineData(false, "🚩 Thanks: reported as *too easy*. 1 of 2 reports needed to retire it; an admin will look at it.")]
    public void ReportThanks_SaysWhatTheReportDid(bool retired, string expected) =>
        AiQuizFormatter.ReportThanks(new QuizReportOutcome(QuizRounds.Round(), retired, 1, 2), AiQuizReportReason.TooEasy).Should().Be(expected);

    [Fact]
    public void AgainId_CarriesTheFilters_WithinDiscordsLimit()
    {
        AiQuizFormatter.AgainId("Vietnam", true, AiQuizDifficulty.Hard).Should().Be("ai-quiz-again:1:3:Vietnam");
        AiQuizFormatter.AgainId(null, false, null).Should().Be("ai-quiz-again:0:0:");
        AiQuizFormatter.AgainId(new string('x', 200), false, null).Length.Should().BeLessThanOrEqualTo(100);
        AiQuizFormatter.AgainId("a:b", false, null).Should().Be("ai-quiz-again:0:0:a b", "a colon would split the id's parts");
        AiQuizFormatter.AgainId("Japan", false, null, AiQuizTopic.UtilityPoles).Should().Be("ai-quiz-again:0:0:t1:Japan");
        AiQuizFormatter.AgainId(new string('x', 200), false, null, AiQuizTopic.WritingAndLanguage).Length.Should().BeLessThanOrEqualTo(100);
    }

    [Theory]
    [InlineData(null, false, null, null)]
    [InlineData(null, true, AiQuizDifficulty.Easy, AiQuizTopic.Bollards)]
    [InlineData("Vietnam", false, AiQuizDifficulty.Hard, AiQuizTopic.Other)]
    [InlineData("South Africa", true, null, null)]
    [InlineData("Thailand", false, null, AiQuizTopic.WritingAndLanguage)]
    [InlineData("t1:", false, null, null)]
    public void ReadAgainFilters_ReadsBackWhatAgainIdWrote(string? country, bool lesserKnownOnly, AiQuizDifficulty? difficulty, AiQuizTopic? topic)
    {
        var filters = AiQuizFormatter.AgainId(country, lesserKnownOnly, difficulty, topic)["ai-quiz-again:".Length..];

        AiQuizFormatter.ReadAgainFilters(filters).Should().Be((country?.Replace(':', ' ').Trim(), lesserKnownOnly, difficulty, topic));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AWhichOneQuestion_AsksForAnother_OfItsKind(bool lesserKnownOnly, bool whichOne)
    {
        var filters = AiQuizFormatter.AgainId("Estonia", lesserKnownOnly, AiQuizDifficulty.Medium, AiQuizTopic.Bollards, whichOne)["ai-quiz-again:".Length..];

        AiQuizFormatter.IsWhichOne(filters).Should().Be(whichOne);
        AiQuizFormatter.ReadAgainFilters(filters).Should().Be(("Estonia", lesserKnownOnly, AiQuizDifficulty.Medium, AiQuizTopic.Bollards));
    }

    [Fact]
    public void AWhichOneQuestion_AsksWhichPictureIsFromTheCountry()
    {
        var round = AiQuizRound.Create(Guid.NewGuid(), AiQuizQuestionKind.WhichOne, AiQuizDifficulty.Medium, ["A", "B", "C", "D"], 2, "Estonia",
            "PlonkIt", "Bollards", "Estonian bollards carry a red reflector.", "https://www.plonkit.net/estonia", "https://bot.example/composed.jpg",
            null, false, null, 1, 2, QuizRounds.AskedAt, TimeSpan.FromMinutes(10));

        AiQuizFormatter.Ask(round).Should().Be("Which of these four pictures is from Estonia?");
    }

    [Theory]
    [InlineData("1:Vietnam", "Vietnam", true)]
    [InlineData("0:", null, false)]
    public void ReadAgainFilters_StillReadsTheButtonsOfOldMessages(string filters, string? country, bool lesserKnownOnly) =>
        AiQuizFormatter.ReadAgainFilters(filters).Should().Be((country, lesserKnownOnly, (AiQuizDifficulty?)null, (AiQuizTopic?)null));

    [Fact]
    public void PickId_ReadsBack()
    {
        var id = Guid.NewGuid();
        var parts = AiQuizFormatter.PickId(id, 3).Split(':');

        parts[0].Should().Be("ai-quiz-pick");
        AiQuizFormatter.ReadPick(parts[1], parts[2]).Should().Be((id, 3));
        AiQuizFormatter.ReadPick("nope", "1").Should().BeNull();
    }
}
