using System.Net;
using System.Text.Json;
using Tegen.Core.Models;
using Tegen.Core.Services;

namespace Tegen.Tests;

public sealed class SosAlertServiceTests
{
    [Fact]
    public async Task SendAlertAsync_PostsExpectedJsonPayloadWithLocation()
    {
        var handler = new RecordingHttpMessageHandler(HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler);
        var service = new SosAlertService(httpClient, "https://gateway.example.test/sos");

        var config = new TrustedContactConfig
        {
            IsEnabled = true,
            PhoneNumber = " +251911223344 ",
            CustomMessage = " Need help immediately "
        };

        bool sent = await service.SendAlertAsync(9.0320, 38.7469, config);

        Assert.True(sent);
        Assert.NotNull(handler.LastRequest);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("https://gateway.example.test/sos", handler.LastRequest.RequestUri?.ToString());
        Assert.NotNull(handler.LastBody);

        using JsonDocument doc = JsonDocument.Parse(handler.LastBody!);
        JsonElement root = doc.RootElement;

        Assert.Equal("+251911223344", root.GetProperty("phoneNumber").GetString());
        Assert.Equal("Need help immediately", root.GetProperty("customMessage").GetString());
        Assert.Equal(9.0320, root.GetProperty("latitude").GetDouble(), precision: 4);
        Assert.Equal(38.7469, root.GetProperty("longitude").GetDouble(), precision: 4);
    }

    [Fact]
    public async Task SendAlertAsync_ReturnsFalseOnServerErrorAndRejectsEmptyPhoneNumber()
    {
        var handler = new RecordingHttpMessageHandler(HttpStatusCode.InternalServerError);
        using var httpClient = new HttpClient(handler);
        var service = new SosAlertService(httpClient);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SendAlertAsync(0, 0, new TrustedContactConfig { PhoneNumber = "   " }));

        bool result = await service.SendAlertAsync(8.9806, 38.7578, new TrustedContactConfig
        {
            IsEnabled = true,
            PhoneNumber = "0911000000",
            CustomMessage = string.Empty
        });

        Assert.False(result);
        using JsonDocument doc = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal(TrustedContactConfig.DefaultCustomMessage, doc.RootElement.GetProperty("customMessage").GetString());
    }

    [Fact]
    public async Task SendAlertAsync_UsesBeeceptorDefaultUrlAndReturnsFalseOnNetworkException()
    {
        Assert.Equal("https://tegen.free.beeceptor.com", SosAlertService.DefaultGatewayUrl);

        var throwingHandler = new ThrowingHttpMessageHandler();
        using var httpClient = new HttpClient(throwingHandler);
        var service = new SosAlertService(httpClient);

        bool sent = await service.SendAlertAsync(9.0, 38.7, new TrustedContactConfig
        {
            IsEnabled = true,
            PhoneNumber = "0911223344",
            CustomMessage = "SOS"
        });

        Assert.False(sent);
    }

    private sealed class ThrowingHttpMessageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new HttpRequestException("Simulated offline network error");
    }

    private sealed class RecordingHttpMessageHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(statusCode);
        }
    }
}
