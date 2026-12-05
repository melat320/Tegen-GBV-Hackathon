using Tegen.Core.Models;
using Tegen.Core.Services;

namespace Tegen.Services;

/// <summary>
/// Coordinates calculator screen touch events with the multi-tap detector and background audio recorder.
/// Produces zero visual feedback on the calculator screen.
/// </summary>
public sealed class StealthCoordinator : IStealthCoordinator
{
    private readonly IAppSettingsService _settingsService;
    private readonly ICovertAudioRecorder _audioRecorder;
    private readonly StealthTapDetector _detector;
    private readonly SemaphoreSlim _toggleLock = new(1, 1);
    private readonly object _detectorLock = new();

    private StealthShortcutPreferences _preferences;

    public StealthCoordinator(IAppSettingsService settingsService, ICovertAudioRecorder audioRecorder)
    {
        _settingsService = settingsService;
        _audioRecorder = audioRecorder;
        _preferences = _settingsService.GetStealthPreferences();
        _detector = new StealthTapDetector(_preferences);

        _audioRecorder.RecordingStateChanged += (_, isRec) => RecordingStateChanged?.Invoke(this, isRec);
    }

    public bool IsCalculatorScreenActive { get; set; }
    public double DisplayAreaBottomPx { get; set; }
    public bool IsRecording => _audioRecorder.IsRecording;
    public bool IsVideoRecording => _audioRecorder.IsVideoRecording;

    public event EventHandler<bool>? RecordingStateChanged;
    public event EventHandler? PanicWipeTriggered;

    public void RefreshPreferences()
    {
        lock (_detectorLock)
        {
            _preferences = _settingsService.GetStealthPreferences();
            _detector.UpdatePreferences(_preferences);
        }
    }

    public void ResetTapDetector()
    {
        lock (_detectorLock)
        {
            _detector.Reset();
        }
    }

    public void OnScreenTap(float rawX, float rawY)
    {
        StealthTapAction action;
        lock (_detectorLock)
        {
            if (!IsCalculatorScreenActive || (!_preferences.IsEnabled && !_preferences.IsPanicTapEnabled))
                return;

            bool isInDisplayArea = DisplayAreaBottomPx <= 0 || rawY <= DisplayAreaBottomPx;
            long nowMs = Environment.TickCount64;
            action = _detector.EvaluateTap(nowMs, isInDisplayArea);
        }

        switch (action)
        {
            case StealthTapAction.PanicWipe:
                PanicWipeTriggered?.Invoke(this, EventArgs.Empty);
                break;
            case StealthTapAction.ToggleVoiceRecording:
                _ = ToggleRecordingSafeAsync();
                break;
        }
    }

    public void OnHardwareVolumeDown()
    {
        bool shouldToggle;
        lock (_detectorLock)
        {
            if (!_preferences.IsEnabled)
                return;

            shouldToggle = _detector.RegisterHardwareTap(Environment.TickCount64);
        }

        if (shouldToggle)
        {
            _ = ToggleRecordingSafeAsync();
        }
    }

    public async Task ToggleHardwareRecordingAsync()
    {
        bool enabled;
        lock (_detectorLock)
        {
            enabled = _preferences.IsEnabled;
        }

        if (enabled)
            await ToggleRecordingSafeAsync().ConfigureAwait(false);
    }

    public async Task<bool> StopRecordingIfActiveAsync()
    {
        await _toggleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_audioRecorder.IsRecording)
                return false;

            if (_audioRecorder.IsVideoRecording)
                await _audioRecorder.StopVideoRecordingAndEncryptAsync().ConfigureAwait(false);
            else
                await _audioRecorder.StopRecordingAndEncryptAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            _toggleLock.Release();
        }
    }

    public async Task DiscardRecordingIfActiveAsync()
    {
        await _toggleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_audioRecorder.IsRecording)
                await _audioRecorder.DiscardRecordingAsync().ConfigureAwait(false);
        }
        catch
        {
            // Swallow silently during duress wipe.
        }
        finally
        {
            _toggleLock.Release();
        }
    }

    private async Task ToggleRecordingSafeAsync()
    {
        if (!await _toggleLock.WaitAsync(0).ConfigureAwait(false))
            return;

        try
        {
            if (_audioRecorder.IsRecording)
            {
                if (_audioRecorder.IsVideoRecording)
                    await _audioRecorder.StopVideoRecordingAndEncryptAsync().ConfigureAwait(false);
                else
                    await _audioRecorder.StopRecordingAndEncryptAsync().ConfigureAwait(false);

                TriggerSubtleHapticIfEnabled();
            }
            else
            {
                StealthRecordingMode mode;
                lock (_detectorLock)
                {
                    mode = _preferences.RecordingMode;
                }

                bool started;
                if (mode == StealthRecordingMode.Video)
                {
                    bool hasPermissions = await _audioRecorder.HasVideoPermissionsAsync().ConfigureAwait(false);
                    if (!hasPermissions)
                    {
                        // Never surface a permission popup on the disguised calculator screen.
                        return;
                    }

                    started = await _audioRecorder.StartVideoRecordingAsync().ConfigureAwait(false);
                }
                else
                {
                    bool hasPermission = await _audioRecorder.HasMicrophonePermissionAsync().ConfigureAwait(false);
                    if (!hasPermission)
                    {
                        // Never surface a permission popup on the disguised calculator screen.
                        return;
                    }

                    started = await _audioRecorder.StartRecordingAsync().ConfigureAwait(false);
                }

                if (started)
                {
                    TriggerSubtleHapticIfEnabled();
                }
            }
        }
        catch
        {
            // Swallow silently to preserve calculator disguise in all situations.
        }
        finally
        {
            _toggleLock.Release();
        }
    }

    private void TriggerSubtleHapticIfEnabled()
    {
        if (!_preferences.SubtleHapticFeedback)
            return;

        try
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (HapticFeedback.Default.IsSupported)
                    HapticFeedback.Default.Perform(HapticFeedbackType.Click);
            });
        }
        catch
        {
            // Ignore haptic errors on devices without vibrator support.
        }
    }
}
