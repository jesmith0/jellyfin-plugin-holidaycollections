using System;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.HolidayCollections.Sync;
using SkiaSharp;
using Xunit;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

public sealed class ArtworkPainterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hm-art-").FullName;

    [Fact]
    public void APosterOfFourIsInReadingOrder()
    {
        using var poster = SKBitmap.Decode(ArtworkPainter.Poster([Solid(SKColors.Red), Solid(SKColors.Lime), Solid(SKColors.Blue), Solid(SKColors.White)]));

        Assert.Equal((1000, 1500), (poster.Width, poster.Height));
        AssertColour(SKColors.Red, poster.GetPixel(250, 375));
        AssertColour(SKColors.Lime, poster.GetPixel(750, 375));
        AssertColour(SKColors.Blue, poster.GetPixel(250, 1125));
        AssertColour(SKColors.White, poster.GetPixel(750, 1125));
    }

    [Fact]
    public void FewerThanFourPostersUseTheFirst()
    {
        using var poster = SKBitmap.Decode(ArtworkPainter.Poster([Solid(SKColors.Red), Solid(SKColors.Lime)]));

        AssertColour(SKColors.Red, poster.GetPixel(5, 5));
        AssertColour(SKColors.Red, poster.GetPixel(995, 1495));
    }

    [Fact]
    public void TheLogoFitsItsTextOnAClearBackground()
    {
        using var one = SKBitmap.Decode(ArtworkPainter.Logo(["Christmas"]));
        using var two = SKBitmap.Decode(ArtworkPainter.Logo(["Halloween", "Thanksgiving"]));

        Assert.True(one.Width > one.Height * 2);
        Assert.True(two.Height > one.Height);
        foreach (var logo in new[] { one, two })
        {
            Assert.Contains(logo.Pixels, p => p.Alpha == 255);
            // Nothing touches the edges, so no letter is cut off
            Assert.All(Enumerable.Range(0, logo.Height), y => Assert.Equal(0, logo.GetPixel(0, y).Alpha + logo.GetPixel(logo.Width - 1, y).Alpha));
            Assert.All(Enumerable.Range(0, logo.Width), x => Assert.Equal(0, logo.GetPixel(x, 0).Alpha + logo.GetPixel(x, logo.Height - 1).Alpha));
        }
    }

    [Fact]
    public void TheThumbIsADarkerBackdropWithTheLogo()
    {
        using var thumb = SKBitmap.Decode(ArtworkPainter.Thumb(Solid(SKColors.Red), ["Christmas"]));

        Assert.Equal((1280, 720), (thumb.Width, thumb.Height));
        Assert.InRange(thumb.GetPixel(5, 5).Red, 120, 160);
        Assert.Contains(thumb.Pixels, p => p.Red > 230 && p.Green > 230);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static void AssertColour(SKColor expected, SKColor actual)
    {
        Assert.InRange(actual.Red, expected.Red - 5, expected.Red + 5);
        Assert.InRange(actual.Green, expected.Green - 5, expected.Green + 5);
        Assert.InRange(actual.Blue, expected.Blue - 5, expected.Blue + 5);
    }

    private string Solid(SKColor colour)
    {
        using var bitmap = new SKBitmap(200, 300);
        bitmap.Erase(colour);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Join(_dir, Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }
}
