using Tegen.Core.Models;
using Tegen.Core.Security;
using Tegen.Core.Services;
using Tegen.Services;

namespace Tegen.Pages;

public partial class CalculatorPage : ContentPage
{
    private readonly CalculatorEngine _engine = new();
    private readonly ResetTapDetector _resetTapDetector = new();
    private readonly IAppSettingsService _settingsService;
    private readonly IStealthCoordinator _stealthCoordinator;
    private readonly IAppSessionCoordinator _sessionCoordinator;
    private readonly PinSecurityService _pinSecurity;
    private readonly FactoryResetService _factoryResetService;

    private PinConfig? _cachedPinConfig;
    private TrustedContactConfig? _cachedSosConfig;
    private CancellationTokenSource? _stealthActivationCts;
    private bool _isAuthenticating;
    private bool _isResetting;

    public CalculatorPage(
        IAppSettingsService settingsService,
        IStealthCoordinator stealthCoordinator,
        IAppSessionCoordinator sessionCoordinator,
        PinSecurityService pinSecurity,
        FactoryResetService factoryResetService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _stealthCoordinator = stealthCoordinator;
        _sessionCoordinator = sessionCoordinator;
        _pinSecurity = pinSecurity;
        _factoryResetService = factoryResetService;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _engine.ClearAll();
        _resetTapDetector.Reset();
        _isResetting = false;
        RefreshDisplay();

        // Strictly reset and disable screen tap detection on page load to ignore launch/transition taps.
        _stealthActivationCts?.Cancel();
        _stealthActivationCts?.Dispose();
        _stealthActivationCts = new CancellationTokenSource();
        CancellationToken activationToken = _stealthActivationCts.Token;

        _stealthCoordinator.IsCalculatorScreenActive = false;
        _stealthCoordinator.RefreshPreferences();
        _stealthCoordinator.ResetTapDetector();
        UpdateDisplayBoundary();

        _cachedSosConfig = _settingsService.GetTrustedContactConfig();
        _cachedPinConfig = await _settingsService.GetPinConfigAsync();

        try
        {
            await Task.Delay(500, activationToken);
            if (!activationToken.IsCancellationRequested)
            {
                _stealthCoordinator.ResetTapDetector();
                _stealthCoordinator.IsCalculatorScreenActive = true;
            }
        }
        catch (TaskCanceledException)
        {
        }
    }

    protected override void OnDisappearing()
    {
        _stealthActivationCts?.Cancel();
        _stealthCoordinator.IsCalculatorScreenActive = false;
        _stealthCoordinator.ResetTapDetector();
        base.OnDisappearing();
    }

    private void OnDisplayAreaSizeChanged(object? sender, EventArgs e)
    {
        UpdateDisplayBoundary();
    }

    private void OnDisplayAreaTapped(object? sender, TappedEventArgs e)
    {
        if (!ReferenceEquals(sender, DisplayArea) || !_stealthCoordinator.IsCalculatorScreenActive)
            return;

        _stealthCoordinator.OnScreenTap(0, 0);
    }

    private void OnDummyToolbarIconTapped(object? sender, TappedEventArgs e)
    {
#if ANDROID
        global::Android.Widget.Toast.MakeText(
            global::Android.App.Application.Context,
            "Coming soon",
            global::Android.Widget.ToastLength.Short)?.Show();
#endif
    }

    private async void OnHistoryIconTapped(object? sender, TappedEventArgs e)
    {
        if (_isResetting)
            return;

        if (_resetTapDetector.RegisterTap())
        {
            _isResetting = true;
            try
            {
                _cachedPinConfig = null;
                await _factoryResetService.PerformFullResetAsync();
            }
            catch
            {
                _isResetting = false;
            }
        }
    }

