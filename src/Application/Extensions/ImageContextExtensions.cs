using System.Globalization;
using SkiaSharp;

namespace Bounan.Downloader.Application.Extensions;

internal static class ImageContextExtensions
{
    public static void FillPolygon(this SKCanvas canvas, SKColor color, IReadOnlyList<SKPoint> points)
    {
        using var pathBuilder = new SKPathBuilder();
        pathBuilder.AddPoly(points.ToArray(), close: true);
        using var path = pathBuilder.Detach();

        using var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
        };

        canvas.DrawPath(path, paint);
    }

    public static void ApplyScalingWaterMarkSimple(
        this SKCanvas canvas,
        SKTypeface typeface,
        string text,
        SKColor color,
        SKRect layoutArea,
        float fontSize)
    {
        using var font = CreateFont(typeface, fontSize);
        font.MeasureText(text, out var bounds);
        float scale = Math.Min(layoutArea.Width / bounds.Width, layoutArea.Height / bounds.Height);
        scale = Math.Min(scale, 1);

        font.Size *= scale;
        DrawCenteredText(canvas, font, [text], color, layoutArea);
    }

    public static void ApplyScalingWaterMarkWordWrap(
        this SKCanvas canvas,
        SKTypeface typeface,
        string text,
        SKColor color,
        SKRect layoutArea,
        float fontSize)
    {
        using var font = CreateFont(typeface, fontSize);

        // Use the same ten-percent steps as the reference layout when reflowing text.
        string[] lines;
        do
        {
            font.Size = Math.Max(1, font.Size - (fontSize / 10));
            lines = WrapText(font, text, layoutArea.Width);
            font.MeasureText(lines[0], out var first);
            font.MeasureText(lines[^1], out var last);
            float height = ((lines.Length - 1) * font.Size) + last.Bottom - first.Top;
            if (height <= layoutArea.Height && lines.All(line => font.MeasureText(line) <= layoutArea.Width))
            {
                break;
            }
        }
        while (font.Size > 1);

        DrawCenteredText(canvas, font, lines, color, layoutArea);
    }

    private static SKFont CreateFont(SKTypeface typeface, float size)
    {
        return new SKFont(typeface, size)
        {
            LinearMetrics = true,
            Subpixel = true,
            Hinting = SKFontHinting.None,
        };
    }

    private static void DrawCenteredText(
        SKCanvas canvas,
        SKFont font,
        string[] lines,
        SKColor color,
        SKRect layoutArea)
    {
        var metrics = font.Metrics;
        float baselineSpan = (lines.Length - 1) * font.Size;
        float firstBaseline = layoutArea.MidY - ((baselineSpan + metrics.Ascent + metrics.Descent) / 2);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        for (int i = 0; i < lines.Length; i++)
        {
            canvas.DrawText(lines[i], layoutArea.MidX, firstBaseline + (i * font.Size), SKTextAlign.Center, font, paint);
        }
    }

    private static string[] WrapText(SKFont font, string text, float maxWidth)
    {
        var lines = new List<string>();
        string line = string.Empty;
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = line.Length == 0 ? word : $"{line} {word}";
            if (font.MeasureText(candidate) <= maxWidth)
            {
                line = candidate;
                continue;
            }

            if (line.Length > 0)
            {
                lines.Add(line);
            }

            line = word;
            if (font.MeasureText(word) > maxWidth)
            {
                line = string.Empty;
                var elements = StringInfo.GetTextElementEnumerator(word);
                while (elements.MoveNext())
                {
                    string element = elements.GetTextElement();
                    if (line.Length > 0 && font.MeasureText(line + element) > maxWidth)
                    {
                        lines.Add(line);
                        line = string.Empty;
                    }

                    line += element;
                }
            }
        }

        lines.Add(line);
        return lines.ToArray();
    }
}
