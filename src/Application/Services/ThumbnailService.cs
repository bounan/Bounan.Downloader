using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Bounan.Common;
using Bounan.Downloader.Application.Abstractions;
using Bounan.Downloader.Application.Extensions;
using Bounan.Downloader.Application.Options;
using Bounan.Downloader.Domain.Clients;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace Bounan.Downloader.Application.Services;

internal partial class ThumbnailService : IThumbnailService
{
    private readonly ThumbnailOptions thumbnailOptions;

    public ThumbnailService(
        ILogger<ThumbnailService> logger,
        IOptions<ThumbnailOptions> thumbnailOptions,
        IHttpClientFactory httpClientFactory,
        IShikimoriClient shikimoriClient)
    {
        Logger = logger;
        HttpClientFactory = httpClientFactory;
        ShikimoriClient = shikimoriClient;

        this.thumbnailOptions = thumbnailOptions.Value;
        ArgumentException.ThrowIfNullOrWhiteSpace(this.thumbnailOptions.BotId);
    }

    private ILogger<ThumbnailService> Logger { get; }

    private IHttpClientFactory HttpClientFactory { get; }

    private IShikimoriClient ShikimoriClient { get; }

    [SuppressMessage("ReSharper", "AccessToDisposedClosure", Justification = "Reviewed")]
    public async Task<Stream> GetThumbnailJpegStreamAsync(
        Uri originalThumbnailUrl,
        IVideoKey videoKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(originalThumbnailUrl);
        ArgumentNullException.ThrowIfNull(videoKey);

        using var original = await GetOriginalImageAsync(originalThumbnailUrl, cancellationToken);
        Log.GotOriginalImage(Logger, original.Width, original.Height);

        string animeName = await ShikimoriClient.GetTitleAsync(videoKey.MyAnimeListId, cancellationToken);
        string renamedDub = GetDubName(videoKey.Dub);
        Log.GotAnimeName(Logger, videoKey, animeName, renamedDub);

        using var thumbnail = CreateWatermark(animeName, renamedDub, videoKey.Episode, thumbnailOptions.BotId);
        Log.CreatedWatermark(Logger, thumbnail.Width, thumbnail.Height);

        // Composite at twice Telegram's thumbnail resolution to antialias the small lettering.
        const int width = 320;
        const int height = 180;
        using var image = new SKBitmap(width * 2, height * 2, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(image))
        {
            var destination = new SKRect(0, 0, image.Width, image.Height);
            var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(original, destination, sampling);
            canvas.DrawBitmap(thumbnail, destination, sampling);
        }

        Log.DrawnWatermark(Logger);

        var downsampling = new SKSamplingOptions(new SKCubicResampler(1, 0)); // Cubic B-spline
        using var reduced = image.Resize(new SKSizeI(width, height), downsampling);
        using var composed = SKImage.FromBitmap(reduced);
        using var encoded = composed.Encode(SKEncodedImageFormat.Jpeg, 95);
        var thumbnailStream = new MemoryStream();
        await encoded.AsStream().CopyToAsync(thumbnailStream, cancellationToken);
        thumbnailStream.Position = 0;
        Log.SavedThumbnail(Logger, thumbnailStream.Length);

        return thumbnailStream;
    }

