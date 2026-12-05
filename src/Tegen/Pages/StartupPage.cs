using Tegen.Services;

namespace Tegen.Pages;

public sealed class StartupPage : ContentPage
{
    private readonly IAppSettingsService _settingsService;
    private readonly IAppSessionCoordinator _sessionCoordinator;
    private bool _navigated;

    public StartupPage(IAppSettingsService settingsService, IAppSessionCoordinator sessionCoordinator)
    {
        _settingsService = settingsService;
        _sessionCoordinator = sessionCoordinator;
        BackgroundColor = Color.FromArgb("#0F1115");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_navigated)
            return;

        _navigated = true;
        bool configured = await _settingsService.IsSetupCompletedAsync();
        if (configured)
            _sessionCoordinator.OpenCalculator();
        else
            _sessionCoordinator.OpenSetup();
    }
}
