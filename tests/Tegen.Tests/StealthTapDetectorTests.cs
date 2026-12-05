using Tegen.Core.Models;
using Tegen.Core.Services;

namespace Tegen.Tests;

public class StealthTapDetectorTests
{
    [Fact]
    public void DefaultTripleTap_TriggersStartAndStopAcrossBursts()
    {
        var detector = new StealthTapDetector();

        // First burst: 3 taps within 450ms gaps
        Assert.False(detector.RegisterTap(1000, isInDisplayArea: false));
        Assert.False(detector.RegisterTap(1200, isInDisplayArea: false));
        Assert.True(detector.RegisterTap(1420, isInDisplayArea: false));

        // Accidental 4th tap within 600ms cooldown is ignored
        Assert.False(detector.RegisterTap(1600, isInDisplayArea: false));

        // Second burst after cooldown stops recording
        Assert.False(detector.RegisterTap(2200, isInDisplayArea: false));
        Assert.False(detector.RegisterTap(2450, isInDisplayArea: false));
        Assert.True(detector.RegisterTap(2700, isInDisplayArea: false));
    }

    [Fact]
    public void SlowTaps_DoNotTriggerShortcut()
    {
        var detector = new StealthTapDetector(new StealthShortcutPreferences
        {
            TapCount = 3,
            MaxInterTapGapMs = 400
        });

        Assert.False(detector.RegisterTap(1000, true));
        Assert.False(detector.RegisterTap(1500, true)); // > 400ms resets count to 1
        Assert.False(detector.RegisterTap(1700, true)); // count = 2
        Assert.True(detector.RegisterTap(1900, true));  // count = 3
    }

    [Fact]
    public void DisplayAreaOnly_IgnoresKeypadTapsAndResetsBurst()
    {
        var detector = new StealthTapDetector(new StealthShortcutPreferences
        {
            TapCount = 3,
            TriggerZone = StealthTriggerZone.DisplayAreaOnly,
            MaxInterTapGapMs = 450
        });

        Assert.False(detector.RegisterTap(1000, isInDisplayArea: true));
        Assert.False(detector.RegisterTap(1150, isInDisplayArea: true));
        // Tap outside display resets the burst
        Assert.False(detector.RegisterTap(1300, isInDisplayArea: false));
        Assert.Equal(0, detector.CurrentTapCount);

        Assert.False(detector.RegisterTap(1400, isInDisplayArea: true));
        Assert.False(detector.RegisterTap(1550, isInDisplayArea: true));
        Assert.True(detector.RegisterTap(1700, isInDisplayArea: true));
    }

    [Fact]
    public void CustomizableTapCountAndDisable_RespectsPreferences()
    {
        var detector = new StealthTapDetector(new StealthShortcutPreferences
        {
            IsEnabled = false,
            TapCount = 4
        });

        Assert.False(detector.RegisterTap(100, true));
        Assert.False(detector.RegisterTap(200, true));
        Assert.False(detector.RegisterTap(300, true));
        Assert.False(detector.RegisterTap(400, true));

        detector.UpdatePreferences(new StealthShortcutPreferences
        {
            IsEnabled = true,
            TapCount = 4,
            MaxInterTapGapMs = 450
        });

        Assert.False(detector.RegisterTap(1000, true));
        Assert.False(detector.RegisterTap(1150, true));
        Assert.False(detector.RegisterTap(1300, true));
        Assert.True(detector.RegisterTap(1450, true));
    }

    [Fact]
    public void PanicTap_TriggersAt10TapsWithoutFalsePositiveOn3TapVoiceShortcut()
    {
        var detector = new StealthTapDetector(new StealthShortcutPreferences
        {
            IsEnabled = true,
            TapCount = 3,
            IsPanicTapEnabled = true,
            PanicTapCount = 10,
            MaxInterTapGapMs = 450,
            PostTriggerCooldownMs = 600
        });

        // 3 rapid taps trigger voice recording only, never panic wipe
        Assert.Equal(StealthTapAction.None, detector.EvaluateTap(1000, isInDisplayArea: false));
        Assert.Equal(StealthTapAction.None, detector.EvaluateTap(1150, isInDisplayArea: false));
        Assert.Equal(StealthTapAction.ToggleVoiceRecording, detector.EvaluateTap(1300, isInDisplayArea: false));
        Assert.Equal(3, detector.CurrentPanicTapCount);

        // Wait past MaxInterTapGapMs so the 3-tap burst does not carry over
        // Then perform 10 rapid taps (including across voice cooldown)
        long t = 2000;
        for (int i = 1; i <= 9; i++)
        {
            StealthTapAction action = detector.EvaluateTap(t, isInDisplayArea: false);
            Assert.NotEqual(StealthTapAction.PanicWipe, action);
            t += 120;
        }

        Assert.Equal(StealthTapAction.PanicWipe, detector.EvaluateTap(t, isInDisplayArea: false));
        Assert.Equal(0, detector.CurrentPanicTapCount);
        Assert.Equal(0, detector.CurrentTapCount);
    }

