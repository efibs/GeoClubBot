using Discord;
using Entities;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.AI;
using GeoClubBot.Tests.TestBuilders;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using Xunit;

namespace GeoClubBot.Tests.Discord;

/// <summary>The admins' review of quiz questions (#585).</summary>
public sealed class AiQuizReviewFormatterTests
{
    private static readonly AiQuizRound Preview = QuizRounds.Round();

    [Fact]
    public void AReportedQuestion_ShowsEverythingAnAdminDecidesBy()
    {
        var item = Item();
        var question = item.Questions[0];
        question.Learn(4, 3, new AiQuizDifficultyLearning(4, 70, 40));
        var open = AiQuizReport.Create(Preview, 7, false, AiQuizReportReason.TooEasy, QuizRounds.AskedAt);
        var answered = AiQuizReport.Create(Preview, 8, true, AiQuizReportReason.Unclear, QuizRounds.AskedAt);
        answered.Dismiss(QuizRounds.AskedAt);

        var text = AiQuizReviewFormatter.Text(
            new QuizReview(QuizReviewQueue.ToReview, item, question, Preview, [open, answered], null, 0, 3), QuizReviewQueue.ToReview);

        text.Should().Be(
            "🔍 **Quiz review** · 1 of 3 to review\n"
            + "**Which country is this?** 🟢 Easy (rated 🔴 Hard)\n"
            + "✅ Estonia · ❌ Latvia, Lithuania, Finland\n"
            + "-# PlonkIt › Bollards · <https://www.plonkit.net/estonia#bollards>\n"
            + "> Estonian bollards carry a red reflector on a black band.\n"
            + "📝 Writing on the picture: “EESTI”\n"
            + "🚫 Not asked of it: the guide's clue is country-wide\n"
            + "🧩 Also asked of it: what is typical\n"
            + $"🤖 Rated <t:{QuizRounds.AskedAt.ToUnixTimeSeconds()}:D> by `vendor/vision:free`\n"
            + "👥 4 guesses, 75 % right\n"
            + "🚩 1 report: too easy (<@7>) · 1 answered before");
    }

    [Fact]
    public void ARetiredQuestion_SaysWhoRetiredItAndWhy_AndOffersReinstate()
    {
        var item = Item();
        var retired = AiQuizRetiredQuestion.Create(item.ChunkId, AiQuizQuestionKind.Country, 9, AiQuizReportReason.WrongAnswer, QuizRounds.AskedAt);
        var review = new QuizReview(QuizReviewQueue.Retired, item, item.Questions[0], null, [], retired, 1, 2);

        var text = AiQuizReviewFormatter.Text(review, QuizReviewQueue.Retired);

        text.Should().StartWith("🔍 **Quiz review** · 2 of 2 retired\n**which country** 🔴 Hard\n");
        text.Should().Contain("⚠️ The picture is no longer in the index");
        text.Should().Contain("👥 Not guessed yet\n🚩 No reports\n");
        text.Should().EndWith($"🗑️ Retired <t:{QuizRounds.AskedAt.ToUnixTimeSeconds()}:R> by <@9> (wrong answer)");
        Labels(AiQuizReviewFormatter.Buttons(review, QuizReviewQueue.Retired)).Should().Equal("Reinstate", "Next");
        AiQuizReviewFormatter.Picture(review).Should().BeNull();
    }

    [Fact]
    public void TheButtons_CarryTheStep_AndReadBack()
    {
        var item = Item();
        var review = new QuizReview(QuizReviewQueue.ToReview, item, item.Questions[0], Preview, [], null, 4, 9);

        var buttons = AiQuizReviewFormatter.Buttons(review, QuizReviewQueue.ToReview).Components
            .OfType<ActionRowComponent>().SelectMany(row => row.Components).OfType<ButtonComponent>().ToList();

        buttons.Select(button => button.Label).Should().Equal("Keep", "Retire", "Next");
        foreach (var button in buttons)
        {
            button.CustomId.Length.Should().BeLessThanOrEqualTo(100);
            var parts = button.CustomId.Split(':');
            var read = AiQuizReviewFormatter.Read(parts[1], parts[2], parts[3], parts[4], parts[5])!.Value;
            read.Queue.Should().Be(QuizReviewQueue.ToReview);
            read.Position.Should().Be(4);
            read.ChunkId.Should().Be(item.ChunkId);
            read.Kind.Should().Be(AiQuizQuestionKind.Country);
        }

        AiQuizReviewFormatter.Read("x", "0", "0", item.ChunkId.ToString("N"), "0").Should().BeNull();
        AiQuizReviewFormatter.Read("k", "7", "0", item.ChunkId.ToString("N"), "0").Should().BeNull();
    }

    [Fact]
    public void TheLastQuestion_HasNoNext()
    {
        var item = Item();

        Labels(AiQuizReviewFormatter.Buttons(new QuizReview(QuizReviewQueue.ToReview, item, item.Questions[0], Preview, [], null, 0, 1),
            QuizReviewQueue.ToReview)).Should().Equal("Keep", "Retire");
    }

    [Theory]
    [InlineData(QuizReviewQueue.ToReview, "🔍 **Quiz review** · Nothing to review: no question is reported, and an admin has looked at every new one.")]
    [InlineData(QuizReviewQueue.Retired, "🔍 **Quiz review** · No question is retired.")]
    public void AnEmptyList_SaysSo(QuizReviewQueue queue, string expected)
    {
        AiQuizReviewFormatter.Text(null, queue).Should().Be(expected);
        Labels(AiQuizReviewFormatter.Buttons(null, queue)).Should().BeEmpty();
    }

    private static AiQuizItem Item() =>
        AiQuizItem.Create(Preview.ChunkId, 1, "hash", "estonia", "plonkit", "vendor/vision:free", QuizRounds.AskedAt,
            [
                AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Hard),
                AiQuizItemQuestion.Create(AiQuizQuestionKind.Clue, "Bollards", ["Poles", "Signs", "Lines"], AiQuizDifficulty.Easy)
            ],
            "EESTI", ["the guide's clue is country-wide"]);

    private static List<string> Labels(MessageComponent component) =>
        [.. component.Components.OfType<ActionRowComponent>().SelectMany(row => row.Components).OfType<ButtonComponent>().Select(button => button.Label)];
}
