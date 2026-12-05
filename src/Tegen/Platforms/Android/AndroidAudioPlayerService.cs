using Android.Media;
using Tegen.Core.Security;
using Tegen.Services;

namespace Tegen.Platforms.Android;

public sealed class AndroidAudioPlayerService : IAudioPlayerService
{
    private MediaPlayer? _player;
    private string? _tempFilePath;
    private bool _isPrepared;

    public bool IsPlaying => _player?.IsPlaying ?? false;

    public TimeSpan Position =>
        _player is not null && _isPrepared
            ? TimeSpan.FromMilliseconds(Math.Max(0, _player.CurrentPosition))
            : TimeSpan.Zero;

    public TimeSpan Duration =>
        _player is not null && _isPrepared
            ? TimeSpan.FromMilliseconds(Math.Max(0, _player.Duration))
            : TimeSpan.Zero;

    public event EventHandler? PlaybackCompleted;
    public event EventHandler<bool>? PlaybackStateChanged;

    public async Task LoadAndPlayAsync(byte[] audioBytes, string fileExtension = ".m4a")
    {
        StopAndCleanup();

        string ext = string.IsNullOrWhiteSpace(fileExtension) ? ".m4a" : fileExtension;
        if (!ext.StartsWith('.'))
            ext = "." + ext;

        _tempFilePath = Path.Combine(FileSystem.CacheDirectory, $"vault_play_{Guid.NewGuid():N}{ext}");
        await File.WriteAllBytesAsync(_tempFilePath, audioBytes).ConfigureAwait(false);

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            _player = new MediaPlayer();
            _player.Completion += OnPlayerCompletion;
            _player.SetDataSource(_tempFilePath);
            _player.Prepare();
            _isPrepared = true;
            _player.Start();
            PlaybackStateChanged?.Invoke(this, true);
        }).ConfigureAwait(false);
    }

    public void Pause()
    {
        if (_player is not null && _isPrepared && _player.IsPlaying)
        {
            _player.Pause();
            PlaybackStateChanged?.Invoke(this, false);
        }
    }

    public void Resume()
    {
        if (_player is not null && _isPrepared && !_player.IsPlaying)
        {
            _player.Start();
            PlaybackStateChanged?.Invoke(this, true);
        }
    }

    public void SeekTo(TimeSpan position)
    {
        if (_player is not null && _isPrepared)
        {
            int targetMs = (int)Math.Clamp(position.TotalMilliseconds, 0, Math.Max(0, _player.Duration));
            _player.SeekTo(targetMs);
        }
    }

    public void StopAndCleanup()
    {
        if (_player is not null)
        {
            try
            {
                _player.Completion -= OnPlayerCompletion;
                if (_player.IsPlaying)
                    _player.Stop();
                _player.Reset();
            }
            catch
            {
            }
            finally
            {
                _player.Release();
                _player.Dispose();
                _player = null;
                _isPrepared = false;
                PlaybackStateChanged?.Invoke(this, false);
            }
        }

        if (!string.IsNullOrWhiteSpace(_tempFilePath))
        {
            VaultCryptoService.SecureDeleteFile(_tempFilePath);
            _tempFilePath = null;
        }
    }

    public void Dispose() => StopAndCleanup();

    private void OnPlayerCompletion(object? sender, EventArgs e)
    {
        PlaybackStateChanged?.Invoke(this, false);
        PlaybackCompleted?.Invoke(this, EventArgs.Empty);
    }
}
