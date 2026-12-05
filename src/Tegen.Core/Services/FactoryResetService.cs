namespace Tegen.Core.Services;

/// <summary>
/// Platform bridge for clearing app preferences/secrets, stopping active covert capture, and routing to SetupPage.
/// </summary>
public interface IFactoryResetPlatformActions
{
    Task StopActiveRecordingAsync(CancellationToken cancellationToken = default);
    Task ClearPreferencesAndSecretsAsync(CancellationToken cancellationToken = default);
    void NavigateToSetup();
}

/// <summary>
/// Performs a full factory reset of all encrypted vault directories (real/ and decoy/),
/// persisted preferences/secrets, and navigation back to initial setup.
/// </summary>
public sealed class FactoryResetService
{
    private readonly IVaultStorageService _vaultStorage;
    private readonly IFactoryResetPlatformActions _platformActions;

    public FactoryResetService(
        IVaultStorageService vaultStorage,
        IFactoryResetPlatformActions platformActions)
    {
        _vaultStorage = vaultStorage ?? throw new ArgumentNullException(nameof(vaultStorage));
        _platformActions = platformActions ?? throw new ArgumentNullException(nameof(platformActions));
    }

    public async Task PerformFullResetAsync(CancellationToken cancellationToken = default)
    {
        await _platformActions.StopActiveRecordingAsync(cancellationToken).ConfigureAwait(false);
        await _vaultStorage.ClearAllVaultDataAsync(cancellationToken).ConfigureAwait(false);
        await _platformActions.ClearPreferencesAndSecretsAsync(cancellationToken).ConfigureAwait(false);
        _platformActions.NavigateToSetup();
    }
}
