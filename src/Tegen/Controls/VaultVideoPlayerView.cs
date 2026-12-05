namespace Tegen.Controls;

/// <summary>
/// Lightweight in-app video playback view used exclusively inside RealVaultPage (under FLAG_SECURE).
/// </summary>
public sealed class VaultVideoPlayerView : View
{
    public static readonly BindableProperty SourcePathProperty = BindableProperty.Create(
        nameof(SourcePath),
        typeof(string),
        typeof(VaultVideoPlayerView),
        defaultValue: null);

    public string? SourcePath
    {
        get => (string?)GetValue(SourcePathProperty);
        set => SetValue(SourcePathProperty, value);
    }

    public void StopPlayback()
    {
        SourcePath = null;
    }
}
