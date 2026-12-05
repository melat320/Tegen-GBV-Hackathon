using Android.Widget;
using Microsoft.Maui.Handlers;
using Tegen.Controls;

namespace Tegen.Platforms.Android;

public sealed class VaultVideoPlayerViewHandler : ViewHandler<VaultVideoPlayerView, global::Android.Widget.VideoView>
{
    public static readonly IPropertyMapper<VaultVideoPlayerView, VaultVideoPlayerViewHandler> Mapper =
        new PropertyMapper<VaultVideoPlayerView, VaultVideoPlayerViewHandler>(ViewMapper)
        {
            [nameof(VaultVideoPlayerView.SourcePath)] = MapSourcePath
        };

    private MediaController? _controller;

    public VaultVideoPlayerViewHandler() : base(Mapper)
    {
    }

    protected override global::Android.Widget.VideoView CreatePlatformView()
    {
        var videoView = new global::Android.Widget.VideoView(Context);
        _controller = new MediaController(Context);
        _controller.SetAnchorView(videoView);
        videoView.SetMediaController(_controller);
        return videoView;
    }

    protected override void DisconnectHandler(global::Android.Widget.VideoView platformView)
    {
        try
        {
            platformView.StopPlayback();
        }
        catch
        {
        }
        _controller?.Dispose();
        _controller = null;
        base.DisconnectHandler(platformView);
    }

    private static void MapSourcePath(VaultVideoPlayerViewHandler handler, VaultVideoPlayerView view)
    {
        global::Android.Widget.VideoView? nativeView = handler.PlatformView;
        if (nativeView is null)
            return;

        if (string.IsNullOrWhiteSpace(view.SourcePath) || !File.Exists(view.SourcePath))
        {
            try
            {
                nativeView.StopPlayback();
            }
            catch
            {
            }
            return;
        }

        nativeView.SetVideoPath(view.SourcePath);
        nativeView.Start();
    }
}
