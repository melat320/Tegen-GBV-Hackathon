using Tegen.Core.Services;

namespace Tegen.Services;

public sealed class MauiFactoryResetPlatformActions : IFactoryResetPlatformActions
{
    private readonly IAppSettingsService _settingsService;
    private readonly IStealthCoordinator _stealthCoordinator;
    private readonly IAppSessionCoordinator _sessionCoordinator;

    public MauiFactoryResetPlatformActions(
        IAppSettingsService settingsService,
        IStealthCoordinator stealthCoordinator,
        IAppSessionCoordinator sessionCoordinator)
    {
        _settingsService = settingsService;
        _stealthCoordinator = stealthCoordinator;
        _sessionCoordinator = sessionCoordinator;
    }

    public async Task StopActiveRecordingAsync(CancellationToken cancellationToken = default)
    {
        _stealthCoordinator.IsCalculatorScreenActive = false;
        await _stealthCoordinator.DiscardRecordingIfActiveAsync().ConfigureAwait(false);
    }

    public async Task ClearPreferencesAndSecretsAsync(CancellationToken cancellationToken = default)
    {
        await _settingsService.ResetAllSettingsAsync().ConfigureAwait(false);
        _stealthCoordinator.RefreshPreferences();
    }

    public void NavigateToSetup()
    {
        MainThread.BeginInvokeOnMainThread(_sessionCoordinator.OpenSetup);
    }
}
