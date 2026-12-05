namespace Tegen.Core.Services;

/// <summary>
/// Tracks 3 rapid hardware Volume Down presses within a 1000ms sliding window.
/// </summary>
public sealed class VolumeTripleTapDetector
{
    public const int RequiredTapCount = 3;
    public const long DefaultWindowMs = 1000;
    public const long DefaultCooldownMs = 600;

    private readonly long _windowMs;
    private readonly long _cooldownMs;
    private long _tap1Ms = long.MinValue;
    private long _tap2Ms = long.MinValue;
    private long _cooldownUntilMs = long.MinValue;

    public VolumeTripleTapDetector(long windowMs = DefaultWindowMs, long cooldownMs = DefaultCooldownMs)
    {
        _windowMs = Math.Max(100, windowMs);
        _cooldownMs = Math.Max(0, cooldownMs);
    }

    public void Reset()
    {
        _tap1Ms = long.MinValue;
        _tap2Ms = long.MinValue;
        _cooldownUntilMs = long.MinValue;
    }

    public bool RegisterPress() => RegisterPress(Environment.TickCount64);

    public bool RegisterPress(long timestampMs)
    {
        if (_cooldownUntilMs != long.MinValue && timestampMs < _cooldownUntilMs)
            return false;

        if (_tap1Ms == long.MinValue)
        {
            _tap1Ms = timestampMs;
            return false;
        }

        if (_tap2Ms == long.MinValue)
        {
            if (timestampMs - _tap1Ms <= _windowMs)
                _tap2Ms = timestampMs;
            else
                _tap1Ms = timestampMs;

            return false;
        }

        if (timestampMs - _tap1Ms <= _windowMs)
        {
            _tap1Ms = long.MinValue;
            _tap2Ms = long.MinValue;
            _cooldownUntilMs = timestampMs + _cooldownMs;
            return true;
        }

        if (timestampMs - _tap2Ms <= _windowMs)
        {
            _tap1Ms = _tap2Ms;
            _tap2Ms = timestampMs;
        }
        else
        {
            _tap1Ms = timestampMs;
            _tap2Ms = long.MinValue;
        }

        return false;
    }
}
