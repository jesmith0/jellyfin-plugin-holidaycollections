using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace Jellyfin.Plugin.HolidayCollections.Sync;

/// <summary>
/// Draws the "Seasonal" collection's logo, and its poster and thumb from its movies' images.
/// </summary>
internal static class ArtworkPainter
{
    private const float NameSize = 210;
    private const float SmallSize = 88;

    private static readonly SKColor _cream = new(0xf6, 0xf3, 0xec);
    private static readonly SKSamplingOptions _smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    // Whether the whole image decodes: a cut-off file can still have a good header.
    public static bool CanRead(string path)
    {
        using var data = SKData.CreateCopy(File.ReadAllBytes(path));
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return false;
        }

        using var bitmap = new SKBitmap(codec.Info);
        return codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success;
    }

    // "Seasonal" above the holidays' names, one to a line, on a clear background.
    public static byte[] Logo(IReadOnlyList<string> holidays)
    {
        using var logo = DrawLogo(holidays);
        return Encode(logo, SKEncodedImageFormat.Png);
    }

    // Four posters, in reading order. With fewer, the first alone.
    public static byte[] Poster(IReadOnlyList<string> posters)
    {
        using var bitmap = new SKBitmap(1000, 1500);
        using var canvas = new SKCanvas(bitmap);
        var perRow = posters.Count < 4 ? 1 : 2;
        var (width, height) = ((float)bitmap.Width / perRow, (float)bitmap.Height / perRow);
        for (var row = 0; row < perRow; row++)
        {
            for (var column = 0; column < perRow; column++)
            {
                DrawToFill(canvas, posters[(row * perRow) + column], SKRect.Create(column * width, row * height, width, height));
            }
        }

        return Encode(bitmap, SKEncodedImageFormat.Jpeg);
    }

    // A movie's backdrop, darkened, with the logo on it.
    public static byte[] Thumb(string backdrop, IReadOnlyList<string> holidays)
    {
        using var bitmap = new SKBitmap(1280, 720);
        using var canvas = new SKCanvas(bitmap);
        DrawToFill(canvas, backdrop, SKRect.Create(bitmap.Width, bitmap.Height));
        canvas.DrawColor(SKColors.Black.WithAlpha(0x73), SKBlendMode.SrcOver);

        using var logo = DrawLogo(holidays);
        using var image = SKImage.FromBitmap(logo);
        var scale = Math.Min(760f / logo.Width, 480f / logo.Height);
        var (width, height) = (logo.Width * scale, logo.Height * scale);
        canvas.DrawImage(image, SKRect.Create((bitmap.Width - width) / 2, (bitmap.Height - height) / 2, width, height), _smooth);
        return Encode(bitmap, SKEncodedImageFormat.Jpeg);
    }

    private static SKBitmap DrawLogo(IReadOnlyList<string> holidays)
    {
        using var bold = LoadFont("archivo-condensed-800.ttf");
        using var medium = LoadFont("archivo-semicondensed-600.ttf");
        using var nameFont = new SKFont(bold, NameSize);
        using var smallFont = new SKFont(medium, SmallSize);
        using var paint = new SKPaint { Color = _cream, IsAntialias = true };

        // Each holiday but the last is followed by "&", as in the collection's name
        var names = holidays.Select((h, i) => h.ToUpper(CultureInfo.InvariantCulture) + (i < holidays.Count - 1 ? " &" : string.Empty)).ToList();
        const string Small = "Seasonal";
        var width = names.Select(n => WidthOf(n, nameFont)).Append(smallFont.MeasureText(Small)).Max();
        const float LineHeight = NameSize * 0.86f;

        var bitmap = new SKBitmap((int)Math.Ceiling(width) + 8, (int)Math.Ceiling(SmallSize + (LineHeight * names.Count)) + 8);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawText(Small, (bitmap.Width - smallFont.MeasureText(Small)) / 2, SmallSize * 0.8f, SKTextAlign.Left, smallFont, paint);
        for (var i = 0; i < names.Count; i++)
        {
            var x = (bitmap.Width - WidthOf(names[i], nameFont)) / 2;
            foreach (var letter in names[i].Select(c => c.ToString()))
            {
                canvas.DrawText(letter, x, SmallSize + (LineHeight * (i + 1)), SKTextAlign.Left, nameFont, paint);
                x += nameFont.MeasureText(letter) + Spacing(nameFont);
            }
        }

        return bitmap;
    }

    private static float WidthOf(string text, SKFont font) =>
        text.Sum(c => font.MeasureText(c.ToString()) + Spacing(font)) - Spacing(font);

    private static float Spacing(SKFont font) => font.Size * 0.03f;

    // Scales an image to cover the area, cropping what sticks out.
    private static void DrawToFill(SKCanvas canvas, string path, SKRect area)
    {
        using var image = SKImage.FromEncodedData(path) ?? throw new InvalidDataException($"{path} isn't an image");
        var scale = Math.Max(area.Width / image.Width, area.Height / image.Height);
        var (width, height) = (area.Width / scale, area.Height / scale);
        canvas.DrawImage(image, SKRect.Create((image.Width - width) / 2, (image.Height - height) / 2, width, height), area, _smooth);
    }

    private static SKTypeface LoadFont(string name)
    {
        using var stream = typeof(ArtworkPainter).Assembly.GetManifestResourceStream("Fonts/" + name)
            ?? throw new InvalidOperationException($"The font {name} is missing");
        return SKTypeface.FromStream(stream);
    }

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }
}
