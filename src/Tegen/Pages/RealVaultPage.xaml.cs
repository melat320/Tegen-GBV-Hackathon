using System.Collections.ObjectModel;
using Microsoft.Maui.ApplicationModel.Communication;
using Tegen.Core.Models;
using Tegen.Core.Security;
using Tegen.Core.Services;
using Tegen.Models;
using Tegen.Services;

namespace Tegen.Pages;

public partial class RealVaultPage : ContentPage
{
    private readonly IVaultStorageService _vaultStorage;
    private readonly IAppSettingsService _settingsService;
    private readonly ICovertAudioRecorder _audioRecorder;
    private readonly IAudioPlayerService _audioPlayer;
    private readonly IStealthCoordinator _stealthCoordinator;
    private readonly IAppSessionCoordinator _sessionCoordinator;
    private readonly PinSecurityService _pinSecurity;
    private readonly BackupService _backupService;

    private readonly ObservableCollection<PhotoDisplayModel> _photos = [];
    private readonly ObservableCollection<RecordingDisplayModel> _recordings = [];
    private readonly ObservableCollection<VideoDisplayModel> _videos = [];
    private readonly ShakeToLockMonitor _shakeMonitor = new();
    private readonly IDispatcherTimer _playerTimer;

    private StealthShortcutPreferences _prefs = new();
    private bool _suppressPrefEvents;
    private PhotoDisplayModel? _selectedPhoto;
    private RecordingDisplayModel? _activeRecording;
    private string? _pendingShareTempFile;
    private string? _pendingVideoPlaybackTempFile;

    public RealVaultPage(
        IVaultStorageService vaultStorage,
        IAppSettingsService settingsService,
        ICovertAudioRecorder audioRecorder,
        IAudioPlayerService audioPlayer,
        IStealthCoordinator stealthCoordinator,
        IAppSessionCoordinator sessionCoordinator,
        PinSecurityService pinSecurity,
        BackupService backupService)
    {
        InitializeComponent();
        _vaultStorage = vaultStorage;
        _settingsService = settingsService;
        _audioRecorder = audioRecorder;
        _audioPlayer = audioPlayer;
        _stealthCoordinator = stealthCoordinator;
        _sessionCoordinator = sessionCoordinator;
        _pinSecurity = pinSecurity;
        _backupService = backupService;

        PhotosCollectionView.ItemsSource = _photos;
        RecordingsCollectionView.ItemsSource = _recordings;
        VideosCollectionView.ItemsSource = _videos;
        BindableLayout.SetItemsSource(HelplinesList, SafetyResourceProvider.GetEmergencyHelplines());
        BindableLayout.SetItemsSource(SafetyTipsList, SafetyResourceProvider.GetSafetyTips());

        _playerTimer = Dispatcher.CreateTimer();
        _playerTimer.Interval = TimeSpan.FromMilliseconds(250);
        _playerTimer.Tick += OnPlayerTimerTick;

        _audioPlayer.PlaybackCompleted += OnPlaybackCompleted;
        _audioPlayer.PlaybackStateChanged += OnPlaybackStateChanged;

        SelectTab("Photos");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _stealthCoordinator.IsCalculatorScreenActive = false;
        _stealthCoordinator.RecordingStateChanged += OnStealthRecordingStateChanged;
        UpdateRecordingIndicators(_stealthCoordinator.IsRecording);
        _shakeMonitor.Start(OnShakeLockTriggered);

        LoadPreferencesUi();
        await LoadPanicPinStatusAsync();
        await LoadSosSettingsUiAsync();
        await RefreshMicStatusAsync();
        await RefreshCameraStatusAsync();
        await LoadPhotosAsync();
        await LoadRecordingsAsync();
        await LoadVideosAsync();
    }

    protected override void OnDisappearing()
    {
        _shakeMonitor.Stop();
        _stealthCoordinator.RecordingStateChanged -= OnStealthRecordingStateChanged;
        StopPlaybackAndCleanupTemp();
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        if (VideoPlayerOverlay.IsVisible)
        {
            OnCloseVideoPlayerClicked(null, EventArgs.Empty);
            return true;
        }

        if (PhotoViewerOverlay.IsVisible)
        {
            OnClosePhotoViewerClicked(null, EventArgs.Empty);
            return true;
        }

        OnLockClicked(null, EventArgs.Empty);
        return true;
    }

    private void OnShakeLockTriggered()
    {
        _shakeMonitor.Stop();
        OnCloseVideoPlayerClicked(null, EventArgs.Empty);
        OnClosePhotoViewerClicked(null, EventArgs.Empty);
        StopPlaybackAndCleanupTemp();
        _photos.Clear();
        _recordings.Clear();
        _videos.Clear();
        _sessionCoordinator.OpenCalculator();
    }

    private void UpdateRecordingIndicators(bool isRecording)
    {
        RecordingStatusIndicator.IsVisible = isRecording;
        ActiveRecordingBanner.IsVisible = isRecording;
        ActiveRecordingSubtitleLabel.Text = _stealthCoordinator.IsVideoRecording
            ? "Video + audio capturing silently."
            : "Audio is capturing silently.";
    }

