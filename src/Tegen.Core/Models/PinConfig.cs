namespace Tegen.Core.Models;

/// <summary>
/// Stores salted PBKDF2 hashes for the real secret vault PIN, decoy vault PIN, and optional panic wipe PIN.
/// Plaintext PINs are never persisted.
/// </summary>
public sealed class PinConfig
{
    public string RealPinSalt { get; set; } = string.Empty;
    public string RealPinHash { get; set; } = string.Empty;
    public string DecoyPinSalt { get; set; } = string.Empty;
    public string DecoyPinHash { get; set; } = string.Empty;
    public string PanicPinSalt { get; set; } = string.Empty;
    public string PanicPinHash { get; set; } = string.Empty;
    public int Iterations { get; set; } = 100_000;

    public bool HasRealPin =>
        !string.IsNullOrWhiteSpace(RealPinSalt) &&
        !string.IsNullOrWhiteSpace(RealPinHash);

    public bool HasDecoyPin =>
        !string.IsNullOrWhiteSpace(DecoyPinSalt) &&
        !string.IsNullOrWhiteSpace(DecoyPinHash);

    public bool HasPanicPin =>
        !string.IsNullOrWhiteSpace(PanicPinSalt) &&
        !string.IsNullOrWhiteSpace(PanicPinHash);

    public bool IsConfigured => HasRealPin || HasDecoyPin;
}
