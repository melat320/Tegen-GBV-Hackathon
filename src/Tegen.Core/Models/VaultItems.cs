namespace Tegen.Core.Models;

public sealed class VaultPhotoItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public VaultType Vault { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string EncryptedRelativePath { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public long OriginalSizeBytes { get; set; }
    public string? Caption { get; set; }
}

public sealed class VoiceRecordingItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FileName { get; set; } = string.Empty;
    public string EncryptedRelativePath { get; set; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset EndedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public long DurationMs { get; set; }
    public long OriginalSizeBytes { get; set; }
    public string? Note { get; set; }

    public TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Max(0, DurationMs));
}

public sealed class VideoRecordingItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FileName { get; set; } = string.Empty;
    public string EncryptedRelativePath { get; set; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset EndedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public long DurationMs { get; set; }
    public long OriginalSizeBytes { get; set; }
    public string? Note { get; set; }

    public TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Max(0, DurationMs));
}

public sealed class RealVaultIndex
{
    public List<VaultPhotoItem> Photos { get; set; } = [];
    public List<VoiceRecordingItem> Recordings { get; set; } = [];
    public List<VideoRecordingItem> Videos { get; set; } = [];
}

public sealed class DecoyVaultIndex
{
    public List<VaultPhotoItem> Photos { get; set; } = [];
}