    [Fact]
    public void PanicTap_ClampsMinimumTo8AndRespectsDisabledAndSpeedWindow()
    {
        var prefs = new StealthShortcutPreferences
        {
            IsEnabled = false,
            IsPanicTapEnabled = true,
            PanicTapCount = 3, // Below minimum 8 -> must clamp to 8
            MaxInterTapGapMs = 300
        };
        var detector = new StealthTapDetector(prefs);

        Assert.Equal(StealthShortcutPreferences.MinPanicTapCount, detector.CurrentPreferences.PanicTapCount);

        // 7 rapid taps must not trigger panic wipe
        long t = 1000;
        for (int i = 1; i <= 7; i++)
        {
            Assert.Equal(StealthTapAction.None, detector.EvaluateTap(t, isInDisplayArea: false));
            t += 100;
        }

        // Slow gap resets panic tap sequence back to 1
        t += 400;
        Assert.Equal(StealthTapAction.None, detector.EvaluateTap(t, isInDisplayArea: false));
        Assert.Equal(1, detector.CurrentPanicTapCount);

        // Disabled by default on fresh preferences
        var defaultDetector = new StealthTapDetector();
        Assert.False(defaultDetector.CurrentPreferences.IsPanicTapEnabled);
        for (int i = 0; i < 12; i++)
        {
            defaultDetector.EvaluateTap(5000 + i * 100, isInDisplayArea: true);
        }
        Assert.Equal(0, defaultDetector.CurrentPanicTapCount);
    }

    [Fact]
    public void HardwareVolumeTap_TriggersStartAndStopAt3TapsRegardlessOfScreenSettings()
    {
        var detector = new StealthTapDetector(new StealthShortcutPreferences
        {
            IsEnabled = true,
            TapCount = 5, // Screen tap set to 5x, hardware Volume Down must still trigger at 3x
            TriggerZone = StealthTriggerZone.DisplayAreaOnly,
            MaxInterTapGapMs = 450,
            PostTriggerCooldownMs = 600
        });

        // First 3 rapid hardware taps -> start recording
        Assert.False(detector.RegisterHardwareTap(1000));
        Assert.False(detector.RegisterHardwareTap(1200));
        Assert.True(detector.RegisterHardwareTap(1400));

        // Accidental 4th tap during 600ms cooldown is ignored
        Assert.False(detector.RegisterHardwareTap(1650));

        // Second 3 rapid hardware taps after cooldown -> stop recording
        Assert.False(detector.RegisterHardwareTap(2100));
        Assert.False(detector.RegisterHardwareTap(2350));
        Assert.True(detector.RegisterHardwareTap(2600));

        // Disabled preferences (e.g. after duress wipe) must not trigger hardware shortcut
        detector.UpdatePreferences(new StealthShortcutPreferences { IsEnabled = false });
        Assert.False(detector.RegisterHardwareTap(4000));
        Assert.False(detector.RegisterHardwareTap(4150));
        Assert.False(detector.RegisterHardwareTap(4300));
    }

    [Fact]
    public void VolumeTripleTapDetector_TriggersOnThreePressesWithin1000MsAndSlidesWindow()
    {
        var detector = new VolumeTripleTapDetector(windowMs: 1000, cooldownMs: 600);

        // 3 presses within 1000ms (1000 -> 1900) triggers on the 3rd press
        Assert.False(detector.RegisterPress(1000));
        Assert.False(detector.RegisterPress(1450));
        Assert.True(detector.RegisterPress(1900));

        // Cooldown ignores immediate extra press
        Assert.False(detector.RegisterPress(2100));

        // 3 presses spanning > 1000ms (3000 -> 3600 -> 4100) does not trigger on 3rd,
        // slides window to (3600, 4100) so 4th press at 4500 triggers (4500 - 3600 = 900ms)
        Assert.False(detector.RegisterPress(3000));
        Assert.False(detector.RegisterPress(3600));
        Assert.False(detector.RegisterPress(4100));
        Assert.True(detector.RegisterPress(4500));
    }
}
