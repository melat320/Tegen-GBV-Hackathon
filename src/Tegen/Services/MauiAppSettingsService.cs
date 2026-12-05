using System.Text.Json;
using Tegen.Core.Models;
using Tegen.Core.Security;

namespace Tegen.Services;

public sealed class MauiAppSettingsService : IAppSettingsService
{
    private const string PinConfigStorageKey = "tegen_pin_config_v1";
    private const string MasterKeyStorageKey = "tegen_master_key_v1";
    private const string StealthPrefsKey = "tegen_stealth_prefs_v1";
    private const string TrustedContactKey = "tegen_trusted_contact_v1";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SemaphoreSlim _keyLock = new(1, 1);
    private byte[]? _cachedKey;

    public async Task<bool> IsSetupCompletedAsync()
    {
        PinConfig? config = await GetPinConfigAsync().ConfigureAwait(false);
        return config?.IsConfigured == true;
    }

    public async Task<PinConfig?> GetPinConfigAsync()
    {
        try
        {
            string? json = await SecureStorage.Default.GetAsync(PinConfigStorageKey).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            return JsonSerializer.Deserialize<PinConfig>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public async Task SavePinConfigAsync(PinConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        string json = JsonSerializer.Serialize(config, JsonOptions);
        await SecureStorage.Default.SetAsync(PinConfigStorageKey, json).ConfigureAwait(false);
    }

    public async Task<byte[]> GetOrCreateMasterKeyAsync()
    {
        if (_cachedKey is not null)
            return _cachedKey;

        await _keyLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_cachedKey is not null)
                return _cachedKey;

            string? existing = await SecureStorage.Default.GetAsync(MasterKeyStorageKey).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(existing))
            {
                byte[] decoded = Convert.FromBase64String(existing);
                if (decoded.Length == VaultCryptoService.KeySizeBytes)
                {
                    _cachedKey = decoded;
                    return _cachedKey;
                }
            }

            byte[] created = VaultCryptoService.GenerateMasterKey();
            await SecureStorage.Default.SetAsync(MasterKeyStorageKey, Convert.ToBase64String(created)).ConfigureAwait(false);
            _cachedKey = created;
            return _cachedKey;
        }
        finally
        {
            _keyLock.Release();
        }
    }

    public StealthShortcutPreferences GetStealthPreferences()
    {
        string? json = Preferences.Default.Get<string?>(StealthPrefsKey, null);
        if (string.IsNullOrWhiteSpace(json))
            return new StealthShortcutPreferences();

        try
        {
            StealthShortcutPreferences prefs = JsonSerializer.Deserialize<StealthShortcutPreferences>(json, JsonOptions)
                ?? new StealthShortcutPreferences();
            prefs.Normalize();
            return prefs;
        }
        catch
        {
            return new StealthShortcutPreferences();
        }
    }

    public void SaveStealthPreferences(StealthShortcutPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        preferences.Normalize();
        string json = JsonSerializer.Serialize(preferences, JsonOptions);
        Preferences.Default.Set(StealthPrefsKey, json);
    }

    public TrustedContactConfig GetTrustedContactConfig()
    {
        string? json = Preferences.Default.Get<string?>(TrustedContactKey, null);
        if (string.IsNullOrWhiteSpace(json))
            return new TrustedContactConfig();

        try
        {
            return JsonSerializer.Deserialize<TrustedContactConfig>(json, JsonOptions)
                ?? new TrustedContactConfig();
        }
        catch
        {
            return new TrustedContactConfig();
        }
    }

    public void SaveTrustedContactConfig(TrustedContactConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        string json = JsonSerializer.Serialize(config, JsonOptions);
        Preferences.Default.Set(TrustedContactKey, json);
    }

    public Task ResetAllSettingsAsync()
    {
        _cachedKey = null;
        SecureStorage.Default.Remove(PinConfigStorageKey);
        SecureStorage.Default.Remove(MasterKeyStorageKey);
        Preferences.Default.Clear();
        return Task.CompletedTask;
    }
}
