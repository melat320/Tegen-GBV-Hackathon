using System.Security.Cryptography;
using System.Text;
using Tegen.Core.Models;

namespace Tegen.Core.Security;

/// <summary>
/// Validates, hashes, and verifies real and decoy vault PINs using PBKDF2-SHA256.
/// </summary>
public sealed class PinSecurityService
{
    public const int MinPinLength = 4;
    public const int MaxPinLength = 8;
    public const int DefaultIterations = 100_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public static bool ValidatePinFormat(string? pin, out string? error)
    {
        if (string.IsNullOrEmpty(pin))
        {
            error = "PIN cannot be empty.";
            return false;
        }

        if (pin.Length < MinPinLength || pin.Length > MaxPinLength)
        {
            error = $"PIN must be between {MinPinLength} and {MaxPinLength} digits.";
            return false;
        }

        foreach (char ch in pin)
        {
            if (ch < '0' || ch > '9')
            {
                error = "PIN must contain digits (0-9) only.";
                return false;
            }
        }

        error = null;
        return true;
    }

    public PinConfig CreateInitialPinConfig(string realPin, string decoyPin)
    {
        if (!ValidatePinFormat(realPin, out string? realError))
            throw new ArgumentException(realError, nameof(realPin));

        if (!ValidatePinFormat(decoyPin, out string? decoyError))
            throw new ArgumentException(decoyError, nameof(decoyPin));

        if (string.Equals(realPin, decoyPin, StringComparison.Ordinal))
            throw new ArgumentException("Secret Vault PIN and Decoy Vault PIN must be different.", nameof(decoyPin));

        (string realSalt, string realHash) = HashPin(realPin, DefaultIterations);
        (string decoySalt, string decoyHash) = HashPin(decoyPin, DefaultIterations);

        return new PinConfig
        {
            RealPinSalt = realSalt,
            RealPinHash = realHash,
            DecoyPinSalt = decoySalt,
            DecoyPinHash = decoyHash,
            Iterations = DefaultIterations
        };
    }

    public PinConfig UpdateRealPin(PinConfig existing, string newRealPin)
    {
        ArgumentNullException.ThrowIfNull(existing);
        if (!ValidatePinFormat(newRealPin, out string? error))
            throw new ArgumentException(error, nameof(newRealPin));

        int iterations = existing.Iterations > 0 ? existing.Iterations : DefaultIterations;

        if (existing.HasDecoyPin && VerifyHash(newRealPin, existing.DecoyPinSalt, existing.DecoyPinHash, iterations))
            throw new ArgumentException("Secret PIN cannot be the same as the Decoy PIN.", nameof(newRealPin));

        if (existing.HasPanicPin && VerifyHash(newRealPin, existing.PanicPinSalt, existing.PanicPinHash, iterations))
            throw new ArgumentException("Secret PIN cannot be the same as the Panic Wipe PIN.", nameof(newRealPin));

        (string salt, string hash) = HashPin(newRealPin, iterations);

        return new PinConfig
        {
            RealPinSalt = salt,
            RealPinHash = hash,
            DecoyPinSalt = existing.DecoyPinSalt,
            DecoyPinHash = existing.DecoyPinHash,
            PanicPinSalt = existing.PanicPinSalt,
            PanicPinHash = existing.PanicPinHash,
            Iterations = iterations
        };
    }

    public PinConfig UpdateDecoyPin(PinConfig existing, string newDecoyPin)
    {
        ArgumentNullException.ThrowIfNull(existing);
        if (!ValidatePinFormat(newDecoyPin, out string? error))
            throw new ArgumentException(error, nameof(newDecoyPin));

        int iterations = existing.Iterations > 0 ? existing.Iterations : DefaultIterations;

        if (existing.HasRealPin && VerifyHash(newDecoyPin, existing.RealPinSalt, existing.RealPinHash, iterations))
            throw new ArgumentException("Decoy PIN cannot be the same as the Secret PIN.", nameof(newDecoyPin));

        if (existing.HasPanicPin && VerifyHash(newDecoyPin, existing.PanicPinSalt, existing.PanicPinHash, iterations))
            throw new ArgumentException("Decoy PIN cannot be the same as the Panic Wipe PIN.", nameof(newDecoyPin));

        (string salt, string hash) = HashPin(newDecoyPin, iterations);

        return new PinConfig
        {
            RealPinSalt = existing.RealPinSalt,
            RealPinHash = existing.RealPinHash,
            DecoyPinSalt = salt,
            DecoyPinHash = hash,
            PanicPinSalt = existing.PanicPinSalt,
            PanicPinHash = existing.PanicPinHash,
            Iterations = iterations
        };
    }

