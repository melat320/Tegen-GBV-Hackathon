using Tegen.Core.Models;
using Tegen.Core.Security;

namespace Tegen.Tests;

public class PinSecurityServiceTests
{
    private readonly PinSecurityService _service = new();

    [Fact]
    public void CreateInitialPinConfig_AuthenticatesRealDecoyAndUnknownCorrectly()
    {
        PinConfig config = _service.CreateInitialPinConfig("0429", "1357");

        Assert.True(config.IsConfigured);
        Assert.Equal(VaultType.Real, _service.Authenticate("0429", config));
        Assert.Equal(VaultType.Decoy, _service.Authenticate("1357", config));
        Assert.Equal(VaultType.None, _service.Authenticate("9999", config));
        Assert.Equal(VaultType.None, _service.Authenticate("042", config));
    }

    [Fact]
    public void CreateInitialPinConfig_RejectsIdenticalPins()
    {
        Assert.Throws<ArgumentException>(() => _service.CreateInitialPinConfig("2580", "2580"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("123456789")]
    [InlineData("12a4")]
    [InlineData("12-4")]
    public void CreateInitialPinConfig_RejectsInvalidPinFormats(string invalidPin)
    {
        Assert.Throws<ArgumentException>(() => _service.CreateInitialPinConfig(invalidPin, "9876"));
        Assert.Throws<ArgumentException>(() => _service.CreateInitialPinConfig("9876", invalidPin));
    }

    [Fact]
    public void UpdatePins_EnforcesDifferenceBetweenRealAndDecoy()
    {
        PinConfig config = _service.CreateInitialPinConfig("2468", "1357");

        Assert.Throws<ArgumentException>(() => _service.UpdateRealPin(config, "1357"));
        Assert.Throws<ArgumentException>(() => _service.UpdateDecoyPin(config, "2468"));

        PinConfig updatedReal = _service.UpdateRealPin(config, "8888");
        Assert.Equal(VaultType.Real, _service.Authenticate("8888", updatedReal));
        Assert.Equal(VaultType.None, _service.Authenticate("2468", updatedReal));
        Assert.Equal(VaultType.Decoy, _service.Authenticate("1357", updatedReal));

        PinConfig updatedDecoy = _service.UpdateDecoyPin(updatedReal, "7777");
        Assert.Equal(VaultType.Decoy, _service.Authenticate("7777", updatedDecoy));
        Assert.Equal(VaultType.None, _service.Authenticate("1357", updatedDecoy));
        Assert.Equal(VaultType.Real, _service.Authenticate("8888", updatedDecoy));
    }

    [Fact]
    public void EightDigitAndAllZeroPins_WorkAndCorruptedConfigFailsClosed()
    {
        PinConfig config = _service.CreateInitialPinConfig("0000", "12345678");
        Assert.Equal(VaultType.Real, _service.Authenticate("0000", config));
        Assert.Equal(VaultType.Decoy, _service.Authenticate("12345678", config));

        var corrupted = new PinConfig
        {
            RealPinSalt = "not-valid-base64!!!",
            RealPinHash = config.RealPinHash,
            DecoyPinSalt = config.DecoyPinSalt,
            DecoyPinHash = "corrupted"
        };

        Assert.Equal(VaultType.None, _service.Authenticate("0000", corrupted));
        Assert.Equal(VaultType.None, _service.Authenticate("12345678", corrupted));
    }

    [Fact]
    public void SetPanicPin_ValidatesFormatAndPreventsCollisionWithRealOrDecoy()
    {
        PinConfig config = _service.CreateInitialPinConfig("2468", "1357");
        Assert.False(config.HasPanicPin);

        Assert.Throws<ArgumentException>(() => _service.SetPanicPin(config, "123"));
        Assert.Throws<ArgumentException>(() => _service.SetPanicPin(config, "123456789"));
        Assert.Throws<ArgumentException>(() => _service.SetPanicPin(config, "12a4"));
        Assert.Throws<ArgumentException>(() => _service.SetPanicPin(config, "2468"));
        Assert.Throws<ArgumentException>(() => _service.SetPanicPin(config, "1357"));

        PinConfig withPanic = _service.SetPanicPin(config, "0911");
        Assert.True(withPanic.HasPanicPin);
        Assert.Equal(VaultType.PanicWipe, _service.Authenticate("0911", withPanic));
        Assert.Equal(VaultType.Real, _service.Authenticate("2468", withPanic));
        Assert.Equal(VaultType.Decoy, _service.Authenticate("1357", withPanic));

        // Updating Real or Decoy PIN must also reject the active Panic PIN and preserve it on valid updates
        Assert.Throws<ArgumentException>(() => _service.UpdateRealPin(withPanic, "0911"));
        Assert.Throws<ArgumentException>(() => _service.UpdateDecoyPin(withPanic, "0911"));

        PinConfig updatedReal = _service.UpdateRealPin(withPanic, "4444");
        Assert.Equal(VaultType.PanicWipe, _service.Authenticate("0911", updatedReal));

        PinConfig clearedPanic = _service.ClearPanicPin(updatedReal);
        Assert.False(clearedPanic.HasPanicPin);
        Assert.Equal(VaultType.None, _service.Authenticate("0911", clearedPanic));
    }

    [Fact]
    public void ClearRealAndPanicPinsForDuress_EntersDecoyOnlyMode()
    {
        PinConfig config = _service.SetPanicPin(
            _service.CreateInitialPinConfig("2468", "1357"),
            "9999");

        PinConfig duressConfig = _service.ClearRealAndPanicPinsForDuress(config);

        Assert.True(duressConfig.IsConfigured);
        Assert.False(duressConfig.HasRealPin);
        Assert.False(duressConfig.HasPanicPin);
        Assert.True(duressConfig.HasDecoyPin);

        Assert.Equal(VaultType.None, _service.Authenticate("2468", duressConfig));
        Assert.Equal(VaultType.None, _service.Authenticate("9999", duressConfig));
        Assert.Equal(VaultType.Decoy, _service.Authenticate("1357", duressConfig));

        // Decoy PIN can still be changed safely in Decoy-only mode
        PinConfig updatedDecoy = _service.UpdateDecoyPin(duressConfig, "7531");
        Assert.Equal(VaultType.Decoy, _service.Authenticate("7531", updatedDecoy));
        Assert.Equal(VaultType.None, _service.Authenticate("1357", updatedDecoy));
    }
}
