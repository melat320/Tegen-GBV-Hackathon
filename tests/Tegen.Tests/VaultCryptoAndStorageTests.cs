using System.Security.Cryptography;
using System.Text;
using Tegen.Core.Models;
using Tegen.Core.Security;
using Tegen.Core.Services;

namespace Tegen.Tests;

public sealed class VaultCryptoAndStorageTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly InMemoryKeyProvider _keyProvider;
    private readonly EncryptedVaultStorageService _storage;

    public VaultCryptoAndStorageTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"TegenTests_{Guid.NewGuid():N}");
        _keyProvider = new InMemoryKeyProvider(VaultCryptoService.GenerateMasterKey());
        _storage = new EncryptedVaultStorageService(_tempRoot, _keyProvider);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public void EncryptDecrypt_RoundTripsDataAndDetectsTampering()
    {
        byte[] key = VaultCryptoService.GenerateMasterKey();
        byte[] plaintext = "Secret GBV incident evidence bytes"u8.ToArray();

        byte[] encrypted = VaultCryptoService.Encrypt(plaintext, key);
        Assert.NotEqual(plaintext, encrypted);

        byte[] decrypted = VaultCryptoService.Decrypt(encrypted, key);
        Assert.Equal(plaintext, decrypted);

        // Tamper one byte in ciphertext
        encrypted[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => VaultCryptoService.Decrypt(encrypted, key));
    }

    [Fact]
    public async Task RealAndDecoyPhotoVaults_AreCompletelyIsolatedAndEncrypted()
    {
        byte[] realPhoto = Encoding.UTF8.GetBytes("REAL-PHOTO-PAYLOAD-123456");
        byte[] decoyPhoto = Encoding.UTF8.GetBytes("DECOY-MEME-PAYLOAD-987654");

        VaultPhotoItem realItem = await _storage.AddPhotoAsync(VaultType.Real, realPhoto, "evidence.jpg", "Incident 1");
        VaultPhotoItem decoyItem = await _storage.AddPhotoAsync(VaultType.Decoy, decoyPhoto, "cat.jpg", "Cute cat");

        Assert.True(File.Exists(Path.Combine(_tempRoot, ".nomedia")));

        // Verify disk file is encrypted and does not contain plaintext marker
        byte[] diskBytes = await File.ReadAllBytesAsync(Path.Combine(_tempRoot, realItem.EncryptedRelativePath));
        Assert.DoesNotContain("REAL-PHOTO-PAYLOAD", Encoding.UTF8.GetString(diskBytes));

        IReadOnlyList<VaultPhotoItem> realList = await _storage.GetPhotosAsync(VaultType.Real);
        IReadOnlyList<VaultPhotoItem> decoyList = await _storage.GetPhotosAsync(VaultType.Decoy);

        Assert.Single(realList);
        Assert.Single(decoyList);
        Assert.Equal(realItem.Id, realList[0].Id);
        Assert.Equal(decoyItem.Id, decoyList[0].Id);

        Assert.Equal(realPhoto, await _storage.ReadPhotoBytesAsync(realList[0]));
        Assert.Equal(decoyPhoto, await _storage.ReadPhotoBytesAsync(decoyList[0]));
    }

    [Fact]
    public async Task SaveRecordingFromFile_EncryptsAudioAndSecurelyDeletesTempFile()
    {
        string tempAudio = Path.Combine(_tempRoot, "temp_rec.m4a");
        Directory.CreateDirectory(_tempRoot);
        byte[] audioSample = Encoding.UTF8.GetBytes("FAKE-AAC-M4A-AUDIO-FRAME-DATA-ABC");
        await File.WriteAllBytesAsync(tempAudio, audioSample);

        DateTimeOffset start = DateTimeOffset.UtcNow.AddSeconds(-18);
        DateTimeOffset end = DateTimeOffset.UtcNow;

        VoiceRecordingItem saved = await _storage.SaveRecordingFromFileAsync(tempAudio, start, end, "Hallway encounter");

        Assert.False(File.Exists(tempAudio));
        Assert.InRange(saved.Duration.TotalSeconds, 17, 19);

        IReadOnlyList<VoiceRecordingItem> recordings = await _storage.GetRecordingsAsync();
        Assert.Single(recordings);
        Assert.Equal("Hallway encounter", recordings[0].Note);

        byte[] decryptedAudio = await _storage.ReadRecordingBytesAsync(recordings[0]);
        Assert.Equal(audioSample, decryptedAudio);

        await _storage.UpdateRecordingNoteAsync(saved.Id, "Updated evidence note");
        recordings = await _storage.GetRecordingsAsync();
        Assert.Equal("Updated evidence note", recordings[0].Note);

        await _storage.DeleteRecordingAsync(saved.Id);
        recordings = await _storage.GetRecordingsAsync();
        Assert.Empty(recordings);
    }

    [Fact]
    public async Task ClearAllVaultData_RemovesAllStoredFiles()
    {
        await _storage.AddPhotoAsync(VaultType.Real, [1, 2, 3, 4], "a.jpg");
        await _storage.AddPhotoAsync(VaultType.Decoy, [5, 6, 7, 8], "b.jpg");
        await _storage.AddRecordingBytesAsync([9, 10, 11], "c.m4a", DateTimeOffset.UtcNow.AddSeconds(-5), DateTimeOffset.UtcNow);

        await _storage.ClearAllVaultDataAsync();

        Assert.False(Directory.Exists(_tempRoot));
        Assert.Empty(await _storage.GetPhotosAsync(VaultType.Real));
        Assert.Empty(await _storage.GetPhotosAsync(VaultType.Decoy));
        Assert.Empty(await _storage.GetRecordingsAsync());
    }

    [Fact]
    public async Task WipeRealVaultOnly_DeletesAllRealFilesWhileLeavingDecoyIntact()
    {
        byte[] realPhotoBytes = Encoding.UTF8.GetBytes("REAL-EVIDENCE-PHOTO");
        byte[] decoyPhotoBytes = Encoding.UTF8.GetBytes("DECOY-VACATION-PHOTO");
        byte[] realAudioBytes = Encoding.UTF8.GetBytes("REAL-COVERT-AUDIO");

        VaultPhotoItem realPhoto = await _storage.AddPhotoAsync(VaultType.Real, realPhotoBytes, "real.jpg", "Sensitive");
        VaultPhotoItem decoyPhoto = await _storage.AddPhotoAsync(VaultType.Decoy, decoyPhotoBytes, "beach.jpg", "Vacation");
        VoiceRecordingItem realRecording = await _storage.AddRecordingBytesAsync(
            realAudioBytes,
            "voice.m4a",
            DateTimeOffset.UtcNow.AddSeconds(-10),
            DateTimeOffset.UtcNow,
            "Evidence audio");

        await _storage.WipeRealVaultOnlyAsync();

        // Real vault directory and encrypted artifacts are completely gone
        Assert.False(Directory.Exists(Path.Combine(_tempRoot, "real")));
        Assert.False(File.Exists(Path.Combine(_tempRoot, realPhoto.EncryptedRelativePath)));
        Assert.False(File.Exists(Path.Combine(_tempRoot, realRecording.EncryptedRelativePath)));
        Assert.Empty(await _storage.GetPhotosAsync(VaultType.Real));
        Assert.Empty(await _storage.GetRecordingsAsync());

        // Decoy vault photos and .nomedia remain completely intact and readable
        Assert.True(File.Exists(Path.Combine(_tempRoot, ".nomedia")));
        IReadOnlyList<VaultPhotoItem> decoyPhotos = await _storage.GetPhotosAsync(VaultType.Decoy);
        Assert.Single(decoyPhotos);
        Assert.Equal(decoyPhoto.Id, decoyPhotos[0].Id);
        Assert.Equal("Vacation", decoyPhotos[0].Caption);
        Assert.Equal(decoyPhotoBytes, await _storage.ReadPhotoBytesAsync(decoyPhotos[0]));
    }

    [Fact]
    public async Task RealPhotoMetadataSidecar_EncryptsDecryptsFormatsAndDeletesWithPhoto()
    {
        string formattedGps = VaultPhotoMetadataFormatter.Format(
            new DateTime(2026, 12, 5, 14, 30, 45),
            9.032000,
            38.746900);
        Assert.Equal("Date: 2026-12-05 | Time: 14:30:45 | Lat: 9.032000 | Lon: 38.746900", formattedGps);

        string formattedFallback = VaultPhotoMetadataFormatter.Format(
            new DateTime(2026, 12, 5, 14, 30, 45),
            null,
            null);
        Assert.Equal("Date: 2026-12-05 | Time: 14:30:45 | Lat: Unknown | Lon: Unknown", formattedFallback);

        VaultPhotoItem realPhoto = await _storage.AddPhotoAsync(VaultType.Real, [1, 2, 3, 4], "cam.jpg");
        VaultPhotoItem decoyPhoto = await _storage.AddPhotoAsync(VaultType.Decoy, [5, 6, 7, 8], "decoy.jpg");

        await _storage.SavePhotoMetadataAsync(realPhoto, formattedGps);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _storage.SavePhotoMetadataAsync(decoyPhoto, formattedGps));

        string metaFullPath = Path.Combine(
            _tempRoot,
            EncryptedVaultStorageService.GetMetadataRelativePath(realPhoto.EncryptedRelativePath));
        Assert.True(File.Exists(metaFullPath));
        Assert.EndsWith("_meta.txt", metaFullPath, StringComparison.Ordinal);

        // Sidecar file on disk must be AES-256-GCM encrypted ("SCV1"), not plaintext
        byte[] encryptedMetaBytes = await File.ReadAllBytesAsync(metaFullPath);
        Assert.Equal("SCV1"u8.ToArray(), encryptedMetaBytes[..4]);
        Assert.DoesNotContain("2026-12-05", Encoding.UTF8.GetString(encryptedMetaBytes));

        Assert.Equal(formattedGps, await _storage.ReadPhotoMetadataAsync(realPhoto));
        Assert.Null(await _storage.ReadPhotoMetadataAsync(decoyPhoto));

        // Deleting photo also securely removes its encrypted _meta.txt sidecar
        await _storage.DeletePhotoAsync(VaultType.Real, realPhoto.Id);
        Assert.False(File.Exists(metaFullPath));
    }

    [Fact]
    public async Task SaveVideoFromFile_EncryptsMp4IntoRealVaultAndSecurelyDeletesTempFile()
    {
        string tempVideo = Path.Combine(_tempRoot, "temp_vid.mp4");
        Directory.CreateDirectory(_tempRoot);
        byte[] mp4Sample = Encoding.UTF8.GetBytes("FAKE-MP4-H264-AAC-VIDEO-STREAM-XYZ");
        await File.WriteAllBytesAsync(tempVideo, mp4Sample);

        DateTimeOffset start = DateTimeOffset.UtcNow.AddSeconds(-12);
        DateTimeOffset end = DateTimeOffset.UtcNow;

        VideoRecordingItem saved = await _storage.SaveVideoFromFileAsync(tempVideo, start, end, "Covert hallway clip");

        Assert.False(File.Exists(tempVideo));
        Assert.EndsWith(".mp4", saved.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.InRange(saved.Duration.TotalSeconds, 11, 13);

        string encryptedFullPath = Path.Combine(_tempRoot, saved.EncryptedRelativePath);
        Assert.True(File.Exists(encryptedFullPath));
        byte[] diskBytes = await File.ReadAllBytesAsync(encryptedFullPath);
        Assert.Equal("SCV1"u8.ToArray(), diskBytes[..4]);
        Assert.DoesNotContain("FAKE-MP4-H264", Encoding.UTF8.GetString(diskBytes));

        IReadOnlyList<VideoRecordingItem> videos = await _storage.GetVideosAsync();
        Assert.Single(videos);
        Assert.Equal(mp4Sample, await _storage.ReadVideoBytesAsync(videos[0]));

        await _storage.UpdateVideoNoteAsync(saved.Id, "Updated video note");
        videos = await _storage.GetVideosAsync();
        Assert.Equal("Updated video note", videos[0].Note);

        await _storage.DeleteVideoAsync(saved.Id);
        Assert.Empty(await _storage.GetVideosAsync());
        Assert.False(File.Exists(encryptedFullPath));
    }

    private sealed class InMemoryKeyProvider(byte[] key) : IVaultKeyProvider
    {
        public Task<byte[]> GetOrCreateMasterKeyAsync() => Task.FromResult(key);
    }
}