    private static string GetDubName(string originalDub)
    {
        return originalDub.Replace(".sub", " Sub", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<SKBitmap> GetOriginalImageAsync(
        Uri originalThumbnailUrl,
        CancellationToken cancellationToken)
    {
        using var httpClient = HttpClientFactory.CreateClient();
        using var response = await httpClient.GetAsync(originalThumbnailUrl, cancellationToken);
        _ = response.EnsureSuccessStatusCode();

        await using var originalImageStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return SKBitmap.Decode(originalImageStream)
            ?? throw new InvalidDataException("The thumbnail response did not contain a supported image.");
    }

    [SuppressMessage("Reliability", "CA2000", Justification = "Ownership is transferred to the caller.")]
    private static SKBitmap CreateWatermark(string animeName, string dub, int episode, string botName)
    {
        var watermark = new SKBitmap(Geometry.TmbWidth, Geometry.TmbHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(watermark);
        canvas.Clear(SKColors.Transparent);

        DrawBotName(canvas, botName);
        DrawAnimeName(canvas, animeName);
        if (episode > 0)
        {
            DrawEpisode(canvas, episode);
        }

        if (!string.IsNullOrWhiteSpace(dub))
        {
            DrawDub(canvas, dub);
        }

        return watermark;
    }

    private static void DrawBotName(SKCanvas canvas, string botName)
    {
        canvas.FillPolygon(new SKColor(255, 255, 255, 230), Geometry.BotName.Polygon);
        using var typeface = GetTypeface("Roboto Light");
        canvas.ApplyScalingWaterMarkSimple(
            typeface,
            botName,
            SKColors.Black,
            Geometry.BotName.TextRectangle,
            90);
    }

    private static void DrawAnimeName(SKCanvas canvas, string animeName)
    {
        canvas.FillPolygon(new SKColor(255, 102, 102, 179), Geometry.AnimeName.SmallLeft.Polygon);
        canvas.FillPolygon(new SKColor(255, 102, 102, 230), Geometry.AnimeName.MediumLeft.Polygon);
        canvas.FillPolygon(new SKColor(255, 102, 102, 242), Geometry.AnimeName.Large.Polygon);
        canvas.FillPolygon(new SKColor(255, 102, 102, 230), Geometry.AnimeName.MediumRight.Polygon);
        canvas.FillPolygon(new SKColor(255, 102, 102, 179), Geometry.AnimeName.SmallRight.Polygon);
        using var typeface = GetTypeface("Roboto Medium");
        canvas.ApplyScalingWaterMarkWordWrap(
            typeface,
            animeName.ToUpper(CultureInfo.InvariantCulture),
            SKColors.White,
            Geometry.AnimeName.Large.TextRectangle,
            150);
    }

    private static void DrawEpisode(SKCanvas canvas, int episode)
    {
        canvas.FillPolygon(new SKColor(255, 255, 255, 230), Geometry.Episode.Polygon);
        using var typeface = GetTypeface("Roboto Medium");
        canvas.ApplyScalingWaterMarkSimple(
            typeface,
            $"ÑÅÐÈß {episode}",
            SKColors.Black,
            Geometry.Episode.TextRectangle,
            90);
    }

    private static void DrawDub(SKCanvas canvas, string dub)
    {
        canvas.FillPolygon(new SKColor(255, 255, 255, 230), Geometry.Dub.Polygon);
        using var typeface = GetTypeface("Roboto Medium");
        canvas.ApplyScalingWaterMarkWordWrap(
            typeface,
            dub,
            SKColors.Black,
            Geometry.Dub.TextRectangle,
            90);
    }

    private static SKTypeface GetTypeface(string familyName)
    {
        string fileName = familyName switch
        {
            "Roboto Light" => "Roboto-Light.ttf",
            "Roboto Medium" => "Roboto-Medium.ttf",
            _ => "Roboto-Regular.ttf",
        };

        string[] candidates =
        [
            Path.Combine("/usr/share/fonts/roboto", fileName),
            Path.Combine("/usr/share/fonts/TTF", fileName),
            Path.Combine("/usr/share/fonts/truetype/roboto", fileName),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), fileName),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts", fileName),
            Path.Combine("/usr/share/fonts/roboto", "Roboto-Regular.ttf"),
            Path.Combine("/usr/share/fonts/TTF", "Roboto-Regular.ttf"),
            Path.Combine("/usr/share/fonts/truetype/roboto", "Roboto-Regular.ttf"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "Roboto-Regular.ttf"),
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return SKTypeface.FromFile(candidate);
            }
        }

        return SKTypeface.FromFamilyName(familyName) ?? SKTypeface.Default;
    }
}
