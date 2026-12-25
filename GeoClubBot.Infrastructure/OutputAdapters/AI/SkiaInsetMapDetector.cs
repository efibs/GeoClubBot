using System.Collections.Concurrent;
using SkiaSharp;
using UseCases.OutputPorts.AI;

namespace Infrastructure.OutputAdapters.AI;

/// <summary>
/// Finds a map set over a photo's edge by the transparent margin it leaves (#625): the photo is solid up to
/// one side, and past it lies a strip partly transparent, partly not.
///
/// Measured on 995 of production's WebP pictures, nearly all PlonkIt's: 616 of the 617 photos with a map over the edge
/// were found, the photo always filling 82–90% of the width. Of 6,818 PNGs, 32 were, among them maps and a few logos.
/// </summary>
public sealed class SkiaInsetMapDetector(IImageRelay imageRelay) : IInsetMapDetector
{
    /// <summary>A pixel at least this opaque belongs to the photo or the map.</summary>
    private const byte OpaqueFrom = 128;

    /// <summary>How much of a column or row must be opaque for it to be part of the photo.</summary>
    private const double SolidShare = 0.98;

    /// <summary>The outermost strip not looked at: some exports leave a transparent line along the photo's edge.</summary>
    private const double IgnoredBorder = 0.005;

    /// <summary>The photo's share of the picture. Less than half is a collage or a cut-out, all of it has no margin.</summary>
    private const double MinPhotoShare = 0.5;

    private const double MaxPhotoShare = 0.995;

    /// <summary>How much of the margin must be drawn on: less is padding, more is a photo with a flaw.</summary>
    private const double MinMarginOpaque = 0.02;

    private const double MaxMarginOpaque = 0.98;

    /// <summary>By stored name, which is the content's hash: a picture never changes under its name.</summary>
    private readonly ConcurrentDictionary<string, bool> _known = new(StringComparer.Ordinal);

    public async Task<bool> HasInsetMapAsync(string imageUrl, CancellationToken cancellationToken = default)
    {
        if (!RelayedImageUrl.TryReadName(imageUrl, out var name))
        {
            return false;
        }

        if (_known.TryGetValue(name, out var known))
        {
            return known;
        }

        if (await imageRelay.ReadAsync(name, cancellationToken).ConfigureAwait(false) is not { } stored)
        {
            return false;
        }

        await using (stored.Content.ConfigureAwait(false))
        {
            using var copy = new MemoryStream();
            await stored.Content.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
            return _known[name] = HasInsetMap(copy.ToArray());
        }
    }

    /// <summary>The check itself, on a picture's bytes; false for bytes that are no picture.</summary>
    public static bool HasInsetMap(byte[] picture)
    {
        ArgumentNullException.ThrowIfNull(picture);

        using var data = SKData.CreateCopy(picture);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.AlphaType == SKAlphaType.Opaque)
        {
            return false;
        }

        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bitmap = SKBitmap.Decode(codec, info);
        if (bitmap is null)
        {
            return false;
        }

        var columns = new double[info.Width];
        var rows = new double[info.Height];
        var pixels = bitmap.GetPixelSpan();
        for (var y = 0; y < info.Height; y++)
        {
            var row = pixels.Slice(y * bitmap.RowBytes, info.Width * info.BytesPerPixel);
            for (var x = 0; x < info.Width; x++)
            {
                if (row[(x * info.BytesPerPixel) + 3] >= OpaqueFrom)
                {
                    columns[x]++;
                    rows[y]++;
                }
            }
        }

        var acrossColumns = Array.ConvertAll(columns, count => count / info.Height);
        var acrossRows = Array.ConvertAll(rows, count => count / info.Width);

        // The photo starts at one side and the margin lies at the other; the side with the most photo decides.
        var (photo, margin) = new[] { acrossColumns, [.. acrossColumns.Reverse()], acrossRows, [.. acrossRows.Reverse()] }
            .Select(PhotoAndMargin)
            .MaxBy(found => found.Photo);
        return photo is >= MinPhotoShare and <= MaxPhotoShare && margin is >= MinMarginOpaque and <= MaxMarginOpaque;
    }

    /// <summary>How far the photo reaches from the first line on, and how much of the rest is opaque.</summary>
    private static (double Photo, double MarginOpaque) PhotoAndMargin(double[] opaque)
    {
        var end = Math.Max(1, (int)(opaque.Length * IgnoredBorder));
        while (end < opaque.Length && opaque[end] >= SolidShare)
        {
            end++;
        }

        return end >= opaque.Length ? (1, 1) : ((double)end / opaque.Length, opaque.Skip(end).Average());
    }
}
