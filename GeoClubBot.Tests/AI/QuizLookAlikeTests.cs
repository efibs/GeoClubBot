using FluentAssertions;
using Infrastructure.OutputAdapters.AI;
using SkiaSharp;
using UseCases.UseCases.AI.Quiz;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>"Which one is from X" questions (#580): the check's reply, and the composed picture.</summary>
public sealed class QuizLookAlikeTests
{
    [Theory]
    [InlineData("Same kind: yes\nGiven away: no", true)]
    [InlineData("**Same kind:** Yes.\n- Given away: No", true)]
    [InlineData("Same kind: no\nGiven away: no", false)]
    [InlineData("Same kind: yes\nGiven away: yes", false)]
    [InlineData("Same kind: yes", false)]
    [InlineData("", false)]
    public void TheCheck_PassesOnlyFourOfAKind_ThatGiveNothingAway(string reply, bool fits) =>
        QuizLookAlikeCheckPrompt.Parse(reply).Fits.Should().Be(fits);

    [Fact]
    public void TheCheck_TellsTheModelEachLettersCountry()
    {
        var messages = QuizLookAlikeCheckPrompt.BuildMessages("data:image/jpeg;base64,AAAA", ["Latvia", "Estonia", "Finland", "Lithuania"]);

        messages[^1].ToPlainText().Should().Contain("A is from Latvia").And.Contain("D is from Lithuania");
    }

    [Fact]
    public void TheComposer_DrawsFourPicturesTwoByTwo()
    {
        var pictures = new[] { SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Yellow }.Select(Png).ToList();

        var composed = new SkiaQuizPictureComposer().Compose(pictures);

        using var bitmap = SKBitmap.Decode(composed);
        bitmap.Width.Should().Be((SkiaQuizPictureComposer.CellWidth * 2) + 6);
        bitmap.Height.Should().Be((SkiaQuizPictureComposer.CellHeight * 2) + 6);
        Near(bitmap.GetPixel(SkiaQuizPictureComposer.CellWidth - 20, SkiaQuizPictureComposer.CellHeight - 20), SKColors.Red).Should().BeTrue();
        Near(bitmap.GetPixel(bitmap.Width - 20, SkiaQuizPictureComposer.CellHeight - 20), SKColors.Green).Should().BeTrue();
        Near(bitmap.GetPixel(SkiaQuizPictureComposer.CellWidth - 20, bitmap.Height - 20), SKColors.Blue).Should().BeTrue();
        Near(bitmap.GetPixel(bitmap.Width - 20, bitmap.Height - 20), SKColors.Yellow).Should().BeTrue();
    }

    [Fact]
    public void TheComposer_GivesUp_OnAPictureItCannotRead() =>
        new SkiaQuizPictureComposer().Compose([Png(SKColors.Red), [1, 2, 3], Png(SKColors.Blue), Png(SKColors.Yellow)]).Should().BeNull();

    [Fact]
    public void APicture_CoversItsCell_CroppedEvenly()
    {
        var drawn = SkiaQuizPictureComposer.Cover(1000, 1000, SKRect.Create(0, 0, 640, 400));

        drawn.Width.Should().Be(640);
        drawn.Top.Should().Be(-120);
    }

    private static byte[] Png(SKColor colour)
    {
        using var bitmap = new SKBitmap(300, 200);
        bitmap.Erase(colour);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Whether a JPEG's pixel is the colour it was drawn, give or take the compression.</summary>
    private static bool Near(SKColor pixel, SKColor expected) =>
        Math.Abs(pixel.Red - expected.Red) < 40 && Math.Abs(pixel.Green - expected.Green) < 40 && Math.Abs(pixel.Blue - expected.Blue) < 40;
}
