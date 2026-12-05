using System.IO.Compression;

namespace Tegen.Core.Services;

/// <summary>
/// Compresses the already AES-256-GCM encrypted Real Vault directory into a harmlessly named ZIP archive.
/// Files remain encrypted at rest inside the archive and are never decrypted during backup.
/// </summary>
public sealed class BackupService
{
    public static string GenerateHarmlessBackupFileName(DateTimeOffset? timestamp = null)
    {
        DateTimeOffset local = (timestamp ?? DateTimeOffset.Now).ToLocalTime();
        return $"Device_Backup_{local:yyyyMMdd_HHmmss}.zip";
    }

    public async Task<string> ExportEncryptedBackupAsync(
        string realDirectoryPath,
        string destinationZipPath,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(realDirectoryPath))
            throw new ArgumentException("Real vault directory path is required.", nameof(realDirectoryPath));

        if (string.IsNullOrWhiteSpace(destinationZipPath))
            throw new ArgumentException("Destination zip path is required.", nameof(destinationZipPath));

        if (!Directory.Exists(realDirectoryPath) ||
            !Directory.EnumerateFiles(realDirectoryPath, "*", SearchOption.AllDirectories).Any())
        {
            throw new InvalidOperationException("There are no encrypted photos or recordings in the Secret Vault to back up.");
        }

        string? parentDir = Path.GetDirectoryName(destinationZipPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
            Directory.CreateDirectory(parentDir);

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (File.Exists(destinationZipPath))
                File.Delete(destinationZipPath);

            ZipFile.CreateFromDirectory(
                realDirectoryPath,
                destinationZipPath,
                CompressionLevel.Optimal,
                includeBaseDirectory: false);
        }, cancellationToken).ConfigureAwait(false);

        return destinationZipPath;
    }
}
