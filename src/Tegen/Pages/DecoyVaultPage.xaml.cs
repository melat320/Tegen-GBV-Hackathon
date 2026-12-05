using System.Collections.ObjectModel;
using Tegen.Core.Models;
using Tegen.Core.Security;
using Tegen.Core.Services;
using Tegen.Models;
using Tegen.Services;

namespace Tegen.Pages;

public partial class DecoyVaultPage : ContentPage
{
    private readonly IVaultStorageService _vaultStorage;
    private readonly IAppSettingsService _settingsService;
    private readonly IStealthCoordinator _stealthCoordinator;
    private readonly IAppSessionCoordinator _sessionCoordinator;
    private readonly PinSecurityService _pinSecurity;

    private readonly ObservableCollection<PhotoDisplayModel> _photos = [];
    private readonly ShakeToLockMonitor _shakeMonitor = new();
    private PhotoDisplayModel? _selectedPhoto;

    public DecoyVaultPage(
        IVaultStorageService vaultStorage,
        IAppSettingsService settingsService,
        IStealthCoordinator stealthCoordinator,
        IAppSessionCoordinator sessionCoordinator,
        PinSecurityService pinSecurity)
    {
        InitializeComponent();
        _vaultStorage = vaultStorage;
        _settingsService = settingsService;
        _stealthCoordinator = stealthCoordinator;
        _sessionCoordinator = sessionCoordinator;
        _pinSecurity = pinSecurity;

        PhotosCollectionView.ItemsSource = _photos;
        SelectTab("Photos");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _stealthCoordinator.IsCalculatorScreenActive = false;
        _shakeMonitor.Start(OnShakeLockTriggered);
        await LoadPhotosAsync();
    }

    protected override void OnDisappearing()
    {
        _shakeMonitor.Stop();
        base.OnDisappearing();
    }

    private void OnShakeLockTriggered()
    {
        _shakeMonitor.Stop();
        OnClosePhotoViewerClicked(null, EventArgs.Empty);
        _photos.Clear();
        _sessionCoordinator.OpenCalculator();
    }

    protected override bool OnBackButtonPressed()
    {
        if (PhotoViewerOverlay.IsVisible)
        {
            OnClosePhotoViewerClicked(null, EventArgs.Empty);
            return true;
        }

        OnLockClicked(null, EventArgs.Empty);
        return true;
    }

    private void OnLockClicked(object? sender, EventArgs e)
    {
        _sessionCoordinator.OpenCalculator();
    }

    private void OnTabSelected(object? sender, EventArgs e)
    {
        if (sender is Button btn && btn.CommandParameter is string tab)
            SelectTab(tab);
    }

    private void SelectTab(string tab)
    {
        PhotosView.IsVisible = tab == "Photos";
        OptionsView.IsVisible = tab == "Options";

        SetTabStyle(PhotosTabBtn, tab == "Photos");
        SetTabStyle(OptionsTabBtn, tab == "Options");
    }

    private static void SetTabStyle(Button btn, bool active)
    {
        btn.BackgroundColor = active ? Color.FromArgb("#F59E0B") : Color.FromArgb("#1F2937");
        btn.TextColor = active ? Color.FromArgb("#111827") : Color.FromArgb("#CBD5E1");
        btn.FontAttributes = active ? FontAttributes.Bold : FontAttributes.None;
    }

    private async Task LoadPhotosAsync()
    {
        IReadOnlyList<VaultPhotoItem> items = await _vaultStorage.GetPhotosAsync(VaultType.Decoy);
        _photos.Clear();

        foreach (VaultPhotoItem item in items)
        {
            try
            {
                byte[] bytes = await _vaultStorage.ReadPhotoBytesAsync(item);
                _photos.Add(new PhotoDisplayModel(item, bytes));
            }
            catch
            {
            }
        }

        DecoyCountLabel.Text = _photos.Count == 1 ? "1 stored photo" : $"{_photos.Count} stored photos";
    }

    private async void OnAddPhotoFromGalleryClicked(object? sender, EventArgs e)
    {
        await ImportPhotoAsync(captureNew: false);
    }

