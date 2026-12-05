using Android.App;
using Android.Runtime;
using Tegen.Platforms.Android;

namespace Tegen;

[Application]
public class MainApplication : MauiApplication
{
	public MainApplication(IntPtr handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
	}

	public override void OnCreate()
	{
		base.OnCreate();
		VolumeDownBroadcastReceiver.EnsureRegistered(this);
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
