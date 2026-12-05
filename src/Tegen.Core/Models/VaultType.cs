namespace Tegen.Core.Models;

/// <summary>
/// Identifies which vault a PIN or stored item belongs to.
/// </summary>
public enum VaultType
{
    None = 0,
    Real = 1,
    Decoy = 2,
    PanicWipe = 3
}
