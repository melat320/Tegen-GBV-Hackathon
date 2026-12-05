using Microsoft.Extensions.Logging;
using Tegen.Controls;
using Tegen.Core.Security;
using Tegen.Core.Services;
using Tegen.Pages;
using Tegen.Services;

#if ANDROID
using Tegen.Platforms.Android;
#endif

namespace Tegen;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureMauiHandlers(handlers =>
            {
#if ANDROID
                handlers.AddHandler<VaultVideoPlayerView, VaultVideoPlayerViewHandler>();
#endif
            })
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

        // Core security & domain services
        builder.Services.AddSingleton<PinSecurityService>();
        builder.Services.AddSingleton<BackupService>();
        builder.Services.AddSingleton<HttpClient>();
        builder.Services.AddSingleton<SosAlertService>();
        builder.Services.AddSingleton<IAppSettingsService, MauiAppSettingsService>();
        builder.Services.AddSingleton<IVaultKeyProvider>(sp => sp.GetRequiredService<IAppSettingsService>());
        builder.Services.AddSingleton<IVaultStorageService>(sp =>
        {
            string vaultRoot = Path.Combine(FileSystem.AppDataDirectory, "vault_data");
            return new EncryptedVaultStorageService(vaultRoot, sp.GetRequiredService<IVaultKeyProvider>());
        });

        // Platform audio & security services
#if ANDROID
        builder.Services.AddSingleton<ICovertAudioRecorder, AndroidCovertAudioRecorder>();
        builder.Services.AddTransient<IAudioPlayerService, AndroidAudioPlayerService>();
        builder.Services.AddSingleton<IPlatformSecurityService, AndroidPlatformSecurityService>();
#endif

        // Stealth coordinator & session router
        builder.Services.AddSingleton<IStealthCoordinator, StealthCoordinator>();
        builder.Services.AddSingleton<IAppSessionCoordinator, AppSessionCoordinator>();
        builder.Services.AddSingleton<IFactoryResetPlatformActions, MauiFactoryResetPlatformActions>();
        builder.Services.AddSingleton<FactoryResetService>();

        // Pages
        builder.Services.AddTransient<StartupPage>();
        builder.Services.AddTransient<SetupPage>();
        builder.Services.AddTransient<CalculatorPage>();
        builder.Services.AddTransient<RealVaultPage>();
        builder.Services.AddTransient<DecoyVaultPage>();

        return builder.Build();
    }
}
