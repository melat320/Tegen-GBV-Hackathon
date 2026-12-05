using System.Security.Cryptography;

namespace Tegen.Core.Security;

/// <summary>
/// Provides authenticated AES-256-GCM encryption at rest for vault photos, audio evidence, and indexes.
/// Payload layout: [Magic(4): "SCV1"][Nonce(12)][Tag(16)][Ciphertext(N)].
/// </summary>
public static class VaultCryptoService
{
    public const int KeySizeBytes = 32;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private static readonly byte[] Magic = "SCV1"u8.ToArray();

    public static byte[] GenerateMasterKey() => RandomNumberGenerator.GetBytes(KeySizeBytes);

    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key)
    {
        ValidateKey(key);

        byte[] output = new byte[Magic.Length + NonceSizeBytes + TagSizeBytes + plaintext.Length];
        Magic.CopyTo(output.AsSpan(0, Magic.Length));

        Span<byte> nonce = output.AsSpan(Magic.Length, NonceSizeBytes);
        RandomNumberGenerator.Fill(nonce);

        Span<byte> tag = output.AsSpan(Magic.Length + NonceSizeBytes, TagSizeBytes);
        Span<byte> ciphertext = output.AsSpan(Magic.Length + NonceSizeBytes + TagSizeBytes);

        using var aes = new AesGcm(key, TagSizeBytes);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, Magic);

        return output;
    }

    public static byte[] Decrypt(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> key)
    {
        ValidateKey(key);

        int headerSize = Magic.Length + NonceSizeBytes + TagSizeBytes;
        if (payload.Length < headerSize)
            throw new CryptographicException("Encrypted vault payload is truncated or invalid.");

        if (!payload[..Magic.Length].SequenceEqual(Magic))
            throw new CryptographicException("Encrypted vault payload has an unrecognized header.");

        ReadOnlySpan<byte> nonce = payload.Slice(Magic.Length, NonceSizeBytes);
        ReadOnlySpan<byte> tag = payload.Slice(Magic.Length + NonceSizeBytes, TagSizeBytes);
        ReadOnlySpan<byte> ciphertext = payload[headerSize..];

        byte[] plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, TagSizeBytes);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, Magic);

        return plaintext;
    }

    public static async Task EncryptBytesToFileAsync(
        byte[] plaintext,
        string destinationPath,
        byte[] key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        string? directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        byte[] encrypted = Encrypt(plaintext, key);
        await File.WriteAllBytesAsync(destinationPath, encrypted, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<byte[]> DecryptFileToBytesAsync(
        string encryptedPath,
        byte[] key,
        CancellationToken cancellationToken = default)
    {
        byte[] payload = await File.ReadAllBytesAsync(encryptedPath, cancellationToken).ConfigureAwait(false);
        return Decrypt(payload, key);
    }

    public static void SecureDeleteFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            long length = new FileInfo(path).Length;
            if (length > 0 && length <= 32 * 1024 * 1024)
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
                byte[] zeros = new byte[Math.Min(8192, (int)length)];
                long remaining = length;
                while (remaining > 0)
                {
                    int chunk = (int)Math.Min(zeros.Length, remaining);
                    fs.Write(zeros, 0, chunk);
                    remaining -= chunk;
                }
                fs.Flush(flushToDisk: true);
            }
        }
        catch
        {
            // Best-effort overwrite before removal.
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch
            {
                // Ignore if already deleted or locked.
            }
        }
    }

    private static void ValidateKey(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySizeBytes)
            throw new ArgumentException($"Vault encryption key must be {KeySizeBytes} bytes.", nameof(key));
    }
}
