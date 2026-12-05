namespace Tegen.Core.Services;

/// <summary>
/// Deterministic rapid-tap detector for the secret 5-tap factory reset trigger on the Calculator History icon.
/// </summary>
public sealed class ResetTapDetector
{
    public const int DefaultRequiredTapCount = 5;
    public const int DefaultMaxInterTapGapMs = 500;

    private readonly int _requiredTapCount;
    private readonly int _maxInterTapGapMs;
    private int _consecutiveTaps;
    private long _lastTapTimestampMs = long.MinValue;

    public ResetTapDetector(
        int requiredTapCount = DefaultRequiredTapCount,
        int maxInterTapGapMs = DefaultMaxInterTapGapMs)
    {
        _requiredTapCount = Math.Max(1, requiredTapCount);
        _maxInterTapGapMs = Math.Max(100, maxInterTapGapMs);
    }

    public int CurrentTapCount => _consecutiveTaps;

    public void Reset()
    {
        _consecutiveTaps = 0;
        _lastTapTimestampMs = long.MinValue;
    }

    public bool RegisterTap() => RegisterTap(Environment.TickCount64);

    /// <summary>
    /// Registers a tap at <paramref name="timestampMs"/> and returns true when the required rapid tap sequence completes.
    /// </summary>
    public bool RegisterTap(long timestampMs)
    {
        if (_consecutiveTaps == 0 || _lastTapTimestampMs == long.MinValue)
        {
            _consecutiveTaps = 1;
            _lastTapTimestampMs = timestampMs;
            return _requiredTapCount == 1 && CompleteTrigger();
        }

        long delta = Math.Max(0, timestampMs - _lastTapTimestampMs);
        if (delta > _maxInterTapGapMs)
        {
            _consecutiveTaps = 1;
            _lastTapTimestampMs = timestampMs;
            return false;
        }

        _consecutiveTaps++;
        _lastTapTimestampMs = timestampMs;

        if (_consecutiveTaps >= _requiredTapCount)
            return CompleteTrigger();

        return false;
    }

    private bool CompleteTrigger()
    {
        Reset();
        return true;
    }
}
