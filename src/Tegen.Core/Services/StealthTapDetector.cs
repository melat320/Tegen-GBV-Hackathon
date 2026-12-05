using Tegen.Core.Models;

namespace Tegen.Core.Services;

public enum StealthTapAction
{
    None = 0,
    ToggleVoiceRecording = 1,
    PanicWipe = 2
}

/// <summary>
/// Deterministic multi-tap detector for covert voice recording activation and optional duress panic wipe.
/// Supports configurable tap counts, speed windows, screen zones, and post-trigger cooldown.
/// </summary>
public sealed class StealthTapDetector
{
    public const int HardwareVolumeTapCount = 3;
    public const int MinHardwareInterTapGapMs = 600;

    private StealthShortcutPreferences _preferences;
    private int _consecutiveTaps;
    private long _lastTapTimestampMs = long.MinValue;
    private long _cooldownUntilMs = long.MinValue;
    private int _panicConsecutiveTaps;
    private long _panicLastTapTimestampMs = long.MinValue;
    private int _hardwareConsecutiveTaps;
    private long _hardwareLastTapTimestampMs = long.MinValue;
    private long _hardwareCooldownUntilMs = long.MinValue;

    public StealthTapDetector(StealthShortcutPreferences? preferences = null)
    {
        _preferences = CloneAndNormalize(preferences ?? new StealthShortcutPreferences());
    }

    public int CurrentTapCount => _consecutiveTaps;
    public int CurrentPanicTapCount => _panicConsecutiveTaps;
    public int CurrentHardwareTapCount => _hardwareConsecutiveTaps;

    public StealthShortcutPreferences CurrentPreferences => CloneAndNormalize(_preferences);

    public void UpdatePreferences(StealthShortcutPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        _preferences = CloneAndNormalize(preferences);
        Reset();
    }

    public void Reset()
    {
        _consecutiveTaps = 0;
        _lastTapTimestampMs = long.MinValue;
        _cooldownUntilMs = long.MinValue;
        _panicConsecutiveTaps = 0;
        _panicLastTapTimestampMs = long.MinValue;
        _hardwareConsecutiveTaps = 0;
        _hardwareLastTapTimestampMs = long.MinValue;
        _hardwareCooldownUntilMs = long.MinValue;
    }

