using SkiaSharp;

namespace MyFeed.Channels.Articles;

/// <summary>Pictures from sources are never stored as they came, only re-encoded.</summary>
public static class Picture
{
    private const int MaxWidth = 800, MaxHeight = 1200, MinSide = 60;
    private const long MaxPixels = 40_000_000;

    // One at a time: a large picture takes 160 MB while it is decoded, and the web app has 512.
    private static readonly Lock One = new();

    /// <summary>A JPEG of bounded size, or nothing when the content isn't a usable picture.</summary>
    public static byte[]? ToJpeg(byte[] content)
    {
        lock (One) return Reencode(content);
    }

    private static byte[]? Reencode(byte[] content)
    {
        using var codec = SKCodec.Create(new MemoryStream(content));
        if (codec is null) return null;
        if (codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp or SKEncodedImageFormat.Gif)) return null;

        // Checked before decoding: a tiny file can claim any size.
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width < MinSide || height < MinSide || (long)width * height > MaxPixels) return null;

        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success) return null;

        var scale = Math.Min(1.0, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));
        var size = new SKImageInfo(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)), SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var surface = SKSurface.Create(size);
        surface.Canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        surface.Canvas.DrawImage(image, new SKRect(0, 0, size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var encoded = surface.Snapshot().Encode(SKEncodedImageFormat.Jpeg, 80);
        return encoded.ToArray();
    }
}
