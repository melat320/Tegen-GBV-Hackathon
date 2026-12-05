using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Views;
using Tegen.Core.Services;

namespace Tegen.Platforms.Android;

[Service(
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeMicrophone | ForegroundService.TypeCamera)]
public sealed class CovertRecordingService : Service
{
    public const string ActionStart = "com.utility.tegen.action.START_RECORDING";
    public const string ActionStartVideo = "com.utility.tegen.action.START_VIDEO_RECORDING";
    public const string ActionStop = "com.utility.tegen.action.STOP_RECORDING";

    private const int NotificationId = 4107;
    private const string ChannelId = "calc_background_mode";

    private static readonly object StateLock = new();
    private static TaskCompletionSource<bool>? _pendingStartTcs;
    private static TaskCompletionSource<CovertCaptureOutput?>? _pendingStopTcs;

    private MediaRecorder? _recorder;
    private CameraDevice? _cameraDevice;
    private CameraCaptureSession? _captureSession;
    private HandlerThread? _cameraThread;
    private Handler? _cameraHandler;
    private string? _currentTempFilePath;
    private DateTimeOffset _startedAtUtc;
    private bool _isRecording;
    private bool _isVideoMode;

    public static bool IsCurrentlyRecording { get; private set; }
    public static bool IsCurrentlyVideoMode { get; private set; }
    public static DateTimeOffset? CurrentStartedAtUtc { get; private set; }

    public static Task<bool> BeginSessionAsync(Context context, bool videoMode = false)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (StateLock)
        {
            if (IsCurrentlyRecording)
                return Task.FromResult(true);

            _pendingStartTcs = tcs;
        }

        try
        {
            var intent = new Intent(context, typeof(CovertRecordingService));
            intent.SetAction(videoMode ? ActionStartVideo : ActionStart);

            if (OperatingSystem.IsAndroidVersionAtLeast(26))
                context.StartForegroundService(intent);
            else
                context.StartService(intent);
        }
        catch
        {
            CompleteStart(false);
            return Task.FromResult(false);
        }