    private void UpdateDisplayBoundary()
    {
#if ANDROID
        if (DisplayArea.Handler?.PlatformView is global::Android.Views.View nativeView && nativeView.Height > 0)
        {
            int[] loc = new int[2];
            nativeView.GetLocationOnScreen(loc);
            _stealthCoordinator.DisplayAreaBottomPx = loc[1] + nativeView.Height;
            return;
        }
#endif
        if (DisplayArea.Height > 0)
        {
            double density = DeviceDisplay.MainDisplayInfo.Density;
            _stealthCoordinator.DisplayAreaBottomPx = (DisplayArea.Y + DisplayArea.Height) * density;
        }
    }

    private void OnDigitClicked(object? sender, EventArgs e)
    {
        if (sender is Button btn && btn.CommandParameter is string s && s.Length == 1)
        {
            _engine.InputDigit(s[0]);
            RefreshDisplay();
        }
    }

    private void OnDecimalClicked(object? sender, EventArgs e)
    {
        _engine.InputDecimal();
        RefreshDisplay();
    }

    private void OnClearClicked(object? sender, EventArgs e)
    {
        _engine.ClearAll();
        RefreshDisplay();
    }

    private void OnToggleSignClicked(object? sender, EventArgs e)
    {
        _engine.ToggleSign();
        RefreshDisplay();
    }

    private void OnPercentClicked(object? sender, EventArgs e)
    {
        _engine.ApplyPercent();
        RefreshDisplay();
    }

    private void OnBackspaceClicked(object? sender, EventArgs e)
    {
        _engine.Backspace();
        RefreshDisplay();
    }

    private void OnOperatorClicked(object? sender, EventArgs e)
    {
        if (sender is Button btn && Enum.TryParse<CalculatorOperator>(btn.CommandParameter?.ToString(), out var op))
        {
            _engine.SetOperator(op);
            RefreshDisplay();
        }
    }

    private async void OnEqualsClicked(object? sender, EventArgs e)
    {
        if (_isAuthenticating)
            return;

        if (_engine.CanEvaluateAsPin)
        {
            string candidate = _engine.PinCandidate;
            _cachedPinConfig ??= await _settingsService.GetPinConfigAsync();

            if (_cachedPinConfig is not null && _cachedPinConfig.IsConfigured)
            {
                _isAuthenticating = true;
                try
                {
                    VaultType matched = await Task.Run(() => _pinSecurity.Authenticate(candidate, _cachedPinConfig));
                    if (matched == VaultType.PanicWipe)
                    {
                        _stealthActivationCts?.Cancel();
                        _stealthCoordinator.IsCalculatorScreenActive = false;
                        _stealthCoordinator.ResetTapDetector();
                        _cachedPinConfig = null;
                        _engine.ClearAll();
                        RefreshDisplay();
                        await _sessionCoordinator.ExecutePanicWipeAsync();
                        return;
                    }

                    if (matched is VaultType.Real or VaultType.Decoy)
                    {
                        _stealthActivationCts?.Cancel();
                        _stealthCoordinator.IsCalculatorScreenActive = false;
                        _stealthCoordinator.ResetTapDetector();
                        _engine.ClearAll();
                        RefreshDisplay();
                        _sessionCoordinator.OpenVault(matched);
                        return;
                    }
                }
                finally
                {
                    _isAuthenticating = false;
                }
            }

            _cachedSosConfig ??= _settingsService.GetTrustedContactConfig();
            if (_cachedSosConfig.IsConfigured &&
                string.Equals(candidate, _cachedSosConfig.TriggerCode, StringComparison.Ordinal))
            {
                _engine.ClearAll();
                RefreshDisplay();
                _ = TriggerSosAsync();
                return;
            }
        }

        _engine.Evaluate();
        RefreshDisplay();
    }

    public static Task<bool> TriggerSosAsync() => StealthShortcutManager.TriggerSosAsync();

    private void RefreshDisplay()
    {
        string text = _engine.DisplayText;
        DisplayLabel.Text = text;
        ExpressionLabel.Text = _engine.ExpressionText;

        DisplayLabel.FontSize = text.Length switch
        {
            <= 8 => 58,
            <= 11 => 46,
            _ => 36
        };
    }
}
