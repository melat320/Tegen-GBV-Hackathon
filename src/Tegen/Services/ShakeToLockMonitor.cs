using Microsoft.Maui.Devices.Sensors;

namespace Tegen.Services;

/// <summary>
/// Monitors the device accelerometer for a rapid shake (> 2.5G) to immediately lock an open vault.
/// </summary>
public sealed class ShakeToLockMonitor
{
    public const double ShakeThresholdG = 2.5;

    private Action? _onShakeDetected;
    private int _triggered;
    private bool _isSubscribed;

    public static bool IsShakeExceeded(double x, double y, double z, double thresholdG = ShakeThresholdG)
    {
        double gForce = Math.Sqrt((x * x) + (y * y) + (z * z));
        return gForce > thresholdG;
    }

    public void Start(Action onShakeDetected)
    {
        ArgumentNullException.ThrowIfNull(onShakeDetected);
        _onShakeDetected = onShakeDetected;
        Interlocked.Exchange(ref _triggered, 0);

        if (!Accelerometer.Default.IsSupported)
            return;

        try
        {
            if (!_isSubscribed)
            {
                Accelerometer.Default.ReadingChanged += OnAccelerometerReadingChanged;
                _isSubscribed = true;
            }

            if (!Accelerometer.Default.IsMonitoring)
                Accelerometer.Default.Start(SensorSpeed.UI);
        }
        catch
        {
            Stop();
        }
    }

    public void Stop()
    {
        try
        {
            if (_isSubscribed)
            {
                Accelerometer.Default.ReadingChanged -= OnAccelerometerReadingChanged;
                _isSubscribed = false;
            }

            if (Accelerometer.Default.IsSupported && Accelerometer.Default.IsMonitoring)
                Accelerometer.Default.Stop();
        }
        catch
        {
            // Ignore sensor teardown failures on devices without accelerometer support.
        }
    }

    private void OnAccelerometerReadingChanged(object? sender, AccelerometerChangedEventArgs e)
    {
        var v = e.Reading.Acceleration;
        if (!IsShakeExceeded(v.X, v.Y, v.Z))
            return;

        if (Interlocked.CompareExchange(ref _triggered, 1, 0) != 0)
            return;

        Action? callback = _onShakeDetected;
        Stop();

        if (callback is not null)
            MainThread.BeginInvokeOnMainThread(callback);
    }
}
