using Tegen.Core.Models;
using Tegen.Core.Security;
using Tegen.Core.Services;
using Tegen.Services;

namespace Tegen.Platforms.Android;

public sealed class AndroidCovertAudioRecorder : ICovertAudioRecorder
{
    private readonly IVaultStorageService _vaultStorage;

    public AndroidCovertAudioRecorder(IVaultStorageService vaultStorage)
    {
        _vaultStorage = vaultStorage;
    }

    public bool IsRecording => CovertRecordingService.IsCurrentlyRecording;
    public bool IsVideoRecording => CovertRecordingService.IsCurrentlyRecording && CovertRecordingService.IsCurrentlyVideoMode;
    public DateTimeOffset? CurrentRecordingStartedAtUtc => CovertRecordingService.CurrentStartedAtUtc;

    public event EventHandler<bool>? RecordingStateChanged;

    public async Task<bool> HasMicrophonePermissionAsync()
    {
        PermissionStatus status = await Permissions.CheckStatusAsync<Permissions.Microphone>().ConfigureAwait(false);
        return status == PermissionStatus.Granted;
    }

    public async Task<bool> RequestMicrophonePermissionAsync()
    {
        PermissionStatus status = await MainThread.InvokeOnMainThreadAsync(async () =>
            await Permissions.RequestAsync<Permissions.Microphone>().ConfigureAwait(false)).ConfigureAwait(false);
        return status == PermissionStatus.Granted;
    }

    public async Task<bool> HasVideoPermissionsAsync()
    {
        PermissionStatus mic = await Permissions.CheckStatusAsync<Permissions.Microphone>().ConfigureAwait(false);
        PermissionStatus cam = await Permissions.CheckStatusAsync<Permissions.Camera>().ConfigureAwait(false);
        return mic == PermissionStatus.Granted && cam == PermissionStatus.Granted;
    }

    public async Task<bool> RequestVideoPermissionsAsync()
    {
        return await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            PermissionStatus mic = await Permissions.CheckStatusAsync<Permissions.Microphone>().ConfigureAwait(false);
            if (mic != PermissionStatus.Granted)
                mic = await Permissions.RequestAsync<Permissions.Microphone>().ConfigureAwait(false);

            PermissionStatus cam = await Permissions.CheckStatusAsync<Permissions.Camera>().ConfigureAwait(false);
            if (cam != PermissionStatus.Granted)
                cam = await Permissions.RequestAsync<Permissions.Camera>().ConfigureAwait(false);

            return mic == PermissionStatus.Granted && cam == PermissionStatus.Granted;
        }).ConfigureAwait(false);
    }

    public async Task<bool> StartRecordingAsync()
    {
        if (IsRecording)
            return true;

        if (!await HasMicrophonePermissionAsync().ConfigureAwait(false))
            return false;

        global::Android.Content.Context context = global::Android.App.Application.Context;
        bool started = await CovertRecordingService.BeginSessionAsync(context, videoMode: false).ConfigureAwait(false);
        if (started)
            RecordingStateChanged?.Invoke(this, true);

        return started;
    }

    public async Task<bool> StartVideoRecordingAsync()
    {
        if (IsRecording)
            return true;

        if (!await HasVideoPermissionsAsync().ConfigureAwait(false))
            return false;

        global::Android.Content.Context context = global::Android.App.Application.Context;
        bool started = await CovertRecordingService.BeginSessionAsync(context, videoMode: true).ConfigureAwait(false);
        if (started)
            RecordingStateChanged?.Invoke(this, true);

        return started;
    }

    public async Task<VoiceRecordingItem?> StopRecordingAndEncryptAsync()
    {
        if (!IsRecording)
            return null;

        try
        {
            global::Android.Content.Context context = global::Android.App.Application.Context;
            CovertCaptureOutput? output = await CovertRecordingService.StopRecordingAsync(context).ConfigureAwait(false);
            if (output is null)
                return null;

            if (output.IsVideo)
            {
                await _vaultStorage.SaveVideoFromFileAsync(
                    output.TempFilePath,
                    output.StartedAtUtc,
                    output.EndedAtUtc).ConfigureAwait(false);
                return null;
            }

            return await _vaultStorage.SaveRecordingFromFileAsync(
                output.TempFilePath,
                output.StartedAtUtc,
                output.EndedAtUtc).ConfigureAwait(false);
        }
        finally
        {
            RecordingStateChanged?.Invoke(this, false);
        }
    }

    public async Task<VideoRecordingItem?> StopVideoRecordingAndEncryptAsync()
    {
        if (!IsRecording)
            return null;

        try
        {
            global::Android.Content.Context context = global::Android.App.Application.Context;
            CovertCaptureOutput? output = await CovertRecordingService.StopRecordingAsync(context).ConfigureAwait(false);
            if (output is null)
                return null;

            if (!output.IsVideo)
            {
                await _vaultStorage.SaveRecordingFromFileAsync(
                    output.TempFilePath,
                    output.StartedAtUtc,
                    output.EndedAtUtc).ConfigureAwait(false);
                return null;
            }

            return await _vaultStorage.SaveVideoFromFileAsync(
                output.TempFilePath,
                output.StartedAtUtc,
                output.EndedAtUtc).ConfigureAwait(false);
        }
        finally
        {
            RecordingStateChanged?.Invoke(this, false);
        }
    }

    public async Task DiscardRecordingAsync()
    {
        if (!IsRecording)
            return;

        global::Android.Content.Context context = global::Android.App.Application.Context;
        CovertCaptureOutput? output = await CovertRecordingService.StopRecordingAsync(context).ConfigureAwait(false);
        RecordingStateChanged?.Invoke(this, false);

        if (output is not null)
            VaultCryptoService.SecureDeleteFile(output.TempFilePath);
    }
}
