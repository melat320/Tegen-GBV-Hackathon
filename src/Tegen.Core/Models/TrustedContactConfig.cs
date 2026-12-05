namespace Tegen.Core.Models;

/// <summary>
/// Configuration for covert trusted-contact SOS alerts sent via the cloud gateway.
/// </summary>
public sealed class TrustedContactConfig
{
    public const string DefaultTriggerCode = "1111";
    public const string DefaultCustomMessage = "SOS: I need help urgently. Please check my location.";

    public bool IsEnabled { get; set; } = false;
    public string PhoneNumber { get; set; } = string.Empty;
    public string CustomMessage { get; set; } = DefaultCustomMessage;
    public string TriggerCode { get; set; } = DefaultTriggerCode;

    public bool IsConfigured =>
        IsEnabled &&
        !string.IsNullOrWhiteSpace(PhoneNumber);
}
