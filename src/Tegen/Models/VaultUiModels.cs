using Tegen.Core.Models;

namespace Tegen.Models;

public sealed class PhotoDisplayModel
{
    public PhotoDisplayModel(VaultPhotoItem item, byte[] decryptedBytes)
    {
        Item = item;
        DecryptedBytes = decryptedBytes;
        ThumbnailSource = ImageSource.FromStream(() => new MemoryStream(decryptedBytes));
    }

    public VaultPhotoItem Item { get; }
    public byte[] DecryptedBytes { get; }
    public ImageSource ThumbnailSource { get; }
    public string DisplayLabel => string.IsNullOrWhiteSpace(Item.Caption) ? Item.FileName : Item.Caption!;
    public string DateLabel => Item.CreatedAtUtc.ToLocalTime().ToString("MMM d, yyyy • h:mm tt");
}

public sealed class RecordingDisplayModel : BindableObject
{
    private string _playButtonText;

    public RecordingDisplayModel(VoiceRecordingItem item, bool isPlaying)
    {
        Item = item;
        _playButtonText = isPlaying ? "Pause" : "Play";
    }

    public VoiceRecordingItem Item { get; }
    public string TitleText => Item.StartedAtUtc.ToLocalTime().ToString("MMM d, yyyy • h:mm:ss tt");
    public string SubtitleText => $"Duration {FormatDuration(Item.Duration)} • {FormatBytes(Item.OriginalSizeBytes)}";
    public bool HasNote => !string.IsNullOrWhiteSpace(Item.Note);
    public string NoteText => Item.Note ?? string.Empty;

    public string PlayButtonText
    {
        get => _playButtonText;
        private set
        {
            if (_playButtonText != value)
            {
                _playButtonText = value;
                OnPropertyChanged();
            }
        }
    }

    public void SetPlaying(bool isPlaying) => PlayButtonText = isPlaying ? "Pause" : "Play";

    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? duration.ToString(@"hh\:mm\:ss")
            : duration.ToString(@"mm\:ss");

    private static string FormatBytes(long bytes) =>
        bytes < 1024 ? $"{bytes} B" :
        bytes < 1024 * 1024 ? $"{bytes / 1024.0:F1} KB" :
        $"{bytes / (1024.0 * 1024.0):F2} MB";
}

public sealed class VideoDisplayModel
{
    public VideoDisplayModel(VideoRecordingItem item)
    {
        Item = item;
    }

    public VideoRecordingItem Item { get; }
    public string TitleText => Item.StartedAtUtc.ToLocalTime().ToString("MMM d, yyyy • h:mm:ss tt");
    public string SubtitleText => $"Video • {FormatDuration(Item.Duration)} • {FormatBytes(Item.OriginalSizeBytes)}";
    public bool HasNote => !string.IsNullOrWhiteSpace(Item.Note);
    public string NoteText => Item.Note ?? string.Empty;

    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? duration.ToString(@"hh\:mm\:ss")
            : duration.ToString(@"mm\:ss");

    private static string FormatBytes(long bytes) =>
        bytes < 1024 ? $"{bytes} B" :
        bytes < 1024 * 1024 ? $"{bytes / 1024.0:F1} KB" :
        $"{bytes / (1024.0 * 1024.0):F2} MB";
}