    private void OnStealthRecordingStateChanged(object? sender, bool isRecording)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            UpdateRecordingIndicators(isRecording);
            if (!isRecording)
            {
                await LoadRecordingsAsync();
                await LoadVideosAsync();
            }
        });
    }

    private void OnLockClicked(object? sender, EventArgs e)
    {
        _shakeMonitor.Stop();
        StopPlaybackAndCleanupTemp();
        _sessionCoordinator.OpenCalculator();
    }

    private async void OnStopActiveRecordingClicked(object? sender, EventArgs e)
    {
        bool wasVideo = _stealthCoordinator.IsVideoRecording;
        bool stopped = await _stealthCoordinator.StopRecordingIfActiveAsync();
        UpdateRecordingIndicators(false);
        if (!stopped)
        {
            await LoadRecordingsAsync();
            await LoadVideosAsync();
        }
        SelectTab(wasVideo ? "Video" : "Voice");
    }

    private void OnTabSelected(object? sender, EventArgs e)
    {
        if (sender is Button btn && btn.CommandParameter is string tab)
            SelectTab(tab);
    }

    private void SelectTab(string tab)
    {
        PhotosView.IsVisible = tab == "Photos";
        VoiceView.IsVisible = tab == "Voice";
        VideoView.IsVisible = tab == "Video";
        ResourcesView.IsVisible = tab == "Resources";
        SettingsView.IsVisible = tab == "Settings";

        SetTabStyle(PhotosTabBtn, tab == "Photos");
        SetTabStyle(VoiceTabBtn, tab == "Voice");
        SetTabStyle(VideoTabBtn, tab == "Video");
        SetTabStyle(ResourcesTabBtn, tab == "Resources");
        SetTabStyle(SettingsTabBtn, tab == "Settings");
    }

    private static void SetTabStyle(Button btn, bool active)
    {
        btn.BackgroundColor = active ? Color.FromArgb("#14B8A6") : Color.FromArgb("#1E293B");
        btn.TextColor = active ? Color.FromArgb("#062825") : Color.FromArgb("#CBD5E1");
        btn.FontAttributes = active ? FontAttributes.Bold : FontAttributes.None;
    }

    #region Photos

    private async Task LoadPhotosAsync()
    {
        IReadOnlyList<VaultPhotoItem> items = await _vaultStorage.GetPhotosAsync(VaultType.Real);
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
                // Skip unreadable entries gracefully.
            }
        }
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
            PermissionStatus locationStatus = PermissionStatus.Unknown;
            if (captureNew)
            {
                locationStatus = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
                if (locationStatus != PermissionStatus.Granted)
                    locationStatus = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            }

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

            DateTime capturedAt = DateTime.Now;
            (double? lat, double? lon) = captureNew
                ? await TryGetCurrentLocationAsync(locationStatus)
                : (null, null);

            VaultPhotoItem savedItem = await _vaultStorage.AddPhotoAsync(VaultType.Real, bytes, result.FileName);

            if (captureNew)
            {
                string metadata = VaultPhotoMetadataFormatter.Format(capturedAt, lat, lon);
                await _vaultStorage.SavePhotoMetadataAsync(savedItem, metadata);
            }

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

    private static async Task<(double? Lat, double? Lon)> TryGetCurrentLocationAsync(PermissionStatus locationStatus)
    {
        if (locationStatus != PermissionStatus.Granted)
            return (null, null);

        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Location? location = await Geolocation.Default.GetLocationAsync(
                new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(5)),
                timeoutCts.Token);

            location ??= await Geolocation.Default.GetLastKnownLocationAsync();
            return location is not null
                ? (location.Latitude, location.Longitude)
                : (null, null);
        }
        catch
        {
            return (null, null);
        }
    }

    private async void OnPhotoCardTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is PhotoDisplayModel photo)
        {
            _selectedPhoto = photo;
            ViewerImage.Source = ImageSource.FromStream(() => new MemoryStream(photo.DecryptedBytes));
            ViewerCaptionLabel.Text = photo.DisplayLabel;
            ViewerMetadataLabel.Text = string.Empty;
            ViewerMetadataLabel.IsVisible = false;
            PhotoViewerOverlay.IsVisible = true;

            try
            {
                string? metadata = await _vaultStorage.ReadPhotoMetadataAsync(photo.Item);
                if (_selectedPhoto?.Item.Id == photo.Item.Id && !string.IsNullOrWhiteSpace(metadata))
                {
                    ViewerMetadataLabel.Text = metadata;
                    ViewerMetadataLabel.IsVisible = true;
                }
            }
            catch
            {
                // Keep viewer functional even if sidecar metadata is missing or unreadable.
            }
        }
    }

    private void OnClosePhotoViewerClicked(object? sender, EventArgs e)
    {
        PhotoViewerOverlay.IsVisible = false;
        ViewerImage.Source = null;
        ViewerMetadataLabel.Text = string.Empty;
        ViewerMetadataLabel.IsVisible = false;
        _selectedPhoto = null;
    }

    private async void OnEditPhotoCaptionClicked(object? sender, EventArgs e)
    {
        if (_selectedPhoto is null)
            return;

        string? result = await DisplayPromptAsync(
            "Photo Caption",
            "Add an optional note or label:",
            initialValue: _selectedPhoto.Item.Caption ?? string.Empty);

        if (result is null)
            return;

        await _vaultStorage.UpdatePhotoCaptionAsync(VaultType.Real, _selectedPhoto.Item.Id, result);
        await LoadPhotosAsync();
        _selectedPhoto = _photos.FirstOrDefault(p => p.Item.Id == _selectedPhoto.Item.Id);
        if (_selectedPhoto is not null)
            ViewerCaptionLabel.Text = _selectedPhoto.DisplayLabel;
    }

    private async void OnExportPhotoClicked(object? sender, EventArgs e)
    {
        if (_selectedPhoto is null)
            return;

        _sessionCoordinator.IsSuppressingAutoLock = true;
        try
        {
            CleanupShareTempFile();
            _pendingShareTempFile = Path.Combine(FileSystem.CacheDirectory, _selectedPhoto.Item.FileName);
            await File.WriteAllBytesAsync(_pendingShareTempFile, _selectedPhoto.DecryptedBytes);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Export Photo",
                File = new ShareFile(_pendingShareTempFile)
            });
        }
        catch (Exception ex)
        {
            await DisplayAlert("Export Failed", ex.Message, "OK");
        }
        finally
        {
            _sessionCoordinator.IsSuppressingAutoLock = false;
        }
    }

    private async void OnDeletePhotoClicked(object? sender, EventArgs e)
    {
        if (_selectedPhoto is null)
            return;

        bool confirm = await DisplayAlert("Delete Photo", "Permanently delete this encrypted photo?", "Delete", "Cancel");
        if (!confirm)
            return;

        string id = _selectedPhoto.Item.Id;
        OnClosePhotoViewerClicked(null, EventArgs.Empty);
        await _vaultStorage.DeletePhotoAsync(VaultType.Real, id);
        await LoadPhotosAsync();
    }

    #endregion

    #region Voice Recordings

    private async Task LoadRecordingsAsync()
    {
        IReadOnlyList<VoiceRecordingItem> items = await _vaultStorage.GetRecordingsAsync();
        _recordings.Clear();

        foreach (VoiceRecordingItem item in items)
        {
            bool isActive = _activeRecording?.Item.Id == item.Id && _audioPlayer.IsPlaying;
            _recordings.Add(new RecordingDisplayModel(item, isActive));
        }
    }

    private async void OnPlayRecordingClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not RecordingDisplayModel model)
            return;

        if (_activeRecording?.Item.Id == model.Item.Id)
        {
            if (_audioPlayer.IsPlaying)
                _audioPlayer.Pause();
            else
                _audioPlayer.Resume();
            return;
        }

        try
        {
            byte[] audioBytes = await _vaultStorage.ReadRecordingBytesAsync(model.Item);
            _activeRecording = model;
            NowPlayingLabel.Text = model.TitleText;
            AudioPlayerBar.IsVisible = true;
            await _audioPlayer.LoadAndPlayAsync(audioBytes, Path.GetExtension(model.Item.FileName));
            _playerTimer.Start();
            UpdateRecordingButtonStates();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Playback Error", ex.Message, "OK");
        }
    }

    private async void OnEditRecordingNoteClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not RecordingDisplayModel model)
            return;

        string? note = await DisplayPromptAsync(
            "Recording Note",
            "Add context or incident details:",
            initialValue: model.Item.Note ?? string.Empty);

        if (note is null)
            return;

        await _vaultStorage.UpdateRecordingNoteAsync(model.Item.Id, note);
        await LoadRecordingsAsync();
    }

    private async void OnExportRecordingClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not RecordingDisplayModel model)
            return;

        _sessionCoordinator.IsSuppressingAutoLock = true;
        try
        {
            CleanupShareTempFile();
            byte[] audioBytes = await _vaultStorage.ReadRecordingBytesAsync(model.Item);
            _pendingShareTempFile = Path.Combine(FileSystem.CacheDirectory, model.Item.FileName);
            await File.WriteAllBytesAsync(_pendingShareTempFile, audioBytes);

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Export Voice Recording",
                File = new ShareFile(_pendingShareTempFile)
            });
        }
        catch (Exception ex)
        {
            await DisplayAlert("Export Failed", ex.Message, "OK");
        }
        finally
        {
            _sessionCoordinator.IsSuppressingAutoLock = false;
        }
    }

    private async void OnDeleteRecordingClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not RecordingDisplayModel model)
            return;

        bool confirm = await DisplayAlert("Delete Recording", "Permanently delete this voice recording?", "Delete", "Cancel");
        if (!confirm)
            return;

        if (_activeRecording?.Item.Id == model.Item.Id)
            OnPlayerStopClicked(null, EventArgs.Empty);

        await _vaultStorage.DeleteRecordingAsync(model.Item.Id);
        await LoadRecordingsAsync();
    }

    private void OnPlayerPlayPauseClicked(object? sender, EventArgs e)
    {
        if (_audioPlayer.IsPlaying)
            _audioPlayer.Pause();
        else
            _audioPlayer.Resume();
    }

    private void OnPlayerStopClicked(object? sender, EventArgs e)
    {
        _playerTimer.Stop();
        _audioPlayer.StopAndCleanup();
        _activeRecording = null;
        AudioPlayerBar.IsVisible = false;
        UpdateRecordingButtonStates();
    }

    private void OnPlaybackStateChanged(object? sender, bool isPlaying)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            PlayerPlayPauseBtn.Text = isPlaying ? "Pause" : "Play";
            UpdateRecordingButtonStates();
        });
    }

    private void OnPlaybackCompleted(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _playerTimer.Stop();
            PlayerProgressBar.Progress = 0;
            PlayerPlayPauseBtn.Text = "Play";
            UpdateRecordingButtonStates();
        });
    }

    private void OnPlayerTimerTick(object? sender, EventArgs e)
    {
        TimeSpan pos = _audioPlayer.Position;
        TimeSpan dur = _audioPlayer.Duration;
        if (dur.TotalMilliseconds > 0)
        {
            PlayerProgressBar.Progress = Math.Clamp(pos.TotalMilliseconds / dur.TotalMilliseconds, 0, 1);
            PlayerTimeLabel.Text = $"{FormatDuration(pos)} / {FormatDuration(dur)}";
        }
    }

    private void UpdateRecordingButtonStates()
    {
        foreach (RecordingDisplayModel item in _recordings)
        {
            bool isCurrentPlaying = _activeRecording?.Item.Id == item.Item.Id && _audioPlayer.IsPlaying;
            item.SetPlaying(isCurrentPlaying);
        }
    }

    #endregion

    #region Video Recordings

    private async Task LoadVideosAsync()
    {
        IReadOnlyList<VideoRecordingItem> items = await _vaultStorage.GetVideosAsync();
        _videos.Clear();

        foreach (VideoRecordingItem item in items)
        {
            _videos.Add(new VideoDisplayModel(item));
        }
    }

    private async void OnPlayVideoClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not VideoDisplayModel model)
            return;

        try
        {
            CleanupVideoTempFile();
            byte[] videoBytes = await _vaultStorage.ReadVideoBytesAsync(model.Item);
            _pendingVideoPlaybackTempFile = Path.Combine(FileSystem.CacheDirectory, $"vault_vid_{Guid.NewGuid():N}.mp4");
            await File.WriteAllBytesAsync(_pendingVideoPlaybackTempFile, videoBytes);

            VideoPlayerTitleLabel.Text = model.TitleText;
            VideoPlayerOverlay.IsVisible = true;
            VaultVideoPlayer.SourcePath = _pendingVideoPlaybackTempFile;
        }
        catch (Exception ex)
        {
            CleanupVideoTempFile();
            await DisplayAlert("Playback Error", ex.Message, "OK");
        }
    }

    private void OnCloseVideoPlayerClicked(object? sender, EventArgs e)
    {
        VaultVideoPlayer.StopPlayback();
        VideoPlayerOverlay.IsVisible = false;
        CleanupVideoTempFile();
    }

    private async void OnEditVideoNoteClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not VideoDisplayModel model)
            return;

        string? note = await DisplayPromptAsync(
            "Video Note",
            "Add context or incident details:",
            initialValue: model.Item.Note ?? string.Empty);

        if (note is null)
            return;

        await _vaultStorage.UpdateVideoNoteAsync(model.Item.Id, note);
        await LoadVideosAsync();
    }

    private async void OnExportVideoClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not VideoDisplayModel model)
            return;

        _sessionCoordinator.IsSuppressingAutoLock = true;
        try
        {
            CleanupShareTempFile();
            byte[] videoBytes = await _vaultStorage.ReadVideoBytesAsync(model.Item);
            _pendingShareTempFile = Path.Combine(FileSystem.CacheDirectory, model.Item.FileName);
            await File.WriteAllBytesAsync(_pendingShareTempFile, videoBytes);

            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Export Video Recording",
                File = new ShareFile(_pendingShareTempFile)
            });
        }
        catch (Exception ex)
        {
            await DisplayAlert("Export Failed", ex.Message, "OK");
        }
        finally
        {
            _sessionCoordinator.IsSuppressingAutoLock = false;
        }
    }

    private async void OnDeleteVideoClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not VideoDisplayModel model)
            return;

        bool confirm = await DisplayAlert("Delete Video", "Permanently delete this encrypted video?", "Delete", "Cancel");
        if (!confirm)
            return;

        OnCloseVideoPlayerClicked(null, EventArgs.Empty);
        await _vaultStorage.DeleteVideoAsync(model.Item.Id);
        await LoadVideosAsync();
    }

    #endregion

    #region Resources

    private async void OnCallResourceClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not string number || string.IsNullOrWhiteSpace(number))
            return;

        try
        {
            if (PhoneDialer.Default.IsSupported)
                PhoneDialer.Default.Open(number);
            else
                await DisplayAlert("Dialer Unavailable", $"Please dial {number} from your Phone app.", "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Unable to Open Dialer", ex.Message, "OK");
        }
    }

    #endregion

    #region Preferences & Security

    private void LoadPreferencesUi()
    {
        _suppressPrefEvents = true;
        try
        {
            _prefs = _settingsService.GetStealthPreferences();
            PrefEnableSwitch.IsToggled = _prefs.IsEnabled;
            PrefHapticSwitch.IsToggled = _prefs.SubtleHapticFeedback;
            PrefAutoLockSwitch.IsToggled = _prefs.AutoLockOnBackground;
            PrefPanicTapSwitch.IsToggled = _prefs.IsPanicTapEnabled;
            UpdatePrefChips();
        }
        finally
        {
            _suppressPrefEvents = false;
        }
    }

    private void SavePrefsAndRefresh()
    {
        _prefs.IsEnabled = PrefEnableSwitch.IsToggled;
        _prefs.SubtleHapticFeedback = PrefHapticSwitch.IsToggled;
        _prefs.AutoLockOnBackground = PrefAutoLockSwitch.IsToggled;
        _prefs.IsPanicTapEnabled = PrefPanicTapSwitch.IsToggled;
        _settingsService.SaveStealthPreferences(_prefs);
        _stealthCoordinator.RefreshPreferences();
        UpdatePrefChips();
    }

    private void OnPrefSwitchChanged(object? sender, ToggledEventArgs e)
    {
        if (!_suppressPrefEvents)
            SavePrefsAndRefresh();
    }

    private async void OnPrefRecordingModeClicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn)
            return;

        bool wantsVideo = btn.CommandParameter?.ToString() == "Video";
        if (wantsVideo)
        {
            bool granted = await _audioRecorder.HasVideoPermissionsAsync();
            if (!granted)
            {
                _sessionCoordinator.IsSuppressingAutoLock = true;
                try
                {
                    granted = await _audioRecorder.RequestVideoPermissionsAsync();
                }
                finally
                {
                    _sessionCoordinator.IsSuppressingAutoLock = false;
                }

                await RefreshMicStatusAsync();
                await RefreshCameraStatusAsync();

                if (!granted)
                {
                    await DisplayAlert(
                        "Permissions Required",
                        "Camera and Microphone permissions are required for silent video recording.",
                        "OK");
                    return;
                }
            }
        }

        _prefs.RecordingMode = wantsVideo ? StealthRecordingMode.Video : StealthRecordingMode.Audio;
        SavePrefsAndRefresh();
    }

    private void OnPrefTapCountClicked(object? sender, EventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.CommandParameter?.ToString(), out int count))
        {
            _prefs.TapCount = count;
            SavePrefsAndRefresh();
        }
    }

    private void OnPrefPanicTapCountClicked(object? sender, EventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.CommandParameter?.ToString(), out int count))
        {
            _prefs.PanicTapCount = count;
            SavePrefsAndRefresh();
        }
    }

    private void OnPrefZoneClicked(object? sender, EventArgs e)
    {
        if (sender is Button btn)
        {
            _prefs.TriggerZone = btn.CommandParameter?.ToString() == "Display"
                ? StealthTriggerZone.DisplayAreaOnly
                : StealthTriggerZone.AnywhereOnScreen;
            SavePrefsAndRefresh();
        }
    }

    private void OnPrefSpeedClicked(object? sender, EventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.CommandParameter?.ToString(), out int gapMs))
        {
            _prefs.MaxInterTapGapMs = gapMs;
            SavePrefsAndRefresh();
        }
    }

    private void UpdatePrefChips()
    {
        SetChipStyle(PrefActionAudioBtn, _prefs.RecordingMode == StealthRecordingMode.Audio);
        SetChipStyle(PrefActionVideoBtn, _prefs.RecordingMode == StealthRecordingMode.Video);

        SetChipStyle(PrefTap2Btn, _prefs.TapCount == 2);
        SetChipStyle(PrefTap3Btn, _prefs.TapCount == 3);
        SetChipStyle(PrefTap4Btn, _prefs.TapCount == 4);
        SetChipStyle(PrefTap5Btn, _prefs.TapCount == 5);

        SetChipStyle(PrefZoneAnyBtn, _prefs.TriggerZone == StealthTriggerZone.AnywhereOnScreen);
        SetChipStyle(PrefZoneDispBtn, _prefs.TriggerZone == StealthTriggerZone.DisplayAreaOnly);

        SetChipStyle(PrefSpeedFastBtn, _prefs.MaxInterTapGapMs <= 350);
        SetChipStyle(PrefSpeedNormalBtn, _prefs.MaxInterTapGapMs > 350 && _prefs.MaxInterTapGapMs <= 550);
        SetChipStyle(PrefSpeedRelaxedBtn, _prefs.MaxInterTapGapMs > 550);

        PanicTapCountPanel.IsVisible = _prefs.IsPanicTapEnabled;
        SetChipStyle(PrefPanicTap8Btn, _prefs.PanicTapCount == 8, "#F43F5E", "#FFFFFF");
        SetChipStyle(PrefPanicTap10Btn, _prefs.PanicTapCount == 10, "#F43F5E", "#FFFFFF");
        SetChipStyle(PrefPanicTap12Btn, _prefs.PanicTapCount == 12, "#F43F5E", "#FFFFFF");
        SetChipStyle(PrefPanicTap15Btn, _prefs.PanicTapCount == 15, "#F43F5E", "#FFFFFF");
    }

    private static void SetChipStyle(Button btn, bool selected, string selectedBg = "#14B8A6", string selectedText = "#062825")
    {
        btn.BackgroundColor = selected ? Color.FromArgb(selectedBg) : Color.FromArgb("#0F172A");
        btn.TextColor = selected ? Color.FromArgb(selectedText) : Color.FromArgb("#CBD5E1");
        btn.FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
    }

    private async Task LoadPanicPinStatusAsync()
    {
        PinConfig? config = await _settingsService.GetPinConfigAsync();
        ApplyPanicPinStatusUi(config?.HasPanicPin == true);
    }

    private void ApplyPanicPinStatusUi(bool hasPanicPin)
    {
        _suppressPrefEvents = true;
        try
        {
            PrefPanicPinSwitch.IsToggled = hasPanicPin;
            PanicPinStatusLabel.Text = hasPanicPin ? "Configured (active on Calculator =)" : "Not configured";
            PanicPinStatusLabel.TextColor = hasPanicPin ? Color.FromArgb("#FDA4AF") : Color.FromArgb("#94A3B8");
            SetPanicPinBtn.Text = hasPanicPin ? "Change Panic Wipe PIN" : "Set Panic Wipe PIN";
        }
        finally
        {
            _suppressPrefEvents = false;
        }
    }

    private async void OnPrefPanicPinSwitchChanged(object? sender, ToggledEventArgs e)
    {
        if (_suppressPrefEvents)
            return;

        if (e.Value)
        {
            PinConfig? config = await _settingsService.GetPinConfigAsync();
            if (config?.HasPanicPin == true)
            {
                ApplyPanicPinStatusUi(true);
                return;
            }

            bool configured = await ConfigurePanicPinViaPromptAsync();
            if (!configured)
                ApplyPanicPinStatusUi(false);
        }
        else
        {
            PinConfig? config = await _settingsService.GetPinConfigAsync();
            if (config is not null && config.HasPanicPin)
            {
                PinConfig cleared = _pinSecurity.ClearPanicPin(config);
                await _settingsService.SavePinConfigAsync(cleared);
            }
            ApplyPanicPinStatusUi(false);
        }
    }

    private async void OnSetPanicPinClicked(object? sender, EventArgs e)
    {
        await ConfigurePanicPinViaPromptAsync();
    }

    private async Task<bool> ConfigurePanicPinViaPromptAsync()
    {
        string? newPin = await DisplayPromptAsync(
            "Panic Wipe PIN",
            "Enter a distinct 4-8 digit PIN (cannot match Secret or Decoy PIN):",
            maxLength: 8,
            keyboard: Keyboard.Numeric);
        if (string.IsNullOrWhiteSpace(newPin))
            return false;

        string? confirm = await DisplayPromptAsync(
            "Confirm Panic Wipe PIN",
            "Re-enter Panic Wipe PIN:",
            maxLength: 8,
            keyboard: Keyboard.Numeric);
        if (!string.Equals(newPin, confirm, StringComparison.Ordinal))
        {
            await DisplayAlert("Mismatch", "PINs did not match.", "OK");
            return false;
        }

        try
        {
            PinConfig? config = await _settingsService.GetPinConfigAsync();
            if (config is null)
                return false;

            PinConfig updated = await Task.Run(() => _pinSecurity.SetPanicPin(config, newPin.Trim()));
            await _settingsService.SavePinConfigAsync(updated);
            ApplyPanicPinStatusUi(true);
            await DisplayAlert("Saved", "Panic Wipe PIN configured.", "OK");
            return true;
        }
        catch (Exception ex)
        {
            await DisplayAlert("Invalid PIN", ex.Message, "OK");
            return false;
        }
    }

    private async Task RefreshMicStatusAsync()
    {
        bool granted = await _audioRecorder.HasMicrophonePermissionAsync();
        SettingsMicStatusLabel.Text = granted ? "Granted (silent recording ready)" : "Missing — tap Grant to enable recording";
        SettingsMicStatusLabel.TextColor = granted ? Color.FromArgb("#34D399") : Color.FromArgb("#F59E0B");
        SettingsMicBtn.IsVisible = !granted;
    }

    private async void OnSettingsGrantMicClicked(object? sender, EventArgs e)
    {
        _sessionCoordinator.IsSuppressingAutoLock = true;
        try
        {
            await _audioRecorder.RequestMicrophonePermissionAsync();
            await RefreshMicStatusAsync();
        }
        finally
        {
            _sessionCoordinator.IsSuppressingAutoLock = false;
        }
    }

    private async Task RefreshCameraStatusAsync()
    {
        PermissionStatus status = await Permissions.CheckStatusAsync<Permissions.Camera>();
        bool granted = status == PermissionStatus.Granted;
        SettingsCameraStatusLabel.Text = granted
            ? "Granted (silent video ready)"
            : "Missing — tap Grant to enable silent video";
        SettingsCameraStatusLabel.TextColor = granted ? Color.FromArgb("#34D399") : Color.FromArgb("#F59E0B");
        SettingsCameraBtn.IsVisible = !granted;
    }

    private async void OnSettingsGrantCameraClicked(object? sender, EventArgs e)
    {
        _sessionCoordinator.IsSuppressingAutoLock = true;
        try
        {
            await _audioRecorder.RequestVideoPermissionsAsync();
            await RefreshMicStatusAsync();
            await RefreshCameraStatusAsync();
        }
        finally
        {
            _sessionCoordinator.IsSuppressingAutoLock = false;
        }
    }

    private async Task LoadSosSettingsUiAsync()
    {
        _suppressPrefEvents = true;
        try
        {
            TrustedContactConfig sos = _settingsService.GetTrustedContactConfig();
            PrefSosEnableSwitch.IsToggled = sos.IsEnabled;
            SosTriggerCodeEntry.Text = string.IsNullOrWhiteSpace(sos.TriggerCode)
                ? TrustedContactConfig.DefaultTriggerCode
                : sos.TriggerCode;
            SosPhoneEntry.Text = sos.PhoneNumber;
            SosMessageEditor.Text = string.IsNullOrWhiteSpace(sos.CustomMessage)
                ? TrustedContactConfig.DefaultCustomMessage
                : sos.CustomMessage;
        }
        finally
        {
            _suppressPrefEvents = false;
        }

        await RefreshLocationStatusAsync();
    }

    private async Task RefreshLocationStatusAsync()
    {
        PermissionStatus status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
        bool granted = status == PermissionStatus.Granted;
        SosLocationStatusLabel.Text = granted
            ? "GPS permission granted (ready for silent SOS)"
            : "GPS permission needed for coordinates";
        SosLocationStatusLabel.TextColor = granted ? Color.FromArgb("#34D399") : Color.FromArgb("#F59E0B");
    }

    private async Task EnsureLocationPermissionAsync()
    {
        PermissionStatus status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
        if (status != PermissionStatus.Granted)
        {
            _sessionCoordinator.IsSuppressingAutoLock = true;
            try
            {
                await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            }
            finally
            {
                _sessionCoordinator.IsSuppressingAutoLock = false;
            }
        }

        await RefreshLocationStatusAsync();
    }

    private async void OnPrefSosSwitchChanged(object? sender, ToggledEventArgs e)
    {
        if (_suppressPrefEvents)
            return;

        if (e.Value)
            await EnsureLocationPermissionAsync();
    }

    private async void OnSaveSosSettingsClicked(object? sender, EventArgs e)
    {
        bool enabled = PrefSosEnableSwitch.IsToggled;
        string triggerCode = SosTriggerCodeEntry.Text?.Trim() ?? string.Empty;
        string phone = SosPhoneEntry.Text?.Trim() ?? string.Empty;
        string message = SosMessageEditor.Text?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(triggerCode))
        {
            triggerCode = TrustedContactConfig.DefaultTriggerCode;
            SosTriggerCodeEntry.Text = triggerCode;
        }
        else if (!triggerCode.All(char.IsAsciiDigit))
        {
            await DisplayAlert("Invalid Trigger Code", "Trigger code must contain digits (0-9) only.", "OK");
            return;
        }

        if (enabled && string.IsNullOrWhiteSpace(phone))
        {
            await DisplayAlert("Phone Required", "Enter a trusted contact phone number to enable covert SOS alerts.", "OK");
            return;
        }

        if (enabled)
            await EnsureLocationPermissionAsync();

        var config = new TrustedContactConfig
        {
            IsEnabled = enabled,
            PhoneNumber = phone,
            CustomMessage = string.IsNullOrWhiteSpace(message)
                ? TrustedContactConfig.DefaultCustomMessage
                : message,
            TriggerCode = triggerCode
        };

        _settingsService.SaveTrustedContactConfig(config);
        await DisplayAlert("Saved", enabled
            ? $"Covert SOS alert settings saved. Trigger silently with {triggerCode} = on Calculator."
            : "Covert SOS alert settings saved (currently disabled).", "OK");
    }

    private async void OnChangeRealPinClicked(object? sender, EventArgs e)
    {
        string? newPin = await DisplayPromptAsync("New Secret PIN", "Enter new 4-8 digit Secret Vault PIN:", maxLength: 8, keyboard: Keyboard.Numeric);
        if (string.IsNullOrWhiteSpace(newPin))
            return;

        string? confirm = await DisplayPromptAsync("Confirm Secret PIN", "Re-enter new Secret Vault PIN:", maxLength: 8, keyboard: Keyboard.Numeric);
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

            PinConfig updated = await Task.Run(() => _pinSecurity.UpdateRealPin(config, newPin.Trim()));
            await _settingsService.SavePinConfigAsync(updated);
            await DisplayAlert("Updated", "Secret Vault PIN updated.", "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Invalid PIN", ex.Message, "OK");
        }
    }

    private async void OnChangeDecoyPinClicked(object? sender, EventArgs e)
    {
        string? newPin = await DisplayPromptAsync("New Decoy PIN", "Enter new 4-8 digit Decoy Vault PIN:", maxLength: 8, keyboard: Keyboard.Numeric);
        if (string.IsNullOrWhiteSpace(newPin))
            return;

        string? confirm = await DisplayPromptAsync("Confirm Decoy PIN", "Re-enter new Decoy Vault PIN:", maxLength: 8, keyboard: Keyboard.Numeric);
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
            await DisplayAlert("Updated", "Decoy Vault PIN updated.", "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Invalid PIN", ex.Message, "OK");
        }
    }

    private async void OnExportBackupClicked(object? sender, EventArgs e)
    {
        bool confirm = await DisplayAlert(
            "Export Backup",
            "Export backup? It will be saved to your Downloads folder with a harmless name.",
            "Export",
            "Cancel");

        if (!confirm)
            return;

        ExportBackupBtn.IsEnabled = false;
        ExportBackupBtn.Text = "Exporting Backup...";

        try
        {
            string realDir = Path.Combine(FileSystem.AppDataDirectory, "vault_data", "real");
            string fileName = BackupService.GenerateHarmlessBackupFileName();

#if ANDROID
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                string tempZipPath = Path.Combine(FileSystem.CacheDirectory, fileName);
                try
                {
                    await _backupService.ExportEncryptedBackupAsync(realDir, tempZipPath);
                    await SaveZipToAndroidDownloadsMediaStoreAsync(tempZipPath, fileName);
                }
                finally
                {
                    VaultCryptoService.SecureDeleteFile(tempZipPath);
                }
            }
            else
            {
                PermissionStatus status = await Permissions.CheckStatusAsync<Permissions.StorageWrite>();
                if (status != PermissionStatus.Granted)
                {
                    _sessionCoordinator.IsSuppressingAutoLock = true;
                    try
                    {
                        status = await Permissions.RequestAsync<Permissions.StorageWrite>();
                    }
                    finally
                    {
                        _sessionCoordinator.IsSuppressingAutoLock = false;
                    }
                }

                if (status != PermissionStatus.Granted)
                {
                    await DisplayAlert("Permission Required", "Storage permission is required to save backups to Downloads.", "OK");
                    return;
                }

#pragma warning disable CS0618
                string? downloadsDir = global::Android.OS.Environment
                    .GetExternalStoragePublicDirectory(global::Android.OS.Environment.DirectoryDownloads)?
                    .AbsolutePath;
#pragma warning restore CS0618

                if (string.IsNullOrWhiteSpace(downloadsDir))
                    throw new DirectoryNotFoundException("Android Downloads directory is unavailable.");

                string destZipPath = Path.Combine(downloadsDir, fileName);
                await _backupService.ExportEncryptedBackupAsync(realDir, destZipPath);
            }
#else
            string fallbackDir = Path.Combine(FileSystem.AppDataDirectory, "backups");
            await _backupService.ExportEncryptedBackupAsync(realDir, Path.Combine(fallbackDir, fileName));
#endif

            await DisplayAlert("Backup Complete", $"Backup saved successfully ({fileName}).", "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Backup Failed", ex.Message, "OK");
        }
        finally
        {
            ExportBackupBtn.IsEnabled = true;
            ExportBackupBtn.Text = "Export Encrypted Backup";
        }
    }

