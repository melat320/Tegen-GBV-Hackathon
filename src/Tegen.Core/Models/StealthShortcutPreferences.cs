namespace Tegen.Core.Models;

/// <summary>
/// Defines where screen taps are counted for the covert voice recording shortcut.
/// </summary>
public enum StealthTriggerZone
{
    AnywhereOnScreen = 0,
    DisplayAreaOnly = 1
}

/// <summary>
/// Selects whether the covert recording shortcut captures Audio-only or Video + Audio.
/// </summary>
public enum StealthRecordingMode
{
    Audio = 0,
    Video = 1
}

/// <summary>
/// User-configurable preferences for the covert voice recording gesture and vault lock behavior.
/// </summary>
public sealed class StealthShortcutPreferences
{
    public const int MinPanicTapCount = 8;
    public const int MaxPanicTapCount = 15;
    public const int DefaultPanicTapCount = 10;

    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Number of consecutive taps required to toggle recording (default: 3).
    /// </summary>
    public int TapCount { get; set; } = 3;

    /// <summary>
    /// Enables rapid multi-tap duress panic wipe from the Calculator screen (disabled by default).
    /// </summary>
    public bool IsPanicTapEnabled { get; set; } = false;

    /// <summary>
    /// Number of consecutive rapid taps required to trigger a silent Panic Wipe (minimum 8, default 10).
    /// </summary>
    public int PanicTapCount { get; set; } = DefaultPanicTapCount;

    /// <summary>
    /// Screen region that accepts shortcut taps.
    /// </summary>
    public StealthTriggerZone TriggerZone { get; set; } = StealthTriggerZone.AnywhereOnScreen;

    /// <summary>
    /// Selects whether the covert recording shortcut captures Audio-only or Video + Audio.
    /// </summary>
    public StealthRecordingMode RecordingMode { get; set; } = StealthRecordingMode.Audio;

    /// <summary>
    /// Maximum allowed gap in milliseconds between consecutive taps.
    /// </summary>
    public int MaxInterTapGapMs { get; set; } = 450;

    /// <summary>
    /// Cooldown in milliseconds after a trigger fires so accidental extra taps do not immediately re-trigger.
    /// </summary>
    public int PostTriggerCooldownMs { get; set; } = 600;

    /// <summary>
    /// Optional subtle haptic pulse when toggling recording (disabled by default for maximum stealth).
    /// </summary>
    public bool SubtleHapticFeedback { get; set; } = false;

    /// <summary>
    /// Automatically locks any open vault back to Calculator mode when the app is backgrounded.
    /// </summary>
    public bool AutoLockOnBackground { get; set; } = true;

    public void Normalize()
    {
        TapCount = Math.Clamp(TapCount, 2, 6);
        PanicTapCount = Math.Clamp(PanicTapCount, MinPanicTapCount, MaxPanicTapCount);
        MaxInterTapGapMs = Math.Clamp(MaxInterTapGapMs, 200, 1200);
        PostTriggerCooldownMs = Math.Clamp(PostTriggerCooldownMs, 250, 2000);
        if (!Enum.IsDefined(RecordingMode))
            RecordingMode = StealthRecordingMode.Audio;
    }
}
