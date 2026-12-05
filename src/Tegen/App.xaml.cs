using Tegen.Pages;
using Tegen.Services;

namespace Tegen;

public partial class App : Application
{
    private readonly IServiceProvider _services;
    private readonly IAppSessionCoordinator _sessionCoordinator;

    public App(IServiceProvider services, IAppSessionCoordinator sessionCoordinator)
    {
        InitializeComponent();
        _services = services;
        _sessionCoordinator = sessionCoordinator;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        StartupPage startupPage = _services.GetRequiredService<StartupPage>();
        var window = new Window(startupPage);
        window.Stopped += (_, _) => _sessionCoordinator.HandleAppBackgrounded();
        return window;
    }

    protected override void OnSleep()
    {
        base.OnSleep();
        _sessionCoordinator.HandleAppBackgrounded();
    }
}
