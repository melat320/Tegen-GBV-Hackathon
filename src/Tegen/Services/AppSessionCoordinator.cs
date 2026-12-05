using Tegen.Core.Models;
using Tegen.Core.Security;
using Tegen.Core.Services;
using Tegen.Pages;

namespace Tegen.Services;

public sealed class AppSessionCoordinator : IAppSessionCoordinator
{
    private readonly IServiceProvider _services;
    private readonly IAppSettingsService _settingsService;
    private readonly IPlatformSecurityService _platformSecurity;
    private readonly IVaultStorageService _vaultStorage;
    private readonly IStealthCoordinator _stealthCoordinator;
    private readonly PinSecurityService _pinSecurity;
    private int _panicWipeInProgress;

    public AppSessionCoordinator(
        IServiceProvider services,
        IAppSettingsService settingsService,
        IPlatformSecurityService platformSecurity,
        IVaultStorageService vaultStorage,
        IStealthCoordinator stealthCoordinator,
        PinSecurityService pinSecurity)
    {
        _services = services;
        _settingsService = settingsService;
        _platformSecurity = platformSecurity;
        _vaultStorage = vaultStorage;
        _stealthCoordinator = stealthCoordinator;
        _pinSecurity = pinSecurity;

        _stealthCoordinator.PanicWipeTriggered += (_, _) => _ = ExecutePanicWipeAsync();
        StealthShortcutManager.VolumeDownTripleTapTriggered += (_, _) => _ = HandleVolumeDownTripleTapAsync();
        StealthShortcutManager.VolumeUpTripleTapTriggered += (_, _) => _ = _stealthCoordinator.ToggleHardwareRecordingAsync();
    }

    public bool IsSuppressingAutoLock { get; set; }
    public VaultType ActiveVault { get; private set; } = VaultType.None;

    public void OpenSetup()
    {
        ActiveVault = VaultType.None;
        _platformSecurity.SetScreenCaptureProtection(false);
        SetRootPage(_services.GetRequiredService<SetupPage>());
    }

    public void OpenCalculator()
    {
        ActiveVault = VaultType.None;
        _platformSecurity.SetScreenCaptureProtection(false);
        SetRootPage(_services.GetRequiredService<CalculatorPage>());
    }

    public void OpenVault(VaultType vault)
    {
        if (vault == VaultType.Real)
        {
            ActiveVault = VaultType.Real;
            _platformSecurity.SetScreenCaptureProtection(true);
            SetRootPage(_services.GetRequiredService<RealVaultPage>());
        }
        else if (vault == VaultType.Decoy)
        {
            ActiveVault = VaultType.Decoy;
            _platformSecurity.SetScreenCaptureProtection(false);
            SetRootPage(_services.GetRequiredService<DecoyVaultPage>());
        }
        else
        {
            OpenCalculator();
        }
    }

    public void HandleAppBackgrounded()
    {
        if (IsSuppressingAutoLock || ActiveVault == VaultType.None)
            return;

        StealthShortcutPreferences prefs = _settingsService.GetStealthPreferences();
        if (prefs.AutoLockOnBackground)
        {
            OpenCalculator();
        }
    }

    public async Task ExecutePanicWipeAsync()
    {
        if (Interlocked.CompareExchange(ref _panicWipeInProgress, 1, 0) != 0)
            return;

        try
        {
            _stealthCoordinator.IsCalculatorScreenActive = false;

            PinConfig? config = await _settingsService.GetPinConfigAsync().ConfigureAwait(false);
            if (config is not null && config.IsConfigured)
            {
                PinConfig decoyOnly = _pinSecurity.ClearRealAndPanicPinsForDuress(config);
                await _settingsService.SavePinConfigAsync(decoyOnly).ConfigureAwait(false);
            }

            var decoySafePrefs = new StealthShortcutPreferences
            {
                IsEnabled = false,
                IsPanicTapEnabled = false,
                AutoLockOnBackground = true
            };
            _settingsService.SaveStealthPreferences(decoySafePrefs);
            _settingsService.SaveTrustedContactConfig(new TrustedContactConfig());
            _stealthCoordinator.RefreshPreferences();

            // Transition immediately into Photo Locker on the UI thread with zero visual warning.
            MainThread.BeginInvokeOnMainThread(() => OpenVault(VaultType.Decoy));

            await _stealthCoordinator.DiscardRecordingIfActiveAsync().ConfigureAwait(false);
            await _vaultStorage.WipeRealVaultOnlyAsync().ConfigureAwait(false);
            CleanupTempAudioFiles();
        }
        catch
        {
            // Never surface alerts or errors during silent duress wipe.
            MainThread.BeginInvokeOnMainThread(() => OpenVault(VaultType.Decoy));
        }
        finally
        {
            Interlocked.Exchange(ref _panicWipeInProgress, 0);
        }
    }

    private async Task HandleVolumeDownTripleTapAsync()
    {
        try
        {
            TrustedContactConfig sosConfig = _settingsService.GetTrustedContactConfig();
            if (sosConfig.IsConfigured)
            {
                if (_stealthCoordinator.IsRecording)
                    await _stealthCoordinator.StopRecordingIfActiveAsync().ConfigureAwait(false);

                await StealthShortcutManager.TriggerSosAsync().ConfigureAwait(false);
                return;
            }

            await _stealthCoordinator.ToggleHardwareRecordingAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Tegen SOS] Volume shortcut handler error: {ex}");
        }
    }

    private static void CleanupTempAudioFiles()
    {
        try
        {
            string cacheDir = FileSystem.CacheDirectory;
            if (!Directory.Exists(cacheDir))
                return;

            foreach (string file in Directory.EnumerateFiles(cacheDir, "sc_tmp_*.m4a"))
            {
                VaultCryptoService.SecureDeleteFile(file);
            }

            foreach (string file in Directory.EnumerateFiles(cacheDir, "sc_vid_*.mp4"))
            {
                VaultCryptoService.SecureDeleteFile(file);
            }
        }
        catch
        {
        }
    }

    private static void SetRootPage(Page page)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            Window? window = Application.Current?.Windows.FirstOrDefault();
            if (window is not null)
                window.Page = page;
        });
    }
}