    public PinConfig SetPanicPin(PinConfig existing, string newPanicPin)
    {
        ArgumentNullException.ThrowIfNull(existing);
        if (!ValidatePinFormat(newPanicPin, out string? error))
            throw new ArgumentException(error, nameof(newPanicPin));

        int iterations = existing.Iterations > 0 ? existing.Iterations : DefaultIterations;

        if (existing.HasRealPin && VerifyHash(newPanicPin, existing.RealPinSalt, existing.RealPinHash, iterations))
            throw new ArgumentException("Panic Wipe PIN cannot be the same as the Secret PIN.", nameof(newPanicPin));

        if (existing.HasDecoyPin && VerifyHash(newPanicPin, existing.DecoyPinSalt, existing.DecoyPinHash, iterations))
            throw new ArgumentException("Panic Wipe PIN cannot be the same as the Decoy PIN.", nameof(newPanicPin));

        (string salt, string hash) = HashPin(newPanicPin, iterations);

        return new PinConfig
        {
            RealPinSalt = existing.RealPinSalt,
            RealPinHash = existing.RealPinHash,
            DecoyPinSalt = existing.DecoyPinSalt,
            DecoyPinHash = existing.DecoyPinHash,
            PanicPinSalt = salt,
            PanicPinHash = hash,
            Iterations = iterations
        };
    }

    public PinConfig ClearPanicPin(PinConfig existing)
    {
        ArgumentNullException.ThrowIfNull(existing);

        return new PinConfig
        {
            RealPinSalt = existing.RealPinSalt,
            RealPinHash = existing.RealPinHash,
            DecoyPinSalt = existing.DecoyPinSalt,
            DecoyPinHash = existing.DecoyPinHash,
            PanicPinSalt = string.Empty,
            PanicPinHash = string.Empty,
            Iterations = existing.Iterations > 0 ? existing.Iterations : DefaultIterations
        };
    }

    /// <summary>
    /// Clears Real and Panic PIN hashes after a duress wipe while preserving the Decoy PIN
    /// so the app stays in Decoy-only plausible-deniability mode.
    /// </summary>
    public PinConfig ClearRealAndPanicPinsForDuress(PinConfig existing)
    {
        ArgumentNullException.ThrowIfNull(existing);

        return new PinConfig
        {
            RealPinSalt = string.Empty,
            RealPinHash = string.Empty,
            DecoyPinSalt = existing.DecoyPinSalt,
            DecoyPinHash = existing.DecoyPinHash,
            PanicPinSalt = string.Empty,
            PanicPinHash = string.Empty,
            Iterations = existing.Iterations > 0 ? existing.Iterations : DefaultIterations
        };
    }

    public VaultType Authenticate(string? candidatePin, PinConfig? config)
    {
        if (config is null || !config.IsConfigured)
            return VaultType.None;

        if (!ValidatePinFormat(candidatePin, out _))
            return VaultType.None;

        int iterations = config.Iterations > 0 ? config.Iterations : DefaultIterations;

        if (config.HasRealPin && VerifyHash(candidatePin!, config.RealPinSalt, config.RealPinHash, iterations))
            return VaultType.Real;

        if (config.HasDecoyPin && VerifyHash(candidatePin!, config.DecoyPinSalt, config.DecoyPinHash, iterations))
            return VaultType.Decoy;

        if (config.HasPanicPin && VerifyHash(candidatePin!, config.PanicPinSalt, config.PanicPinHash, iterations))
            return VaultType.PanicWipe;

        return VaultType.None;
    }

    private static (string SaltBase64, string HashBase64) HashPin(string pin, int iterations)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] pinBytes = Encoding.UTF8.GetBytes(pin);
        try
        {
            byte[] hash = Rfc2898DeriveBytes.Pbkdf2(pinBytes, salt, iterations, HashAlgorithmName.SHA256, HashBytes);
            return (Convert.ToBase64String(salt), Convert.ToBase64String(hash));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pinBytes);
        }
    }

    private static bool VerifyHash(string candidatePin, string saltBase64, string expectedHashBase64, int iterations)
    {
        byte[] salt;
        byte[] expectedHash;
        try
        {
            salt = Convert.FromBase64String(saltBase64);
            expectedHash = Convert.FromBase64String(expectedHashBase64);
        }
        catch (FormatException)
        {
            return false;
        }

        byte[] pinBytes = Encoding.UTF8.GetBytes(candidatePin);
        try
        {
            byte[] candidateHash = Rfc2898DeriveBytes.Pbkdf2(pinBytes, salt, iterations, HashAlgorithmName.SHA256, expectedHash.Length);
            return CryptographicOperations.FixedTimeEquals(candidateHash, expectedHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pinBytes);
        }
    }
}
