using Android.Content;
using Tegen.Services;

namespace Tegen.Platforms.Android;

/// <summary>
/// Listens for system volume-down changes while the app is minimized in the background
/// so the 3-tap Volume Down shortcut can start and stop covert recording even off-screen.
/// </summary>
public sealed class VolumeDownBroadcastReceiver : BroadcastReceiver
{
    private const string VolumeChangedAction = "android.media.VOLUME_CHANGED_ACTION";
    private const string ExtraStreamValue = "android.media.EXTRA_VOLUME_STREAM_VALUE";
    private const string ExtraPrevStreamValue = "android.media.EXTRA_VOLUME_STREAM_PREV_VALUE";
    private const long MultiStreamDebounceMs = 45;

    private static readonly object RegistrationLock = new();
    private static VolumeDownBroadcastReceiver? _registeredInstance;
    private long _lastVolumeDownTickMs = long.MinValue;

    public static void EnsureRegistered(Context context)
    {
        lock (RegistrationLock)
        {
            if (_registeredInstance is not null)
                return;

            var receiver = new VolumeDownBroadcastReceiver();
            var filter = new IntentFilter(VolumeChangedAction);

            if (OperatingSystem.IsAndroidVersionAtLeast(33))
                context.ApplicationContext?.RegisterReceiver(receiver, filter, ReceiverFlags.Exported);
            else
                context.ApplicationContext?.RegisterReceiver(receiver, filter);

            _registeredInstance = receiver;
        }
    }

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (MainActivity.IsInForeground)
            return;

        if (intent?.Action != VolumeChangedAction)
            return;

        int newVolume = intent.GetIntExtra(ExtraStreamValue, -1);
        int prevVolume = intent.GetIntExtra(ExtraPrevStreamValue, -1);
        if (newVolume < 0 || prevVolume < 0 || newVolume >= prevVolume)
            return;

        long nowMs = Environment.TickCount64;
        lock (RegistrationLock)
        {
            if (_lastVolumeDownTickMs != long.MinValue && (nowMs - _lastVolumeDownTickMs) < MultiStreamDebounceMs)
                return;

            _lastVolumeDownTickMs = nowMs;
        }

        if (StealthShortcutManager.RegisterVolumeDownPress())
        {
            StealthShortcutManager.NotifyVolumeDownTripleTap();
        }
    }
}
