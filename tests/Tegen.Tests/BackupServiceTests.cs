using System.IO.Compression;
using System.Text;
using Tegen.Core.Models;
using Tegen.Core.Security;
using Tegen.Core.Services;

namespace Tegen.Tests;

public sealed class BackupServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public BackupServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"TegenBackupTests_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public void GenerateHarmlessBackupFileName_UsesHarmlessDeviceBackupName()
    {
        string name = BackupService.GenerateHarmlessBackupFileName(new DateTimeOffset(2026, 12, 5, 11, 30, 0, TimeSpan.Zero));

        Assert.StartsWith("Device_Backup_", name);
        Assert.EndsWith(".zip", name);
        Assert.DoesNotContain("Vault", name, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Evidence", name, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Tegen", name, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportEncryptedBackupAsync_ZipsRealVaultAsIsWithoutDecryptingOrIncludingDecoy()
    {
        byte[] key = VaultCryptoService.GenerateMasterKey();
        string vaultRoot = Path.Combine(_tempRoot, "vault_data");
        var storage = new EncryptedVaultStorageService(vaultRoot, new InMemoryKeyProvider(key));

        VaultPhotoItem realPhoto = await storage.AddPhotoAsync(VaultType.Real, Encoding.UTF8.GetBytes("TOP-SECRET-BYTES"), "secret.jpg");
        await storage.AddPhotoAsync(VaultType.Decoy, Encoding.UTF8.GetBytes("DECOY-BYTES"), "cat.jpg");

        string realDir = Path.Combine(vaultRoot, "real");
        string zipPath = Path.Combine(_tempRoot, "out", BackupService.GenerateHarmlessBackupFileName());
        var backupService = new BackupService();

        string resultPath = await backupService.ExportEncryptedBackupAsync(realDir, zipPath);

        Assert.Equal(zipPath, resultPath);
        Assert.True(File.Exists(zipPath));

        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        Assert.Contains(archive.Entries, e => e.FullName.EndsWith($"{realPhoto.Id}.scv", StringComparison.Ordinal));
        Assert.Contains(archive.Entries, e => e.FullName.EndsWith("index.scv", StringComparison.Ordinal));
        Assert.DoesNotContain(archive.Entries, e => e.FullName.Contains("decoy", StringComparison.OrdinalIgnoreCase));

        // Verify zipped photo entry remains AES-256-GCM encrypted (starts with "SCV1" and contains no plaintext)
        ZipArchiveEntry photoEntry = archive.Entries.First(e => e.FullName.EndsWith($"{realPhoto.Id}.scv", StringComparison.Ordinal));
        using Stream entryStream = photoEntry.Open();
        using var ms = new MemoryStream();
        await entryStream.CopyToAsync(ms);
        byte[] zippedBytes = ms.ToArray();

        Assert.Equal("SCV1"u8.ToArray(), zippedBytes[..4]);
        Assert.DoesNotContain("TOP-SECRET-BYTES", Encoding.UTF8.GetString(zippedBytes));
    }

    [Fact]
    public async Task ExportEncryptedBackupAsync_ThrowsWhenRealDirectoryIsMissing()
    {
        var backupService = new BackupService();
        string missingDir = Path.Combine(_tempRoot, "nonexistent_real");
        string zipPath = Path.Combine(_tempRoot, "out.zip");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            backupService.ExportEncryptedBackupAsync(missingDir, zipPath));
    }

    private sealed class InMemoryKeyProvider(byte[] key) : IVaultKeyProvider
    {
        public Task<byte[]> GetOrCreateMasterKeyAsync() => Task.FromResult(key);
    }
}
