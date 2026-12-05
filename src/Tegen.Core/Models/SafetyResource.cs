namespace Tegen.Core.Models;

/// <summary>
/// Represents an offline emergency helpline or GBV support resource.
/// </summary>
public sealed record SafetyResource(
    string Name,
    string PhoneNumber,
    string Description);
