using Tegen.Core.Models;
using Tegen.Core.Services;

namespace Tegen.Tests;

public sealed class SafetyResourceProviderTests
{
    [Fact]
    public void GetEmergencyHelplines_ReturnsExpectedOfflineHelplinesWithValidPhoneNumbers()
    {
        IReadOnlyList<SafetyResource> helplines = SafetyResourceProvider.GetEmergencyHelplines();

        Assert.Equal(4, helplines.Count);
        Assert.Contains(helplines, r => r.Name == "Police" && r.PhoneNumber == "991");
        Assert.Contains(helplines, r => r.Name == "Emergency Medical" && r.PhoneNumber == "907");
        Assert.Contains(helplines, r => r.Name == "Ethiopia GBV Hotline" && r.PhoneNumber == "7711");
        Assert.Contains(helplines, r => r.Name == "EWLA Legal Aid" && r.PhoneNumber == "8123");

        foreach (SafetyResource item in helplines)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Name));
            Assert.False(string.IsNullOrWhiteSpace(item.Description));
            Assert.False(string.IsNullOrWhiteSpace(item.PhoneNumber));
            Assert.Equal(item.PhoneNumber.Trim(), item.PhoneNumber);
            Assert.All(item.PhoneNumber, ch => Assert.True(char.IsAsciiDigit(ch)));
        }
    }

    [Fact]
    public void GetSafetyTips_ReturnsExpectedActionableChecklistItems()
    {
        IReadOnlyList<string> tips = SafetyResourceProvider.GetSafetyTips();

        Assert.InRange(tips.Count, 3, 6);
        Assert.All(tips, tip => Assert.False(string.IsNullOrWhiteSpace(tip)));
    }
}
