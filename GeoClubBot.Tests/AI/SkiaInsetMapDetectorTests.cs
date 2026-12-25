using FluentAssertions;
using Infrastructure.OutputAdapters.AI;
using NSubstitute;
using SkiaSharp;
using UseCases.OutputPorts.AI;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>Maps set over a photo's edge, told by the transparent margin they leave (#625).</summary>
public sealed class SkiaInsetMapDetectorTests
{
    private const int Width = 440;
    private const int Height = 216;

    [Theory]
    [InlineData(SKEncodedImageFormat.Webp)]
    [InlineData(SKEncodedImageFormat.Png)]
    public void FindsAMapStickingOutPastThePhoto(SKEncodedImageFormat format) =>
        SkiaInsetMapDetector.HasInsetMap(Picture(format, canvas =>
        {
            Fill(canvas, SKRect.Create(0, 0, 384, Height));
            canvas.DrawOval(SKRect.Create(320, 90, 115, 120), Paint(SKColors.Beige));
        })).Should().BeTrue();

    [Fact]
    public void FindsIt_BehindATransparentLineAlongThePhotosEdge() =>
        SkiaInsetMapDetector.HasInsetMap(Picture(SKEncodedImageFormat.Png, canvas =>
        {
            Fill(canvas, SKRect.Create(1, 0, 383, Height));
            canvas.DrawOval(SKRect.Create(320, 90, 115, 120), Paint(SKColors.Beige));
        })).Should().BeTrue();

    [Fact]
    public void LeavesAPlainPhoto_EvenInAFormatThatCouldBeTransparent()
    {
        SkiaInsetMapDetector.HasInsetMap(Picture(SKEncodedImageFormat.Png, canvas => Fill(canvas, SKRect.Create(0, 0, Width, Height)))).Should().BeFalse();
        SkiaInsetMapDetector.HasInsetMap(Picture(SKEncodedImageFormat.Jpeg, canvas => Fill(canvas, SKRect.Create(0, 0, Width, Height)))).Should().BeFalse();
    }

    [Fact]
    public void LeavesAPhotoWithNothingButPadding() =>
        SkiaInsetMapDetector.HasInsetMap(Picture(SKEncodedImageFormat.Png, canvas => Fill(canvas, SKRect.Create(0, 0, 384, Height)))).Should().BeFalse();

    [Fact]
    public void LeavesACutOut_SuchAsASignOrALogo() =>
        SkiaInsetMapDetector.HasInsetMap(Picture(SKEncodedImageFormat.Png, canvas => canvas.DrawOval(SKRect.Create(0, 0, Width, Height), Paint(SKColors.Yellow))))
            .Should().BeFalse();

    [Fact]
    public void LeavesBytesThatAreNoPicture() => SkiaInsetMapDetector.HasInsetMap([1, 2, 3]).Should().BeFalse();

    [Fact]
    public async Task ReadsAPictureFromTheRelayOnce_AndLeavesOneItDoesNotHold()
    {
        var name = $"{new string('a', 64)}.webp";
        var bytes = Picture(SKEncodedImageFormat.Webp, canvas =>
        {
            Fill(canvas, SKRect.Create(0, 0, 384, Height));
            canvas.DrawOval(SKRect.Create(320, 90, 115, 120), Paint(SKColors.Beige));
        });
        var relay = Substitute.For<IImageRelay>();
        relay.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<RelayedImageContent?>(null));
        relay.ReadAsync(name, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<RelayedImageContent?>(new RelayedImageContent(new MemoryStream(bytes), "image/webp")));
        var detector = new SkiaInsetMapDetector(relay);

        (await detector.HasInsetMapAsync($"https://bot.example/api/v1/ai/images/{name}")).Should().BeTrue();
        (await detector.HasInsetMapAsync($"https://moved.example/api/v1/ai/images/{name}")).Should().BeTrue();
        await relay.Received(1).ReadAsync(name, Arg.Any<CancellationToken>());

        (await detector.HasInsetMapAsync($"https://bot.example/api/v1/ai/images/{new string('b', 64)}.webp")).Should().BeFalse();
        (await detector.HasInsetMapAsync("https://elsewhere.example/picture.webp")).Should().BeFalse();
    }

    private static byte[] Picture(SKEncodedImageFormat format, Action<SKCanvas> draw)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        draw(surface.Canvas);
        using var image = surface.Snapshot();
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }

    private static void Fill(SKCanvas canvas, SKRect area) => canvas.DrawRect(area, Paint(SKColors.SteelBlue));

    private static SKPaint Paint(SKColor color) => new() { Color = color };
}
