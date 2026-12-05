using Tegen.Core.Models;

namespace Tegen.Core.Services;

/// <summary>
/// Provides offline-first emergency helplines and actionable safety checklist tips for the Secret Vault.
/// Makes zero network requests.
/// </summary>
public static class SafetyResourceProvider
{
    private static readonly IReadOnlyList<SafetyResource> EmergencyHelplines =
    [
        new SafetyResource("Police", "991", "National police emergency response."),
        new SafetyResource("Emergency Medical", "907", "Ambulance and urgent medical assistance."),
        new SafetyResource("Ethiopia GBV Hotline", "7711", "Confidential gender-based violence support and crisis counseling."),
        new SafetyResource("EWLA Legal Aid", "8123", "Ethiopian Women Lawyers Association free legal aid and guidance.")
    ];

    private static readonly IReadOnlyList<string> SafetyTips =
    [
        "Keep your phone charged and carry a backup battery or cable when possible.",
        "Memorize a safe place to go and at least one trusted contact's phone number.",
        "Keep essential IDs, keys, and emergency cash in a discreet, easy-to-grab place.",
        "Agree on a quiet code word with a trusted friend or relative to signal you need help."
    ];

    public static IReadOnlyList<SafetyResource> GetEmergencyHelplines() => EmergencyHelplines;

    public static IReadOnlyList<string> GetSafetyTips() => SafetyTips;
}