    private async void OnTakePhotoClicked(object? sender, EventArgs e)
    {
        await ImportPhotoAsync(captureNew: true);
    }

    private async Task ImportPhotoAsync(bool captureNew)
    {
        _sessionCoordinator.IsSuppressingAutoLock = true;
        try
        {
            FileResult? result = captureNew
                ? await MediaPicker.Default.CapturePhotoAsync()
                : await MediaPicker.Default.PickPhotoAsync();

            if (result is null)
                return;

            await using Stream stream = await result.OpenReadAsync();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            byte[] bytes = ms.ToArray();

            if (bytes.Length == 0)
                return;

            await _vaultStorage.AddPhotoAsync(VaultType.Decoy, bytes, result.FileName);
            await LoadPhotosAsync();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Unable to Add Photo", ex.Message, "OK");
        }
        finally
        {
            _sessionCoordinator.IsSuppressingAutoLock = false;
        }
    }

    private void OnPhotoCardTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is PhotoDisplayModel photo)
        {
            _selectedPhoto = photo;
            ViewerImage.Source = ImageSource.FromStream(() => new MemoryStream(photo.DecryptedBytes));
            ViewerCaptionLabel.Text = photo.DisplayLabel;
            PhotoViewerOverlay.IsVisible = true;
        }
    }

    private void OnClosePhotoViewerClicked(object? sender, EventArgs e)
    {
        PhotoViewerOverlay.IsVisible = false;
        ViewerImage.Source = null;
        _selectedPhoto = null;
    }

    private async void OnEditPhotoCaptionClicked(object? sender, EventArgs e)
    {
        if (_selectedPhoto is null)
            return;

        string? result = await DisplayPromptAsync(
            "Photo Caption",
            "Add an optional label:",
            initialValue: _selectedPhoto.Item.Caption ?? string.Empty);

        if (result is null)
            return;

        await _vaultStorage.UpdatePhotoCaptionAsync(VaultType.Decoy, _selectedPhoto.Item.Id, result);
        await LoadPhotosAsync();
        _selectedPhoto = _photos.FirstOrDefault(p => p.Item.Id == _selectedPhoto.Item.Id);
        if (_selectedPhoto is not null)
            ViewerCaptionLabel.Text = _selectedPhoto.DisplayLabel;
    }

    private async void OnDeletePhotoClicked(object? sender, EventArgs e)
    {
        if (_selectedPhoto is null)
            return;

        bool confirm = await DisplayAlert("Delete Photo", "Remove this photo from Photo Locker?", "Delete", "Cancel");
        if (!confirm)
            return;

        string id = _selectedPhoto.Item.Id;
        OnClosePhotoViewerClicked(null, EventArgs.Empty);
        await _vaultStorage.DeletePhotoAsync(VaultType.Decoy, id);
        await LoadPhotosAsync();
    }

    private async void OnChangeLockerPinClicked(object? sender, EventArgs e)
    {
        string? newPin = await DisplayPromptAsync("Change PIN", "Enter new 4-8 digit PIN:", maxLength: 8, keyboard: Keyboard.Numeric);
        if (string.IsNullOrWhiteSpace(newPin))
            return;

        string? confirm = await DisplayPromptAsync("Confirm PIN", "Re-enter new PIN:", maxLength: 8, keyboard: Keyboard.Numeric);
        if (!string.Equals(newPin, confirm, StringComparison.Ordinal))
        {
            await DisplayAlert("Mismatch", "PINs did not match.", "OK");
            return;
        }

        try
        {
            PinConfig? config = await _settingsService.GetPinConfigAsync();
            if (config is null)
                return;

            PinConfig updated = await Task.Run(() => _pinSecurity.UpdateDecoyPin(config, newPin.Trim()));
            await _settingsService.SavePinConfigAsync(updated);
            await DisplayAlert("Updated", "Locker PIN updated.", "OK");
        }
        catch
        {
            await DisplayAlert("Unavailable", "Please choose a different 4-8 digit PIN.", "OK");
        }
    }
}
