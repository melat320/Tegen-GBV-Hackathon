using Tegen.Core.Models;
using Tegen.Core.Security;
using Tegen.Services;

namespace Tegen.Pages;

public partial class SetupPage : ContentPage
{
    private readonly IAppSettingsService _settingsService;
    private readonly ICovertAudioRecorder _audioRecorder;
    private readonly IStealthCoordinator _stealthCoordinator;
    private readonly IAppSessionCoordinator _sessionCoordinator;
    private readonly PinSecurityService _pinSecurity;

    private int _selectedTapCount = 3;
    private StealthTriggerZone _selectedZone = StealthTriggerZone.AnywhereOnScreen;

    public SetupPage(
        IAppSettingsService settingsService,
        ICovertAudioRecorder audioRecorder,
        IStealthCoordinator stealthCoordinator,
        IAppSessionCoordinator sessionCoordinator,
        PinSecurityService pinSecurity)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _audioRecorder = audioRecorder;
        _stealthCoordinator = stealthCoordinator;
        _sessionCoordinator = sessionCoordinator;
        _pinSecurity = pinSecurity;

        UpdateChipVisuals();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _stealthCoordinator.IsCalculatorScreenActive = false;
        await RefreshMicPermissionLabelAsync();
    }

    private async Task RefreshMicPermissionLabelAsync()
    {
        bool granted = await _audioRecorder.HasMicrophonePermissionAsync();
        if (granted)
        {
            MicPermissionStatusLabel.Text = "Granted (ready for silent recording)";
            MicPermissionStatusLabel.TextColor = Color.FromArgb("#34D399");
            GrantMicBtn.Text = "Granted";
            GrantMicBtn.IsEnabled = false;
        }
        else
        {
            MicPermissionStatusLabel.Text = "Required so recording never prompts on screen";
            MicPermissionStatusLabel.TextColor = Color.FromArgb("#F59E0B");
            GrantMicBtn.Text = "Allow Mic";
            GrantMicBtn.IsEnabled = true;
        }
    }

    private void OnToggleRealPinVisibilityClicked(object? sender, EventArgs e)
    {
        bool show = RealPinEntry.IsPassword;
        RealPinEntry.IsPassword = !show;
        RealPinConfirmEntry.IsPassword = !show;
        ToggleRealPinVisibilityBtn.Text = show ? "Hide" : "Show";
    }

    private void OnToggleDecoyPinVisibilityClicked(object? sender, EventArgs e)
    {
        bool show = DecoyPinEntry.IsPassword;
        DecoyPinEntry.IsPassword = !show;
        DecoyPinConfirmEntry.IsPassword = !show;
        ToggleDecoyPinVisibilityBtn.Text = show ? "Hide" : "Show";
    }

    private void OnTapCountClicked(object? sender, EventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.CommandParameter?.ToString(), out int taps))
        {
            _selectedTapCount = taps;
            UpdateChipVisuals();
        }
    }

    private void OnZoneClicked(object? sender, EventArgs e)
    {
        if (sender is Button btn)
        {
            _selectedZone = btn.CommandParameter?.ToString() == "Display"
                ? StealthTriggerZone.DisplayAreaOnly
                : StealthTriggerZone.AnywhereOnScreen;
            UpdateChipVisuals();
        }
    }

    private async void OnGrantMicrophoneClicked(object? sender, EventArgs e)
    {
        await _audioRecorder.RequestMicrophonePermissionAsync();
        await RefreshMicPermissionLabelAsync();
    }

    private void OnCancelSetupClicked(object? sender, EventArgs e)
    {
        _sessionCoordinator.OpenCalculator();
    }

    private async void OnFinishSetupClicked(object? sender, EventArgs e)
    {
        ErrorLabel.IsVisible = false;

        string realPin = RealPinEntry.Text?.Trim() ?? string.Empty;
        string realConfirm = RealPinConfirmEntry.Text?.Trim() ?? string.Empty;
        string decoyPin = DecoyPinEntry.Text?.Trim() ?? string.Empty;
        string decoyConfirm = DecoyPinConfirmEntry.Text?.Trim() ?? string.Empty;

        if (!PinSecurityService.ValidatePinFormat(realPin, out string? realErr))
        {
            ShowError($"Secret PIN: {realErr}");
            return;
        }

        if (!string.Equals(realPin, realConfirm, StringComparison.Ordinal))
        {
            ShowError("Secret PIN and confirmation do not match.");
            return;
        }

        if (!PinSecurityService.ValidatePinFormat(decoyPin, out string? decoyErr))
        {
            ShowError($"Decoy PIN: {decoyErr}");
            return;
        }

        if (!string.Equals(decoyPin, decoyConfirm, StringComparison.Ordinal))
        {
            ShowError("Decoy PIN and confirmation do not match.");
            return;
        }

        if (string.Equals(realPin, decoyPin, StringComparison.Ordinal))
        {
            ShowError("Secret Vault PIN and Decoy Vault PIN must be different.");
            return;
        }

        FinishSetupBtn.IsEnabled = false;
        FinishSetupBtn.Text = "Securing Vault...";

        try
        {
            PinConfig config = await Task.Run(() => _pinSecurity.CreateInitialPinConfig(realPin, decoyPin));
            await _settingsService.SavePinConfigAsync(config);
            await _settingsService.GetOrCreateMasterKeyAsync();

            var prefs = new StealthShortcutPreferences
            {
                IsEnabled = EnableShortcutSwitch.IsToggled,
                TapCount = _selectedTapCount,
                TriggerZone = _selectedZone,
                MaxInterTapGapMs = 450,
                PostTriggerCooldownMs = 600,
                SubtleHapticFeedback = false,
                AutoLockOnBackground = true
            };
            _settingsService.SaveStealthPreferences(prefs);
            _stealthCoordinator.RefreshPreferences();

            _sessionCoordinator.OpenCalculator();
        }
        catch (Exception ex)
        {
            ShowError($"Setup failed: {ex.Message}");
            FinishSetupBtn.IsEnabled = true;
            FinishSetupBtn.Text = "Save PINs & Open Calculator";
        }
    }

    private void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorLabel.IsVisible = true;
    }

    private void UpdateChipVisuals()
    {
        SetChipStyle(Tap2Btn, _selectedTapCount == 2);
        SetChipStyle(Tap3Btn, _selectedTapCount == 3);
        SetChipStyle(Tap4Btn, _selectedTapCount == 4);
        SetChipStyle(Tap5Btn, _selectedTapCount == 5);

        SetChipStyle(ZoneAnywhereBtn, _selectedZone == StealthTriggerZone.AnywhereOnScreen);
        SetChipStyle(ZoneDisplayBtn, _selectedZone == StealthTriggerZone.DisplayAreaOnly);
    }

    private static void SetChipStyle(Button btn, bool selected)
    {
        btn.BackgroundColor = selected ? Color.FromArgb("#14B8A6") : Color.FromArgb("#242A36");
        btn.TextColor = selected ? Color.FromArgb("#062825") : Color.FromArgb("#CBD5E1");
        btn.FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
    }
}
