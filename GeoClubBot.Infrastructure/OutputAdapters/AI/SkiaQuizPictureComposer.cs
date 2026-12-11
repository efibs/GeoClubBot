using SkiaSharp;
using UseCases.OutputPorts.AI;

namespace Infrastructure.OutputAdapters.AI;

/// <summary>Draws a "which one is from X" question's four pictures as one, lettered A–D (#580).</summary>
public sealed class SkiaQuizPictureComposer : IQuizPictureComposer
{
    /// <summary>Each picture's cell: wide like a Street View screenshot, small enough for Discord to show at once.</summary>
    public const int CellWidth = 640;

    public const int CellHeight = 400;

    private const int Gap = 6;
    private const int JpegQuality = 85;
    private const float BadgeRadius = 30;

    private static readonly string[] Letters = ["A", "B", "C", "D"];

    public byte[]? Compose(IReadOnlyList<byte[]> pictures)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        if (pictures.Count != Letters.Length)
        {
            throw new ArgumentException($"A composed question has {Letters.Length} pictures.", nameof(pictures));
        }

        var bitmaps = new List<SKBitmap>();
        try
        {
            foreach (var picture in pictures)
            {
                // A codec is found only for bytes that are a picture; Decode throws rather than answer null without one.
                using var codec = SKCodec.Create(new SKMemoryStream(picture));
                if (codec is null || SKBitmap.Decode(codec) is not { } bitmap)
                {
                    return null;
                }

                bitmaps.Add(bitmap);
            }

            var width = (CellWidth * 2) + Gap;
            var height = (CellHeight * 2) + Gap;
            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.White);

            using var sampling = new SKPaint();
            using var badge = new SKPaint { Color = new SKColor(0, 0, 0, 190), IsAntialias = true };
            using var letter = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var font = new SKFont(SKTypeface.FromFamilyName("DejaVu Sans", SKFontStyle.Bold) ?? SKTypeface.Default, 36);

            for (var index = 0; index < bitmaps.Count; index++)
            {
                var left = (index % 2) * (CellWidth + Gap);
                var top = (index / 2) * (CellHeight + Gap);
                var cell = SKRect.Create(left, top, CellWidth, CellHeight);

                using var image = SKImage.FromBitmap(bitmaps[index]);
                canvas.Save();
                canvas.ClipRect(cell);
                canvas.DrawImage(image, Cover(bitmaps[index].Width, bitmaps[index].Height, cell), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), sampling);
                canvas.Restore();

                var centre = new SKPoint(left + BadgeRadius + 10, top + BadgeRadius + 10);
                canvas.DrawCircle(centre, BadgeRadius, badge);
                canvas.DrawText(Letters[index], centre.X, centre.Y + 13, SKTextAlign.Center, font, letter);
            }

            using var composed = surface.Snapshot();
            using var encoded = composed.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
            return encoded?.ToArray();
        }
        finally
        {
            bitmaps.ForEach(bitmap => bitmap.Dispose());
        }
    }

    /// <summary>Where a picture goes to fill its cell, cropped evenly on the side that is too long.</summary>
    public static SKRect Cover(int width, int height, SKRect cell)
    {
        var scale = Math.Max(cell.Width / width, cell.Height / height);
        var drawnWidth = width * scale;
        var drawnHeight = height * scale;
        return SKRect.Create(cell.MidX - (drawnWidth / 2), cell.MidY - (drawnHeight / 2), drawnWidth, drawnHeight);
    }
}
