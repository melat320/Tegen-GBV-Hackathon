using System.Globalization;
using System.Text;
using System.Text.Json;
using Tegen.Core.Models;
using Tegen.Core.Security;

namespace Tegen.Core.Services;

public static class VaultPhotoMetadataFormatter
{
    public static string Format(DateTime localTimestamp, double? latitude, double? longitude)
    {
        string date = localTimestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string time = localTimestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        string lat = latitude.HasValue
            ? latitude.Value.ToString("F6", CultureInfo.InvariantCulture)
            : "Unknown";
        string lon = longitude.HasValue
            ? longitude.Value.ToString("F6", CultureInfo.InvariantCulture)
            : "Unknown";

        return $"Date: {date} | Time: {time} | Lat: {lat} | Lon: {lon}";
    }
}

public interface IVaultKeyProvider
{
    Task<byte[]> GetOrCreateMasterKeyAsync();
}

public interface IVaultStorageService
{
    Task<IReadOnlyList<VaultPhotoItem>> GetPhotosAsync(VaultType vault, CancellationToken cancellationToken = default);
    Task<VaultPhotoItem> AddPhotoAsync(VaultType vault, byte[] photoBytes, string originalFileName, string? caption = null, CancellationToken cancellationToken = default);
    Task<byte[]> ReadPhotoBytesAsync(VaultPhotoItem item, CancellationToken cancellationToken = default);
    Task SavePhotoMetadataAsync(VaultPhotoItem item, string metadataText, CancellationToken cancellationToken = default);
    Task<string?> ReadPhotoMetadataAsync(VaultPhotoItem item, CancellationToken cancellationToken = default);
    Task DeletePhotoAsync(VaultType vault, string itemId, CancellationToken cancellationToken = default);
    Task UpdatePhotoCaptionAsync(VaultType vault, string itemId, string? caption, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VoiceRecordingItem>> GetRecordingsAsync(CancellationToken cancellationToken = default);
    Task<VoiceRecordingItem> SaveRecordingFromFileAsync(string tempAudioFilePath, DateTimeOffset startedAtUtc, DateTimeOffset endedAtUtc, string? note = null, CancellationToken cancellationToken = default);
    Task<VoiceRecordingItem> AddRecordingBytesAsync(byte[] audioBytes, string originalFileName, DateTimeOffset startedAtUtc, DateTimeOffset endedAtUtc, string? note = null, CancellationToken cancellationToken = default);
    Task<byte[]> ReadRecordingBytesAsync(VoiceRecordingItem item, CancellationToken cancellationToken = default);
    Task UpdateRecordingNoteAsync(string recordingId, string? note, CancellationToken cancellationToken = default);
    Task DeleteRecordingAsync(string recordingId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VideoRecordingItem>> GetVideosAsync(CancellationToken cancellationToken = default);
    Task<VideoRecordingItem> SaveVideoFromFileAsync(string tempVideoFilePath, DateTimeOffset startedAtUtc, DateTimeOffset endedAtUtc, string? note = null, CancellationToken cancellationToken = default);
    Task<VideoRecordingItem> AddVideoBytesAsync(byte[] videoBytes, string originalFileName, DateTimeOffset startedAtUtc, DateTimeOffset endedAtUtc, string? note = null, CancellationToken cancellationToken = default);
    Task<byte[]> ReadVideoBytesAsync(VideoRecordingItem item, CancellationToken cancellationToken = default);
    Task UpdateVideoNoteAsync(string videoId, string? note, CancellationToken cancellationToken = default);
    Task DeleteVideoAsync(string videoId, CancellationToken cancellationToken = default);

    Task WipeRealVaultOnlyAsync(CancellationToken cancellationToken = default);
    Task ClearAllVaultDataAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages physically and cryptographically isolated Real and Decoy vaults on disk.
/// All photos, covert voice recordings, and metadata indexes are AES-256-GCM encrypted.
/// </summary>
public sealed class EncryptedVaultStorageService : IVaultStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly string _rootDirectory;
    private readonly IVaultKeyProvider _keyProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public EncryptedVaultStorageService(string rootDirectory, IVaultKeyProvider keyProvider)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
            throw new ArgumentException("Root directory is required.", nameof(rootDirectory));

        _rootDirectory = rootDirectory;
        _keyProvider = keyProvider ?? throw new ArgumentNullException(nameof(keyProvider));
    }

    public async Task<IReadOnlyList<VaultPhotoItem>> GetPhotosAsync(VaultType vault, CancellationToken cancellationToken = default)
    {
        EnsureValidVault(vault);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            if (vault == VaultType.Real)
            {
                RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
                return index.Photos.OrderByDescending(p => p.CreatedAtUtc).ToList();
            }

            DecoyVaultIndex decoy = await LoadDecoyIndexAsync(key, cancellationToken).ConfigureAwait(false);
            return decoy.Photos.OrderByDescending(p => p.CreatedAtUtc).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<VaultPhotoItem> AddPhotoAsync(
        VaultType vault,
        byte[] photoBytes,
        string originalFileName,
        string? caption = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidVault(vault);
        ArgumentNullException.ThrowIfNull(photoBytes);
        if (photoBytes.Length == 0)
            throw new ArgumentException("Photo bytes cannot be empty.", nameof(photoBytes));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureVaultDirectories();
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);

            string id = Guid.NewGuid().ToString("N");
            string safeFileName = SanitizeFileName(originalFileName, $"photo_{id[..8]}.jpg");
            string vaultFolder = vault == VaultType.Real ? "real" : "decoy";
            string relPath = Path.Combine(vaultFolder, "photos", $"{id}.scv");
            string fullPath = Path.Combine(_rootDirectory, relPath);

            await VaultCryptoService.EncryptBytesToFileAsync(photoBytes, fullPath, key, cancellationToken).ConfigureAwait(false);

            var item = new VaultPhotoItem
            {
                Id = id,
                Vault = vault,
                FileName = safeFileName,
                EncryptedRelativePath = relPath,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                OriginalSizeBytes = photoBytes.Length,
                Caption = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim()
            };

            if (vault == VaultType.Real)
            {
                RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
                index.Photos.Add(item);
                await SaveRealIndexAsync(index, key, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                DecoyVaultIndex decoy = await LoadDecoyIndexAsync(key, cancellationToken).ConfigureAwait(false);
                decoy.Photos.Add(item);
                await SaveDecoyIndexAsync(decoy, key, cancellationToken).ConfigureAwait(false);
            }

            return item;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<byte[]> ReadPhotoBytesAsync(VaultPhotoItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        EnsureValidVault(item.Vault);

        string fullPath = ResolveSafeSubPath(item.EncryptedRelativePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Encrypted vault photo file was not found.", fullPath);

        byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
        return await VaultCryptoService.DecryptFileToBytesAsync(fullPath, key, cancellationToken).ConfigureAwait(false);
    }

    public async Task SavePhotoMetadataAsync(
        VaultPhotoItem item,
        string metadataText,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Vault != VaultType.Real)
            throw new InvalidOperationException("Photo metadata sidecars are only supported for the Real Vault.");
        if (string.IsNullOrWhiteSpace(metadataText))
            throw new ArgumentException("Metadata text cannot be empty.", nameof(metadataText));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureVaultDirectories();
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            string metaFullPath = ResolveSafeSubPath(GetMetadataRelativePath(item.EncryptedRelativePath));
            byte[] plainBytes = Encoding.UTF8.GetBytes(metadataText);
            await VaultCryptoService.EncryptBytesToFileAsync(plainBytes, metaFullPath, key, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string?> ReadPhotoMetadataAsync(VaultPhotoItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Vault != VaultType.Real)
            return null;

        string metaFullPath = ResolveSafeSubPath(GetMetadataRelativePath(item.EncryptedRelativePath));
        if (!File.Exists(metaFullPath))
            return null;

        byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
        byte[] plainBytes = await VaultCryptoService.DecryptFileToBytesAsync(metaFullPath, key, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(plainBytes);
    }

    public async Task UpdatePhotoCaptionAsync(VaultType vault, string itemId, string? caption, CancellationToken cancellationToken = default)
    {
        EnsureValidVault(vault);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            string? cleanCaption = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim();

            if (vault == VaultType.Real)
            {
                RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
                VaultPhotoItem? photo = index.Photos.FirstOrDefault(p => p.Id == itemId);
                if (photo is not null)
                {
                    photo.Caption = cleanCaption;
                    await SaveRealIndexAsync(index, key, cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                DecoyVaultIndex decoy = await LoadDecoyIndexAsync(key, cancellationToken).ConfigureAwait(false);
                VaultPhotoItem? photo = decoy.Photos.FirstOrDefault(p => p.Id == itemId);
                if (photo is not null)
                {
                    photo.Caption = cleanCaption;
                    await SaveDecoyIndexAsync(decoy, key, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeletePhotoAsync(VaultType vault, string itemId, CancellationToken cancellationToken = default)
    {
        EnsureValidVault(vault);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            if (vault == VaultType.Real)
            {
                RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
                VaultPhotoItem? item = index.Photos.FirstOrDefault(p => p.Id == itemId);
                if (item is null)
                    return;

                index.Photos.Remove(item);
                await SaveRealIndexAsync(index, key, cancellationToken).ConfigureAwait(false);
                VaultCryptoService.SecureDeleteFile(ResolveSafeSubPath(item.EncryptedRelativePath));
                VaultCryptoService.SecureDeleteFile(ResolveSafeSubPath(GetMetadataRelativePath(item.EncryptedRelativePath)));
            }
            else
            {
                DecoyVaultIndex decoy = await LoadDecoyIndexAsync(key, cancellationToken).ConfigureAwait(false);
                VaultPhotoItem? item = decoy.Photos.FirstOrDefault(p => p.Id == itemId);
                if (item is null)
                    return;

                decoy.Photos.Remove(item);
                await SaveDecoyIndexAsync(decoy, key, cancellationToken).ConfigureAwait(false);
                VaultCryptoService.SecureDeleteFile(ResolveSafeSubPath(item.EncryptedRelativePath));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<VoiceRecordingItem>> GetRecordingsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
            return index.Recordings.OrderByDescending(r => r.StartedAtUtc).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<VoiceRecordingItem> SaveRecordingFromFileAsync(
        string tempAudioFilePath,
        DateTimeOffset startedAtUtc,
        DateTimeOffset endedAtUtc,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tempAudioFilePath) || !File.Exists(tempAudioFilePath))
            throw new FileNotFoundException("Recorded temporary audio file was not found.", tempAudioFilePath);

        try
        {
            byte[] audioBytes = await File.ReadAllBytesAsync(tempAudioFilePath, cancellationToken).ConfigureAwait(false);
            string fileName = $"voice_{startedAtUtc.ToLocalTime():yyyyMMdd_HHmmss}.m4a";
            return await AddRecordingBytesAsync(audioBytes, fileName, startedAtUtc, endedAtUtc, note, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            VaultCryptoService.SecureDeleteFile(tempAudioFilePath);
        }
    }

    public async Task<VoiceRecordingItem> AddRecordingBytesAsync(
        byte[] audioBytes,
        string originalFileName,
        DateTimeOffset startedAtUtc,
        DateTimeOffset endedAtUtc,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audioBytes);
        if (audioBytes.Length == 0)
            throw new ArgumentException("Audio bytes cannot be empty.", nameof(audioBytes));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureVaultDirectories();
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);

            string id = Guid.NewGuid().ToString("N");
            string safeFileName = SanitizeFileName(originalFileName, $"voice_{startedAtUtc:yyyyMMdd_HHmmss}.m4a");
            string relPath = Path.Combine("real", "audio", $"{id}.scv");
            string fullPath = Path.Combine(_rootDirectory, relPath);

            await VaultCryptoService.EncryptBytesToFileAsync(audioBytes, fullPath, key, cancellationToken).ConfigureAwait(false);

            long durationMs = Math.Max(0, (long)(endedAtUtc - startedAtUtc).TotalMilliseconds);
            var item = new VoiceRecordingItem
            {
                Id = id,
                FileName = safeFileName,
                EncryptedRelativePath = relPath,
                StartedAtUtc = startedAtUtc,
                EndedAtUtc = endedAtUtc < startedAtUtc ? startedAtUtc : endedAtUtc,
                DurationMs = durationMs,
                OriginalSizeBytes = audioBytes.Length,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()
            };

            RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
            index.Recordings.Add(item);
            await SaveRealIndexAsync(index, key, cancellationToken).ConfigureAwait(false);

            return item;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<byte[]> ReadRecordingBytesAsync(VoiceRecordingItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        string fullPath = ResolveSafeSubPath(item.EncryptedRelativePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Encrypted recording file was not found.", fullPath);

        byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
        return await VaultCryptoService.DecryptFileToBytesAsync(fullPath, key, cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateRecordingNoteAsync(string recordingId, string? note, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
            VoiceRecordingItem? item = index.Recordings.FirstOrDefault(r => r.Id == recordingId);
            if (item is null)
                return;

            item.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            await SaveRealIndexAsync(index, key, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteRecordingAsync(string recordingId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
            VoiceRecordingItem? item = index.Recordings.FirstOrDefault(r => r.Id == recordingId);
            if (item is null)
                return;

            index.Recordings.Remove(item);
            await SaveRealIndexAsync(index, key, cancellationToken).ConfigureAwait(false);
            VaultCryptoService.SecureDeleteFile(ResolveSafeSubPath(item.EncryptedRelativePath));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<VideoRecordingItem>> GetVideosAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
            return index.Videos.OrderByDescending(v => v.StartedAtUtc).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<VideoRecordingItem> SaveVideoFromFileAsync(
        string tempVideoFilePath,
        DateTimeOffset startedAtUtc,
        DateTimeOffset endedAtUtc,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tempVideoFilePath) || !File.Exists(tempVideoFilePath))
            throw new FileNotFoundException("Recorded temporary video file was not found.", tempVideoFilePath);

        try
        {
            byte[] videoBytes = await File.ReadAllBytesAsync(tempVideoFilePath, cancellationToken).ConfigureAwait(false);
            string fileName = $"video_{startedAtUtc.ToLocalTime():yyyyMMdd_HHmmss}.mp4";
            return await AddVideoBytesAsync(videoBytes, fileName, startedAtUtc, endedAtUtc, note, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            VaultCryptoService.SecureDeleteFile(tempVideoFilePath);
        }
    }

    public async Task<VideoRecordingItem> AddVideoBytesAsync(
        byte[] videoBytes,
        string originalFileName,
        DateTimeOffset startedAtUtc,
        DateTimeOffset endedAtUtc,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(videoBytes);
        if (videoBytes.Length == 0)
            throw new ArgumentException("Video bytes cannot be empty.", nameof(videoBytes));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureVaultDirectories();
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);

            string id = Guid.NewGuid().ToString("N");
            string safeFileName = SanitizeFileName(originalFileName, $"video_{startedAtUtc:yyyyMMdd_HHmmss}.mp4");
            string relPath = Path.Combine("real", "video", $"{id}.scv");
            string fullPath = Path.Combine(_rootDirectory, relPath);

            await VaultCryptoService.EncryptBytesToFileAsync(videoBytes, fullPath, key, cancellationToken).ConfigureAwait(false);

            long durationMs = Math.Max(0, (long)(endedAtUtc - startedAtUtc).TotalMilliseconds);
            var item = new VideoRecordingItem
            {
                Id = id,
                FileName = safeFileName,
                EncryptedRelativePath = relPath,
                StartedAtUtc = startedAtUtc,
                EndedAtUtc = endedAtUtc < startedAtUtc ? startedAtUtc : endedAtUtc,
                DurationMs = durationMs,
                OriginalSizeBytes = videoBytes.Length,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()
            };

            RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
            index.Videos.Add(item);
            await SaveRealIndexAsync(index, key, cancellationToken).ConfigureAwait(false);

            return item;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<byte[]> ReadVideoBytesAsync(VideoRecordingItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        string fullPath = ResolveSafeSubPath(item.EncryptedRelativePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Encrypted video file was not found.", fullPath);

        byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
        return await VaultCryptoService.DecryptFileToBytesAsync(fullPath, key, cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateVideoNoteAsync(string videoId, string? note, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
            VideoRecordingItem? item = index.Videos.FirstOrDefault(v => v.Id == videoId);
            if (item is null)
                return;

            item.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            await SaveRealIndexAsync(index, key, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteVideoAsync(string videoId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] key = await _keyProvider.GetOrCreateMasterKeyAsync().ConfigureAwait(false);
            RealVaultIndex index = await LoadRealIndexAsync(key, cancellationToken).ConfigureAwait(false);
            VideoRecordingItem? item = index.Videos.FirstOrDefault(v => v.Id == videoId);
            if (item is null)
                return;

            index.Videos.Remove(item);
            await SaveRealIndexAsync(index, key, cancellationToken).ConfigureAwait(false);
            VaultCryptoService.SecureDeleteFile(ResolveSafeSubPath(item.EncryptedRelativePath));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task WipeRealVaultOnlyAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string realDir = Path.Combine(_rootDirectory, "real");
            if (Directory.Exists(realDir))
            {
                foreach (string file in Directory.EnumerateFiles(realDir, "*", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    VaultCryptoService.SecureDeleteFile(file);
                }

                Directory.Delete(realDir, recursive: true);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAllVaultDataAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Directory.Exists(_rootDirectory))
            {
                foreach (string file in Directory.EnumerateFiles(_rootDirectory, "*", SearchOption.AllDirectories))
                {
                    VaultCryptoService.SecureDeleteFile(file);
                }

                Directory.Delete(_rootDirectory, recursive: true);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private string RealIndexPath => Path.Combine(_rootDirectory, "real", "index.scv");
    private string DecoyIndexPath => Path.Combine(_rootDirectory, "decoy", "index.scv");

    private void EnsureVaultDirectories()
    {
        Directory.CreateDirectory(_rootDirectory);
        Directory.CreateDirectory(Path.Combine(_rootDirectory, "real", "photos"));
        Directory.CreateDirectory(Path.Combine(_rootDirectory, "real", "audio"));
        Directory.CreateDirectory(Path.Combine(_rootDirectory, "real", "video"));
        Directory.CreateDirectory(Path.Combine(_rootDirectory, "decoy", "photos"));

        string nomedia = Path.Combine(_rootDirectory, ".nomedia");
        if (!File.Exists(nomedia))
            File.WriteAllBytes(nomedia, []);
    }

    private async Task<RealVaultIndex> LoadRealIndexAsync(byte[] key, CancellationToken cancellationToken)
    {
        if (!File.Exists(RealIndexPath))
            return new RealVaultIndex();

        byte[] jsonBytes = await VaultCryptoService.DecryptFileToBytesAsync(RealIndexPath, key, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<RealVaultIndex>(jsonBytes, JsonOptions) ?? new RealVaultIndex();
    }

    private async Task SaveRealIndexAsync(RealVaultIndex index, byte[] key, CancellationToken cancellationToken)
    {
        EnsureVaultDirectories();
        byte[] jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(index, JsonOptions));
        await VaultCryptoService.EncryptBytesToFileAsync(jsonBytes, RealIndexPath, key, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DecoyVaultIndex> LoadDecoyIndexAsync(byte[] key, CancellationToken cancellationToken)
    {
        if (!File.Exists(DecoyIndexPath))
            return new DecoyVaultIndex();

        byte[] jsonBytes = await VaultCryptoService.DecryptFileToBytesAsync(DecoyIndexPath, key, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<DecoyVaultIndex>(jsonBytes, JsonOptions) ?? new DecoyVaultIndex();
    }

    private async Task SaveDecoyIndexAsync(DecoyVaultIndex index, byte[] key, CancellationToken cancellationToken)
    {
        EnsureVaultDirectories();
        byte[] jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(index, JsonOptions));
        await VaultCryptoService.EncryptBytesToFileAsync(jsonBytes, DecoyIndexPath, key, cancellationToken).ConfigureAwait(false);
    }

    public static string GetMetadataRelativePath(string photoEncryptedRelativePath)
    {
        string? directory = Path.GetDirectoryName(photoEncryptedRelativePath);
        string baseName = Path.GetFileNameWithoutExtension(photoEncryptedRelativePath);
        return string.IsNullOrEmpty(directory)
            ? $"{baseName}_meta.txt"
            : Path.Combine(directory, $"{baseName}_meta.txt");
    }

    private string ResolveSafeSubPath(string relativePath)
    {
        string rootFull = Path.GetFullPath(_rootDirectory);
        string combined = Path.GetFullPath(Path.Combine(rootFull, relativePath));
        if (!combined.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Vault file path escapes vault root directory.");
        return combined;
    }

    private static void EnsureValidVault(VaultType vault)
    {
        if (vault is not (VaultType.Real or VaultType.Decoy))
            throw new ArgumentException("Vault must be Real or Decoy.", nameof(vault));
    }

    private static string SanitizeFileName(string? fileName, string fallback)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return fallback;

        string name = Path.GetFileName(fileName.Trim());
        foreach (char invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');

        return string.IsNullOrWhiteSpace(name) ? fallback : name;
    }
}
