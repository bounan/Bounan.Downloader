using System.Diagnostics.CodeAnalysis;
using System.Net;
using Bounan.Common;
using Bounan.Downloader.Application.Options;
using Bounan.Downloader.Application.Services;
using Bounan.Downloader.Domain.Clients;
using Bounan.Downloader.Domain.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Moq.Protected;
using NUnit.Framework;
using SkiaSharp;

namespace Bounan.Downloader.Application.Tests;

[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Not required for tests")]
internal sealed class ThumbnailServiceTests
{
    [SetUp]
    public void Setup()
    {
        // Create output directory if it doesn't exist
        Directory.CreateDirectory("../../../Out");
    }

    [Test]
    public async Task GetThumbnailPngStreamAsync_OriginalThumbnailUrlIsNull_ThrowsArgumentNullException()
    {
        // Arrange
        var thumbnailService = new ThumbnailService(
            NullLogger<ThumbnailService>.Instance,
            Microsoft.Extensions.Options.Options.Create(new ThumbnailOptions { BotId = "@" }),
            Mock.Of<IHttpClientFactory>(),
            Mock.Of<IShikimoriClient>());

        // Act
        async Task Act() =>
            await thumbnailService.GetThumbnailJpegStreamAsync(null!, Mock.Of<IVideoKey>(), CancellationToken.None);

        // Assert
        await Assert.ThrowsAsync<ArgumentNullException>(Act, "Value cannot be null. (Parameter 'originalThumbnailUrl')");
    }

    [Test]
    public async Task GetThumbnailPngStreamAsync_VideoKeyIsNull_ThrowsArgumentNullException()
    {
        // Arrange
        var thumbnailService = new ThumbnailService(
            NullLogger<ThumbnailService>.Instance,
            Microsoft.Extensions.Options.Options.Create(new ThumbnailOptions { BotId = "@" }),
            Mock.Of<IHttpClientFactory>(),
            Mock.Of<IShikimoriClient>());

        // Act
        async Task Act() =>
            await thumbnailService.GetThumbnailJpegStreamAsync(
                new Uri("https://example.com"),
                null!,
                CancellationToken.None);

        // Assert
        await Assert.ThrowsAsync<ArgumentNullException>(Act, "Value cannot be null. (Parameter 'videoKey')");
    }

    [TestCase(
        1,
        "Непризнанный школой владыка демонов! Сильнейший владыка демонов в истории поступает в академию, переродившись своим потомком",
        "Lover's Choice",
        100000)]
    [TestCase(2, "The Eminence in Shadow", "Crunopyshall.Subtitles", 12)]
    public async Task GetThumbnailPngStreamAsync_ApplyWatermarkIsTrue_ReturnsImageStream(
        int testId,
        string animeName,
        string dub,
        int episode)
    {
        // Arrange
        byte[] baseImageBytes = await File.ReadAllBytesAsync("Assets/thumbnail.jpg");

        var httpMessageHandlerMock = new Mock<HttpMessageHandler>();
        httpMessageHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(
                new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.OK,
                    Content = new ByteArrayContent(baseImageBytes),
                });

        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory
            .Setup(x => x.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(httpMessageHandlerMock.Object));

        var shikimoriClient = new Mock<IShikimoriClient>();
        shikimoriClient
            .Setup(x => x.GetTitleAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(animeName);

        var thumbnailService = new ThumbnailService(
            NullLogger<ThumbnailService>.Instance,
            Microsoft.Extensions.Options.Options.Create(new ThumbnailOptions { BotId = "@aaaaaa_aaaaa_bot" }),
            httpClientFactory.Object,
            shikimoriClient.Object);

        // Act
        await using var stream = await thumbnailService.GetThumbnailJpegStreamAsync(
            new Uri("https://example.com"),
            new VideoKey(0, dub, episode),
            CancellationToken.None);

        // Assert
        using var image = SKBitmap.Decode(stream);
        Assert.That(image, Is.Not.Null);
        using (var encoded = SKImage.FromBitmap(image).Encode(SKEncodedImageFormat.Png, 100))
        using (var output = File.Create($"../../../Out/output{testId}.png"))
        {
            encoded.SaveTo(output);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(image.Width, Is.EqualTo(320));
            Assert.That(image.Height, Is.EqualTo(180));
            Assert.That(CountDarkPixels(image, new SKRect(180, 10, 320, 55)), Is.GreaterThan(10));
            Assert.That(CountDarkPixels(image, new SKRect(20, 150, 125, 180)), Is.GreaterThan(10));
        }

        using var load = SKBitmap.Decode($"Assets/sample{testId}.jpg");
        Assert.That(load, Is.Not.Null);
        double mse = ComputeMse(image, load);

        Assert.That(mse, Is.LessThan(1), "Thumbnail differs from the reference");
    }

    private static double ComputeMse(SKBitmap a, SKBitmap b)
    {
        Guard.Ensure(a.Width == b.Width && a.Height == b.Height, "Images must be the same size");

        // sum squared error over all channels
        double totalError = 0;
        for (int y = 0; y < a.Height; y++)
        {
            for (int x = 0; x < a.Width; x++)
            {
                var p = a.GetPixel(x, y);
                var q = b.GetPixel(x, y);
                totalError += Square(p.Red - q.Red);
                totalError += Square(p.Green - q.Green);
                totalError += Square(p.Blue - q.Blue);
            }
        }

        // average per-channel
        double msePerChannel = totalError / (a.Width * a.Height * 3);
        return msePerChannel;
    }

    private static double Square(double v)
    {
        return v * v;
    }

    private static int CountDarkPixels(SKBitmap image, SKRect area)
    {
        int count = 0;
        for (int y = (int)area.Top; y < area.Bottom; y++)
        {
            for (int x = (int)area.Left; x < area.Right; x++)
            {
                var pixel = image.GetPixel(x, y);
                if (pixel.Red < 80 && pixel.Green < 80 && pixel.Blue < 80)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
