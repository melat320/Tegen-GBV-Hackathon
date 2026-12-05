using Tegen.Core.Models;
using Tegen.Core.Services;

namespace Tegen.Services;

/// <summary>
/// Shared static bridge for hardware Volume Down 3x triggers (foreground and background)
/// and Zero-Trace SOS execution via Preferences + GPS + cloud gateway.
/// </summary>
public static class StealthShortcutManager
{
    private static readonly object DetectorLock = new();
    private static readonly VolumeTripleTapDetector VolumeDownDetector = new(
        VolumeTripleTapDetector.DefaultWindowMs,
        VolumeTripleTapDetector.DefaultCooldownMs);
    private static readonly VolumeTripleTapDetector VolumeUpDetector = new(
        VolumeTripleTapDetector.DefaultWindowMs,
        VolumeTripleTapDetector.DefaultCooldownMs);

    public static event EventHandler? VolumeDownTripleTapTriggered;
    public static event EventHandler? VolumeUpTripleTapTriggered;

    public static bool RegisterVolumeDownPress()
    {
        lock (DetectorLock)
        {
            return VolumeDownDetector.RegisterPress(Environment.TickCount64);
        }
    }

    public static void NotifyVolumeDownTripleTap()
    {
        VolumeDownTripleTapTriggered?.Invoke(null, EventArgs.Empty);
    }

    public static bool RegisterVolumeUpPress()
    {
        lock (DetectorLock)
        {
            return VolumeUpDetector.RegisterPress(Environment.TickCount64);
        }
    }

    public static void NotifyVolumeUpTripleTap()
    {
        VolumeUpTripleTapTriggered?.Invoke(null, EventArgs.Empty);
    }

    public static async Task<bool> TriggerSosAsync()
    {
        try
        {
            IServiceProvider? services = IPlatformApplication.Current?.Services;
            IAppSettingsService settingsService = services?.GetService<IAppSettingsService>()
                ?? new MauiAppSettingsService();

            TrustedContactConfig config = settingsService.GetTrustedContactConfig();
            if (!config.IsConfigured)
                return false;

            (double lat, double lon) = await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                PermissionStatus status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
                if (status != PermissionStatus.Granted)
                    return (0.0, 0.0);

                Location? location = await Geolocation.Default
                    .GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(8)));

                location ??= await Geolocation.Default.GetLastKnownLocationAsync();
                return location is not null
                    ? (location.Latitude, location.Longitude)
                    : (0.0, 0.0);
            }).ConfigureAwait(false);

            SosAlertService? sosService = services?.GetService<SosAlertService>();
            if (sosService is not null)
                return await sosService.SendAlertAsync(lat, lon, config).ConfigureAwait(false);

            using var fallbackClient = new HttpClient();
            var fallbackService = new SosAlertService(fallbackClient);
            return await fallbackService.SendAlertAsync(lat, lon, config).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Tegen SOS] TriggerSosAsync failed: {ex}");
            return false;
        }
    }
}