#if ANDROID
    private static async Task SaveZipToAndroidDownloadsMediaStoreAsync(string sourceZipPath, string fileName)
    {
        global::Android.Content.ContentResolver? resolver = global::Android.App.Application.Context.ContentResolver;
        if (resolver is null)
            throw new InvalidOperationException("Android ContentResolver is unavailable.");

        var values = new global::Android.Content.ContentValues();
        values.Put(global::Android.Provider.MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(global::Android.Provider.MediaStore.IMediaColumns.MimeType, "application/zip");
        values.Put(global::Android.Provider.MediaStore.IMediaColumns.RelativePath, global::Android.OS.Environment.DirectoryDownloads);

        global::Android.Net.Uri? uri = resolver.Insert(global::Android.Provider.MediaStore.Downloads.ExternalContentUri!, values);
        if (uri is null)
            throw new IOException("Unable to create backup file in Downloads.");

        try
        {
            await using Stream? outputStream = resolver.OpenOutputStream(uri);
            if (outputStream is null)
                throw new IOException("Unable to open Downloads output stream.");

            await using var inputStream = new FileStream(sourceZipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await inputStream.CopyToAsync(outputStream);
            await outputStream.FlushAsync();
        }
        catch
        {
            try
            {
                resolver.Delete(uri, null, null);
            }
            catch
            {
            }
            throw;
        }
    }
#endif

    private async void OnResetAllDataClicked(object? sender, EventArgs e)
    {
        bool first = await DisplayAlert(
            "Reset All Vault Data?",
            "This permanently deletes all encrypted photos, voice recordings, and both PINs.",
            "Continue",
            "Cancel");

        if (!first)
            return;

        bool second = await DisplayAlert(
            "Final Confirmation",
            "Are you completely sure? This cannot be undone.",
            "Wipe Everything",
            "Cancel");

        if (!second)
            return;

        await _stealthCoordinator.StopRecordingIfActiveAsync();
        StopPlaybackAndCleanupTemp();
        await _vaultStorage.ClearAllVaultDataAsync();
        await _settingsService.ResetAllSettingsAsync();
        _sessionCoordinator.OpenSetup();
    }

    #endregion

    private void StopPlaybackAndCleanupTemp()
    {
        _playerTimer.Stop();
        _audioPlayer.StopAndCleanup();
        _activeRecording = null;
        VaultVideoPlayer.StopPlayback();
        CleanupVideoTempFile();
        CleanupShareTempFile();
    }

    private void CleanupVideoTempFile()
    {
        if (!string.IsNullOrWhiteSpace(_pendingVideoPlaybackTempFile))
        {
            VaultCryptoService.SecureDeleteFile(_pendingVideoPlaybackTempFile);
            _pendingVideoPlaybackTempFile = null;
        }
    }

    private void CleanupShareTempFile()
    {
        if (!string.IsNullOrWhiteSpace(_pendingShareTempFile))
        {
            VaultCryptoService.SecureDeleteFile(_pendingShareTempFile);
            _pendingShareTempFile = null;
        }
    }

    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalHours >= 1
            ? duration.ToString(@"hh\:mm\:ss")
            : duration.ToString(@"mm\:ss");
}
