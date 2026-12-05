using Android.App;
using Android.Content.PM;
using Android.Views;
using Tegen.Services;

namespace Tegen;

public sealed class AndroidPlatformSecurityService : IPlatformSecurityService
{
    public void SetScreenCaptureProtection(bool protectedMode)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            global::Android.Views.Window? window = Platform.CurrentActivity?.Window;
            if (window is null)
                return;

            if (protectedMode)
                window.AddFlags(WindowManagerFlags.Secure);
            else
                window.ClearFlags(WindowManagerFlags.Secure);
        });
    }
}

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    public static bool IsInForeground { get; private set; }

    protected override void OnResume()
    {
        base.OnResume();
        IsInForeground = true;
    }

    protected override void OnPause()
    {
        IsInForeground = false;
        base.OnPause();
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (e is null || e.RepeatCount == 0)
        {
            if (keyCode == Keycode.VolumeDown && StealthShortcutManager.RegisterVolumeDownPress())
            {
                StealthShortcutManager.NotifyVolumeDownTripleTap();
                return true;
            }

            if (keyCode == Keycode.VolumeUp && StealthShortcutManager.RegisterVolumeUpPress())
            {
                StealthShortcutManager.NotifyVolumeUpTripleTap();
                return true;
            }
        }

        return base.OnKeyDown(keyCode, e);
    }
}
