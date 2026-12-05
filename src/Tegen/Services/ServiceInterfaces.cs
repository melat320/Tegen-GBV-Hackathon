using Tegen.Core.Models;
using Tegen.Core.Services;

namespace Tegen.Services;

public interface IAppSettingsService : IVaultKeyProvider
{
    Task<bool> IsSetupCompletedAsync();
    Task<PinConfig?> GetPinConfigAsync();
    Task SavePinConfigAsync(PinConfig config);

    StealthShortcutPreferences GetStealthPreferences();
    void SaveStealthPreferences(StealthShortcutPreferences preferences);

    TrustedContactConfig GetTrustedContactConfig();
    void SaveTrustedContactConfig(TrustedContactConfig config);

    Task ResetAllSettingsAsync();
}

public interface ICovertAudioRecorder
{
    bool IsRecording { get; }
    bool IsVideoRecording { get; }
    DateTimeOffset? CurrentRecordingStartedAtUtc { get; }
    event EventHandler<bool>? RecordingStateChanged;

    Task<bool> HasMicrophonePermissionAsync();
    Task<bool> RequestMicrophonePermissionAsync();
    Task<bool> HasVideoPermissionsAsync();
    Task<bool> RequestVideoPermissionsAsync();
    Task<bool> StartRecordingAsync();
    Task<bool> StartVideoRecordingAsync();
    Task<VoiceRecordingItem?> StopRecordingAndEncryptAsync();
    Task<VideoRecordingItem?> StopVideoRecordingAndEncryptAsync();
    Task DiscardRecordingAsync();
}

public interface IAudioPlayerService : IDisposable
{
    bool IsPlaying { get; }
    TimeSpan Position { get; }
    TimeSpan Duration { get; }

    event EventHandler? PlaybackCompleted;
    event EventHandler<bool>? PlaybackStateChanged;

    Task LoadAndPlayAsync(byte[] audioBytes, string fileExtension = ".m4a");
    void Pause();
    void Resume();
    void SeekTo(TimeSpan position);
    void StopAndCleanup();
}

public interface IStealthCoordinator
{
    bool IsCalculatorScreenActive { get; set; }
    double DisplayAreaBottomPx { get; set; }
    bool IsRecording { get; }
    bool IsVideoRecording { get; }

    event EventHandler<bool>? RecordingStateChanged;
    event EventHandler? PanicWipeTriggered;

    void RefreshPreferences();
    void ResetTapDetector();
    void OnScreenTap(float rawX, float rawY);
    void OnHardwareVolumeDown();
    Task ToggleHardwareRecordingAsync();
    Task<bool> StopRecordingIfActiveAsync();
    Task DiscardRecordingIfActiveAsync();
}

public interface IPlatformSecurityService
{
    void SetScreenCaptureProtection(bool protectedMode);
}

public interface IAppSessionCoordinator
{
    bool IsSuppressingAutoLock { get; set; }
    VaultType ActiveVault { get; }

    void OpenSetup();
    void OpenCalculator();
    void OpenVault(VaultType vault);
    void HandleAppBackgrounded();
    Task ExecutePanicWipeAsync();
}
