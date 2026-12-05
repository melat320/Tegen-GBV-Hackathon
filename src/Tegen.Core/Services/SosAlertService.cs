using System.Net.Http.Json;
using System.Text.Json;
using Tegen.Core.Models;

namespace Tegen.Core.Services;

/// <summary>
/// Sends covert SOS alerts (phoneNumber, customMessage, latitude, longitude) to a cloud SMS gateway.
/// </summary>
public sealed class SosAlertService
{
    // Replace with your production/hackathon SMS gateway endpoint URL if needed.
    public const string DefaultGatewayUrl = "https://tegen.free.beeceptor.com";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HttpClient _httpClient;
    private readonly string _gatewayUrl;

    public SosAlertService(HttpClient httpClient, string gatewayUrl = DefaultGatewayUrl)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        if (string.IsNullOrWhiteSpace(gatewayUrl))
            throw new ArgumentException("Gateway URL is required.", nameof(gatewayUrl));

        _gatewayUrl = gatewayUrl;
    }

    public async Task<bool> SendAlertAsync(
        double lat,
        double lon,
        TrustedContactConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(config.PhoneNumber))
            throw new ArgumentException("Trusted contact phone number is required.", nameof(config));

        var payload = new SosAlertPayload(
            config.PhoneNumber.Trim(),
            string.IsNullOrWhiteSpace(config.CustomMessage)
                ? TrustedContactConfig.DefaultCustomMessage
                : config.CustomMessage.Trim(),
            lat,
            lon);

        try
        {
            using HttpResponseMessage response = await _httpClient
                .PostAsJsonAsync(_gatewayUrl, payload, JsonOptions, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[Tegen SOS] HTTP POST to {_gatewayUrl} returned status {(int)response.StatusCode} ({response.ReasonPhrase}).");
            }

            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"[Tegen SOS] Network error sending SOS alert to {_gatewayUrl}: {ex}");
            return false;
        }
    }

    private sealed record SosAlertPayload(
        string PhoneNumber,
        string CustomMessage,
        double Latitude,
        double Longitude);
}
