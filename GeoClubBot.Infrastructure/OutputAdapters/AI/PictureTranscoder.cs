using SkiaSharp;

namespace Infrastructure.OutputAdapters.AI;

/// <summary>
/// Re-encodes pictures for services that refuse some formats.
/// </summary>
internal static class PictureTranscoder
{
    /// <summary>The quality a converted picture is sent at: what Pl@ntNet recommends, and plenty for an embedding.</summary>
    public const int JpegQuality = 90;

    /// <summary>
    /// The picture as a JPEG, or null when it cannot be read: a WebP, GIF (its first frame), BMP or PNG.
    /// Transparent parts become white, as they look on a page, rather than JPEG's black.
    /// </summary>
    public static byte[]? ToJpeg(byte[] picture)
    {
        try
        {
            using var bitmap = SKBitmap.Decode(picture);
            if (bitmap is null)
            {
                return null;
            }

            using var decoded = SKImage.FromBitmap(bitmap);
            using var surface = SKSurface.Create(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
            if (surface is null)
            {
                return null;
            }

            surface.Canvas.Clear(SKColors.White);
            surface.Canvas.DrawImage(decoded, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));

            using var image = surface.Snapshot();
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
            return encoded?.ToArray();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