    /// <summary>
    /// Evaluates a global hardware Volume Down press at <paramref name="timestampMs"/> and returns true on 3 rapid taps.
    /// Independent of screen-tap count, screen zone, and calculator visibility.
    /// </summary>
    public bool RegisterHardwareTap(long timestampMs)
    {
        if (!_preferences.IsEnabled)
        {
            _hardwareConsecutiveTaps = 0;
            _hardwareLastTapTimestampMs = long.MinValue;
            _hardwareCooldownUntilMs = long.MinValue;
            return false;
        }

        if (_hardwareCooldownUntilMs != long.MinValue && timestampMs < _hardwareCooldownUntilMs)
            return false;

        if (_hardwareConsecutiveTaps == 0 || _hardwareLastTapTimestampMs == long.MinValue)
        {
            _hardwareConsecutiveTaps = 1;
            _hardwareLastTapTimestampMs = timestampMs;
            return false;
        }

        long gapLimit = Math.Max(_preferences.MaxInterTapGapMs, MinHardwareInterTapGapMs);
        long delta = Math.Max(0, timestampMs - _hardwareLastTapTimestampMs);
        if (delta > gapLimit)
        {
            _hardwareConsecutiveTaps = 1;
            _hardwareLastTapTimestampMs = timestampMs;
            return false;
        }

        _hardwareConsecutiveTaps++;
        _hardwareLastTapTimestampMs = timestampMs;

        if (_hardwareConsecutiveTaps >= HardwareVolumeTapCount)
        {
            _hardwareConsecutiveTaps = 0;
            _hardwareLastTapTimestampMs = long.MinValue;
            _hardwareCooldownUntilMs = timestampMs + _preferences.PostTriggerCooldownMs;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Evaluates a touch event at <paramref name="timestampMs"/> and returns true when the covert voice recording tap sequence completes.
    /// </summary>
    public bool RegisterTap(long timestampMs, bool isInDisplayArea) =>
        EvaluateTap(timestampMs, isInDisplayArea) == StealthTapAction.ToggleVoiceRecording;

    /// <summary>
    /// Evaluates a touch event at <paramref name="timestampMs"/> against both the panic tap sequence and the voice recording tap sequence.
    /// </summary>
    public StealthTapAction EvaluateTap(long timestampMs, bool isInDisplayArea)
    {
        if (EvaluatePanicTap(timestampMs))
        {
            Reset();
            return StealthTapAction.PanicWipe;
        }

        return EvaluateVoiceTap(timestampMs, isInDisplayArea)
            ? StealthTapAction.ToggleVoiceRecording
            : StealthTapAction.None;
    }

    private bool EvaluatePanicTap(long timestampMs)
    {
        if (!_preferences.IsPanicTapEnabled)
        {
            _panicConsecutiveTaps = 0;
            _panicLastTapTimestampMs = long.MinValue;
            return false;
        }

        if (_panicConsecutiveTaps == 0 || _panicLastTapTimestampMs == long.MinValue)
        {
            _panicConsecutiveTaps = 1;
            _panicLastTapTimestampMs = timestampMs;
            return false;
        }

        long delta = Math.Max(0, timestampMs - _panicLastTapTimestampMs);
        if (delta > _preferences.MaxInterTapGapMs)
        {
            _panicConsecutiveTaps = 1;
            _panicLastTapTimestampMs = timestampMs;
            return false;
        }

        _panicConsecutiveTaps++;
        _panicLastTapTimestampMs = timestampMs;
        return _panicConsecutiveTaps >= _preferences.PanicTapCount;
    }

    private bool EvaluateVoiceTap(long timestampMs, bool isInDisplayArea)
    {
        if (!_preferences.IsEnabled)
        {
            _consecutiveTaps = 0;
            _lastTapTimestampMs = long.MinValue;
            _cooldownUntilMs = long.MinValue;
            return false;
        }

        if (_preferences.TriggerZone == StealthTriggerZone.DisplayAreaOnly && !isInDisplayArea)
        {
            _consecutiveTaps = 0;
            _lastTapTimestampMs = long.MinValue;
            return false;
        }

        if (_cooldownUntilMs != long.MinValue && timestampMs < _cooldownUntilMs)
            return false;

        if (_consecutiveTaps == 0 || _lastTapTimestampMs == long.MinValue)
        {
            _consecutiveTaps = 1;
            _lastTapTimestampMs = timestampMs;
            return false;
        }

        long delta = timestampMs - _lastTapTimestampMs;
        if (delta < 0)
            delta = 0;

        if (delta > _preferences.MaxInterTapGapMs)
        {
            _consecutiveTaps = 1;
            _lastTapTimestampMs = timestampMs;
            return false;
        }

        _consecutiveTaps++;
        _lastTapTimestampMs = timestampMs;

        if (_consecutiveTaps >= _preferences.TapCount)
        {
            _consecutiveTaps = 0;
            _lastTapTimestampMs = long.MinValue;
            _cooldownUntilMs = timestampMs + _preferences.PostTriggerCooldownMs;
            return true;
        }

        return false;
    }

    private static StealthShortcutPreferences CloneAndNormalize(StealthShortcutPreferences source)
    {
        var copy = new StealthShortcutPreferences
        {
            IsEnabled = source.IsEnabled,
            TapCount = source.TapCount,
            IsPanicTapEnabled = source.IsPanicTapEnabled,
            PanicTapCount = source.PanicTapCount,
            TriggerZone = source.TriggerZone,
            RecordingMode = source.RecordingMode,
            MaxInterTapGapMs = source.MaxInterTapGapMs,
            PostTriggerCooldownMs = source.PostTriggerCooldownMs,
            SubtleHapticFeedback = source.SubtleHapticFeedback,
            AutoLockOnBackground = source.AutoLockOnBackground
        };
        copy.Normalize();
        return copy;
    }
}
