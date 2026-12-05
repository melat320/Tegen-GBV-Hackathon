using Tegen.Core.Models;
using Tegen.Core.Security;
using Tegen.Core.Services;

namespace Tegen.Tests;

public sealed class ResetServiceAndTapDetectorTests : IDisposable
{
    private readonly string _tempRoot;

    public ResetServiceAndTapDetectorTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"TegenResetTests_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public void ResetTapDetector_FourRapidTapsReturnFalse_FifthReturnsTrue()
    {
        var detector = new ResetTapDetector();

        Assert.False(detector.RegisterTap(1000));
        Assert.False(detector.RegisterTap(1150));
        Assert.False(detector.RegisterTap(1300));
        Assert.False(detector.RegisterTap(1450));
        Assert.Equal(4, detector.CurrentTapCount);

        Assert.True(detector.RegisterTap(1600));
        Assert.Equal(0, detector.CurrentTapCount);

        // Next tap starts a fresh sequence
        Assert.False(detector.RegisterTap(1750));
        Assert.Equal(1, detector.CurrentTapCount);
    }

    [Fact]
    public void ResetTapDetector_SlowGapResetsBurstAndRequiresFiveFreshRapidTaps()
    {
        var detector = new ResetTapDetector(requiredTapCount: 5, maxInterTapGapMs: 400);

        Assert.False(detector.RegisterTap(1000));
        Assert.False(detector.RegisterTap(1200));
        Assert.False(detector.RegisterTap(1350));
        Assert.False(detector.RegisterTap(1500));

        // Gap > 400ms resets count back to 1
        Assert.False(detector.RegisterTap(2000));
        Assert.Equal(1, detector.CurrentTapCount);

        Assert.False(detector.RegisterTap(2150));
        Assert.False(detector.RegisterTap(2300));
        Assert.False(detector.RegisterTap(2450));
        Assert.True(detector.RegisterTap(2600));
    }

    [Fact]
    public async Task FactoryResetService_PerformFullResetAsync_DeletesRealAndDecoyAndCallsPlatformActions()
    {
        byte[] key = VaultCryptoService.GenerateMasterKey();
        var storage = new EncryptedVaultStorageService(_tempRoot, new InMemoryKeyProvider(key));

        await storage.AddPhotoAsync(VaultType.Real, [1, 2, 3], "real.jpg");
        await storage.AddPhotoAsync(VaultType.Decoy, [4, 5, 6], "decoy.jpg");
        await storage.AddRecordingBytesAsync([7, 8, 9], "rec.m4a", DateTimeOffset.UtcNow.AddSeconds(-4), DateTimeOffset.UtcNow);

        Assert.True(Directory.Exists(Path.Combine(_tempRoot, "real")));
        Assert.True(Directory.Exists(Path.Combine(_tempRoot, "decoy")));

        var fakeActions = new FakeResetPlatformActions();
        var service = new FactoryResetService(storage, fakeActions);

        await service.PerformFullResetAsync();

        Assert.False(Directory.Exists(Path.Combine(_tempRoot, "real")));
        Assert.False(Directory.Exists(Path.Combine(_tempRoot, "decoy")));
        Assert.False(Directory.Exists(_tempRoot));
        Assert.True(fakeActions.StoppedRecording);
        Assert.True(fakeActions.ClearedPreferences);
        Assert.True(fakeActions.NavigatedToSetup);
    }

    private sealed class InMemoryKeyProvider(byte[] key) : IVaultKeyProvider
    {
        public Task<byte[]> GetOrCreateMasterKeyAsync() => Task.FromResult(key);
    }

    private sealed class FakeResetPlatformActions : IFactoryResetPlatformActions
    {
        public bool StoppedRecording { get; private set; }
        public bool ClearedPreferences { get; private set; }
        public bool NavigatedToSetup { get; private set; }

        public Task StopActiveRecordingAsync(CancellationToken cancellationToken = default)
        {
            StoppedRecording = true;
            return Task.CompletedTask;
        }

        public Task ClearPreferencesAndSecretsAsync(CancellationToken cancellationToken = default)
        {
            ClearedPreferences = true;
            return Task.CompletedTask;
        }

        public void NavigateToSetup()
        {
            NavigatedToSetup = true;
        }
    }
}