        return tcs.Task;
    }

    public static Task<CovertCaptureOutput?> StopRecordingAsync(Context context) =>
        EndSessionAsync(context);

    public static Task<CovertCaptureOutput?> EndSessionAsync(Context context)
    {
        var tcs = new TaskCompletionSource<CovertCaptureOutput?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (StateLock)
        {
            if (!IsCurrentlyRecording)
                return Task.FromResult<CovertCaptureOutput?>(null);

            _pendingStopTcs = tcs;
        }

        try
        {
            var intent = new Intent(context, typeof(CovertRecordingService));
            intent.SetAction(ActionStop);
            context.StartService(intent);
        }
        catch
        {
            CompleteStop(null);
            return Task.FromResult<CovertCaptureOutput?>(null);
        }

        return tcs.Task;
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        string? action = intent?.Action;

        if (action == ActionStart)
        {
            StartForegroundDiscreetNotification(videoMode: false);
            bool started = StartMediaRecorder();
            CompleteStart(started);

            if (!started)
            {
                StopForegroundCompat();
                StopSelf();
            }
        }
        else if (action == ActionStartVideo)
        {
            StartForegroundDiscreetNotification(videoMode: true);
            StartSilentVideoCapture();
        }
        else if (action == ActionStop)
        {
            CovertCaptureOutput? output = StopMediaRecorder();
            StopForegroundCompat();
            StopSelf();
            CompleteStop(output);
        }

        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        if (_isRecording)
        {
            CovertCaptureOutput? output = StopMediaRecorder();
            bool hadPendingStop;
            lock (StateLock)
            {
                hadPendingStop = _pendingStopTcs is not null;
            }

            if (hadPendingStop)
            {
                CompleteStop(output);
            }
            else if (output is not null)
            {
                try
                {
                    IVaultStorageService? vaultStorage = IPlatformApplication.Current?.Services.GetService<IVaultStorageService>();
                    if (vaultStorage is not null)
                    {
                        if (output.IsVideo)
                        {
                            vaultStorage.SaveVideoFromFileAsync(output.TempFilePath, output.StartedAtUtc, output.EndedAtUtc)
                                .GetAwaiter()
                                .GetResult();
                        }
                        else
                        {
                            vaultStorage.SaveRecordingFromFileAsync(output.TempFilePath, output.StartedAtUtc, output.EndedAtUtc)
                                .GetAwaiter()
                                .GetResult();
                        }
                    }
                    else
                    {
                        SafeDeleteTemp(output.TempFilePath);
                    }
                }
                catch
                {
                    SafeDeleteTemp(output.TempFilePath);
                }
            }
        }
        else
        {
            CleanupCameraResources();
            CleanupRecorderOnly();
            CompleteStart(false);
        }

        base.OnDestroy();
    }

    private void StartForegroundDiscreetNotification(bool videoMode)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            var manager = GetSystemService(NotificationService) as NotificationManager;
            if (manager is not null && manager.GetNotificationChannel(ChannelId) is null)
            {
                var channel = new NotificationChannel(ChannelId, "Calculator Background", NotificationImportance.Min)
                {
                    Description = "Calculator background helper",
                    LockscreenVisibility = NotificationVisibility.Secret
                };
                channel.EnableLights(false);
                channel.EnableVibration(false);
                channel.SetShowBadge(false);
                channel.SetSound(null, null);
                manager.CreateNotificationChannel(channel);
            }
        }

        Notification.Builder builder = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        int iconRes = ApplicationInfo?.Icon is > 0
            ? ApplicationInfo.Icon
            : global::Android.Resource.Drawable.SymDefAppIcon;

        builder.SetContentTitle("Calculator")
               .SetContentText("Standard mode")
               .SetSmallIcon(iconRes)
               .SetOngoing(true)
               .SetVisibility(NotificationVisibility.Secret);

        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            builder.SetForegroundServiceBehavior((int)NotificationForegroundService.Immediate);

        Notification notification = builder.Build();

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            ForegroundService fgType = videoMode
                ? ForegroundService.TypeMicrophone | ForegroundService.TypeCamera
                : ForegroundService.TypeMicrophone;
            StartForeground(NotificationId, notification, fgType);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }
    }

    private bool StartMediaRecorder()
    {
        if (_isRecording)
            return true;

        try
        {
            string tempDir = CacheDir?.AbsolutePath ?? FileSystem.CacheDirectory;
            Directory.CreateDirectory(tempDir);
            _currentTempFilePath = Path.Combine(tempDir, $"sc_tmp_{Guid.NewGuid():N}.m4a");

            _recorder = OperatingSystem.IsAndroidVersionAtLeast(31)
                ? new MediaRecorder(this)
                : new MediaRecorder();

            _recorder.SetAudioSource(AudioSource.Mic);
            _recorder.SetOutputFormat(OutputFormat.Mpeg4);
            _recorder.SetAudioEncoder(AudioEncoder.Aac);
            _recorder.SetAudioEncodingBitRate(96_000);
            _recorder.SetAudioSamplingRate(44_100);
            _recorder.SetOutputFile(_currentTempFilePath);

            _recorder.Prepare();
            _recorder.Start();

            _startedAtUtc = DateTimeOffset.UtcNow;
            _isRecording = true;
            _isVideoMode = false;
            IsCurrentlyRecording = true;
            IsCurrentlyVideoMode = false;
            CurrentStartedAtUtc = _startedAtUtc;
            return true;
        }
        catch
        {
            CleanupRecorderOnly();
            SafeDeleteTemp(_currentTempFilePath);
            _currentTempFilePath = null;
            _isRecording = false;
            _isVideoMode = false;
            IsCurrentlyRecording = false;
            IsCurrentlyVideoMode = false;
            CurrentStartedAtUtc = null;
            return false;
        }
    }

    private void StartSilentVideoCapture()
    {
        if (_isRecording)
        {
            CompleteStart(true);
            return;
        }

        try
        {
            var cameraManager = GetSystemService(CameraService) as CameraManager;
            string? cameraId = FindBackOrFirstCameraId(cameraManager);
            if (cameraManager is null || string.IsNullOrWhiteSpace(cameraId))
            {
                FailVideoStart();
                return;
            }

            (int width, int height) = ChooseLowResVideoSize(cameraManager, cameraId);

            string tempDir = CacheDir?.AbsolutePath ?? FileSystem.CacheDirectory;
            Directory.CreateDirectory(tempDir);
            _currentTempFilePath = Path.Combine(tempDir, $"sc_vid_{Guid.NewGuid():N}.mp4");

            _recorder = OperatingSystem.IsAndroidVersionAtLeast(31)
                ? new MediaRecorder(this)
                : new MediaRecorder();

            _recorder.SetAudioSource(AudioSource.Mic);
            _recorder.SetVideoSource(VideoSource.Surface);
            _recorder.SetOutputFormat(OutputFormat.Mpeg4);
            _recorder.SetOutputFile(_currentTempFilePath);
            _recorder.SetVideoEncodingBitRate(900_000);
            _recorder.SetVideoFrameRate(24);
            _recorder.SetVideoSize(width, height);
            _recorder.SetVideoEncoder(VideoEncoder.H264);
            _recorder.SetAudioEncoder(AudioEncoder.Aac);
            _recorder.SetAudioEncodingBitRate(96_000);
            _recorder.SetAudioSamplingRate(44_100);
            _recorder.Prepare();

            Surface? recorderSurface = _recorder.Surface;
            if (recorderSurface is null)
            {
                FailVideoStart();
                return;
            }

            _cameraThread = new HandlerThread("CovertCameraThread");
            _cameraThread.Start();
            _cameraHandler = new Handler(_cameraThread.Looper!);

            cameraManager.OpenCamera(cameraId, new SilentCameraStateCallback(this, recorderSurface), _cameraHandler);
        }
        catch
        {
            FailVideoStart();
        }
    }

    private void OnCameraOpened(CameraDevice camera, Surface recorderSurface)
    {
        try
        {
            _cameraDevice = camera;
            var sessionCallback = new SilentCaptureSessionCallback(this, recorderSurface);

            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                var outputConfig = new OutputConfiguration(recorderSurface);
                var sessionConfig = new SessionConfiguration(
                    (int)SessionType.Regular,
                    new List<OutputConfiguration> { outputConfig },
                    MainExecutor!,
                    sessionCallback);
                camera.CreateCaptureSession(sessionConfig);
            }
            else
            {
#pragma warning disable CA1422
                camera.CreateCaptureSession(new List<Surface> { recorderSurface }, sessionCallback, _cameraHandler);
#pragma warning restore CA1422
            }
        }
        catch
        {
            FailVideoStart();
        }
    }

    private void OnCaptureSessionConfigured(CameraCaptureSession session, Surface recorderSurface)
    {
        try
        {
            if (_cameraDevice is null || _recorder is null)
            {
                FailVideoStart();
                return;
            }

            _captureSession = session;
            CaptureRequest.Builder builder = _cameraDevice.CreateCaptureRequest(CameraTemplate.Record)!;
            builder.AddTarget(recorderSurface);
            session.SetRepeatingRequest(builder.Build(), null, _cameraHandler);

            _recorder.Start();
            _startedAtUtc = DateTimeOffset.UtcNow;
            _isRecording = true;
            _isVideoMode = true;
            IsCurrentlyRecording = true;
            IsCurrentlyVideoMode = true;
            CurrentStartedAtUtc = _startedAtUtc;
            CompleteStart(true);
        }
        catch
        {
            FailVideoStart();
        }
    }

    private void FailVideoStart()
    {
        CleanupCameraResources();
        CleanupRecorderOnly();
        SafeDeleteTemp(_currentTempFilePath);
        _currentTempFilePath = null;
        _isRecording = false;
        _isVideoMode = false;
        IsCurrentlyRecording = false;
        IsCurrentlyVideoMode = false;
        CurrentStartedAtUtc = null;
        CompleteStart(false);
        StopForegroundCompat();
        StopSelf();
    }

    private static string? FindBackOrFirstCameraId(CameraManager? manager)
    {
        if (manager is null)
            return null;

        string[] ids = manager.GetCameraIdList();
        foreach (string id in ids)
        {
            CameraCharacteristics chars = manager.GetCameraCharacteristics(id);
            var facing = chars.Get(CameraCharacteristics.LensFacing) as Java.Lang.Integer;
            if (facing is not null && facing.IntValue() == (int)LensFacing.Back)
                return id;
        }

        return ids.Length > 0 ? ids[0] : null;
    }

    private static (int Width, int Height) ChooseLowResVideoSize(CameraManager manager, string cameraId)
    {
        try
        {
            CameraCharacteristics chars = manager.GetCameraCharacteristics(cameraId);
            var map = chars.Get(CameraCharacteristics.ScalerStreamConfigurationMap) as StreamConfigurationMap;
            global::Android.Util.Size[]? sizes = map?.GetOutputSizes(Java.Lang.Class.FromType(typeof(global::Android.Media.MediaRecorder)));
            if (sizes is { Length: > 0 })
            {
                global::Android.Util.Size? bestLowRes = sizes
                    .Where(s => s.Width <= 640 && s.Height <= 480)
                    .OrderByDescending(s => s.Width * s.Height)
                    .FirstOrDefault();

                if (bestLowRes is not null)
                    return (bestLowRes.Width, bestLowRes.Height);

                global::Android.Util.Size smallest = sizes.OrderBy(s => s.Width * s.Height).First();
                return (smallest.Width, smallest.Height);
            }
        }
        catch
        {
        }

        return (640, 480);
    }

    private CovertCaptureOutput? StopMediaRecorder()
    {
        if (!_isRecording || _recorder is null)
        {
            CleanupCameraResources();
            _isRecording = false;
            _isVideoMode = false;
            IsCurrentlyRecording = false;
            IsCurrentlyVideoMode = false;
            CurrentStartedAtUtc = null;
            return null;
        }

        DateTimeOffset endedAtUtc = DateTimeOffset.UtcNow;
        string? filePath = _currentTempFilePath;
        bool wasVideo = _isVideoMode;
        bool validMedia = false;

        try
        {
            if (wasVideo)
                StopCaptureSessionRepeating();

            _recorder.Stop();
            validMedia = !string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath) && new FileInfo(filePath).Length > 0;
        }
        catch
        {
            // Android throws RuntimeException if stopped immediately (< ~300ms) with no captured frames.
            validMedia = false;
        }
        finally
        {
            CleanupCameraResources();
            CleanupRecorderOnly();
            _isRecording = false;
            _isVideoMode = false;
            IsCurrentlyRecording = false;
            IsCurrentlyVideoMode = false;
            CurrentStartedAtUtc = null;
            _currentTempFilePath = null;
        }

        if (!validMedia)
        {
            SafeDeleteTemp(filePath);
            return null;
        }

        return new CovertCaptureOutput(filePath!, _startedAtUtc, endedAtUtc, wasVideo);
    }

    private void StopCaptureSessionRepeating()
    {
        try
        {
            _captureSession?.StopRepeating();
        }
        catch
        {
        }
    }

    private void CleanupCameraResources()
    {
        try
        {
            _captureSession?.Close();
        }
        catch
        {
        }
        _captureSession = null;

        try
        {
            _cameraDevice?.Close();
        }
        catch
        {
        }
        _cameraDevice = null;

        try
        {
            _cameraThread?.QuitSafely();
        }
        catch
        {
        }
        _cameraThread = null;
        _cameraHandler = null;
    }

    private sealed class SilentCameraStateCallback(CovertRecordingService service, Surface recorderSurface)
        : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera) => service.OnCameraOpened(camera, recorderSurface);

        public override void OnDisconnected(CameraDevice camera)
        {
            try { camera.Close(); } catch { }
            if (!service._isRecording)
                service.FailVideoStart();
        }

        public override void OnError(CameraDevice camera, CameraError error)
        {
            try { camera.Close(); } catch { }
            if (!service._isRecording)
                service.FailVideoStart();
        }
    }

    private sealed class SilentCaptureSessionCallback(CovertRecordingService service, Surface recorderSurface)
        : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session) =>
            service.OnCaptureSessionConfigured(session, recorderSurface);

        public override void OnConfigureFailed(CameraCaptureSession session) =>
            service.FailVideoStart();
    }

    private void CleanupRecorderOnly()
    {
        try
        {
            _recorder?.Reset();
        }
        catch
        {
        }

        try
        {
            _recorder?.Release();
        }
        catch
        {
        }

        _recorder = null;
    }

    private void StopForegroundCompat()
    {
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(24))
                StopForeground(StopForegroundFlags.Remove);
            else
#pragma warning disable CA1422
                StopForeground(true);
#pragma warning restore CA1422
        }
        catch
        {
        }
    }

    private static void CompleteStart(bool result)
    {
        TaskCompletionSource<bool>? tcs;
        lock (StateLock)
        {
            tcs = _pendingStartTcs;
            _pendingStartTcs = null;
        }
        tcs?.TrySetResult(result);
    }

    private static void CompleteStop(CovertCaptureOutput? output)
    {
        TaskCompletionSource<CovertCaptureOutput?>? tcs;
        lock (StateLock)
        {
            tcs = _pendingStopTcs;
            _pendingStopTcs = null;
        }
        tcs?.TrySetResult(output);
    }

    private static void SafeDeleteTemp(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}

public sealed record CovertCaptureOutput(
    string TempFilePath,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset EndedAtUtc,
    bool IsVideo = false);
