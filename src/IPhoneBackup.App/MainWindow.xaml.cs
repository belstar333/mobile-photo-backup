using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IPhoneBackup.App.Services;
using IPhoneBackup.Core.Models;
using IPhoneBackup.Core.Services;
using Microsoft.Win32;

namespace IPhoneBackup.App;

public partial class MainWindow : Window
{
    private enum LoadedMediaSource
    {
        None,
        AppleAfc,
        AndroidAdb,
        AndroidMtp
    }

    private readonly AfcMediaSource _source = new();
    private readonly BackupAnalyzer _analyzer = new();
    private readonly DeviceRegistry _deviceRegistry = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "IPhonePhotoBackup",
        "devices.json"));
    private readonly MediaCatalogCache _mediaCatalogCache = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "IPhonePhotoBackup",
        "CatalogCache"));
    private readonly ICollectionView _mediaView;
    private readonly Stopwatch _backupStopwatch = new();
    private readonly Stopwatch _busyStopwatch = new();
    private readonly AppPreferencesStore _preferencesStore = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "IPhonePhotoBackup",
        "settings.json"));
    private readonly UiTextLocalizer _uiTextLocalizer;
    private CancellationTokenSource? _operationCts;
    private CancellationTokenSource? _previewCts;
    private BackupAnalysisResult? _analysis;
    private DeviceInfo? _connectedDevice;
    private string? _adbExecutablePath;
    private string _currentSection = "Home";
    private AppPreferences _preferences = new();
    private DispatcherTimer? _toastTimer;
    private readonly DispatcherTimer _appleConnectionTimer;
    private readonly DispatcherTimer _busyProgressTimer;
    private bool _settingsReady;
    private bool _syncingAndroidMode;
    private bool _syncingAaeOption;
    private bool _syncingMtpScanOption;
    private bool _checkingAppleConnection;
    private bool _busy;
    private int? _busyExpectedItems;
    private int? _busyKnownTotalItems;
    private TimeSpan? _busyExpectedDuration;
    private int _busyProcessedItems;
    private long _busyProcessedBytes;
    private double? _busyExplicitPercent;
    private int _appleMissingPolls;
    private LoadedMediaSource _loadedMediaSource;
    private string? _loadedMediaDeviceId;

    private static readonly HashSet<string> PcPhotoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".heic", ".heif", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".dng"
    };

    private static readonly HashSet<string> PcVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".m4v", ".avi", ".mkv", ".wmv", ".3gp", ".webm"
    };

    private static readonly HashSet<string> PcSidecarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".aae", ".xmp"
    };

    public MainWindow()
    {
        InitializeComponent();
        _appleConnectionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _appleConnectionTimer.Tick += AppleConnectionTimer_Tick;
        _busyProgressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _busyProgressTimer.Tick += (_, _) => UpdateBusyProgressDisplay();
        DataContext = this;
        PcAppleDestinationBox.Text = FindICloudPhotosFolder() ?? string.Empty;
        _preferences = _preferencesStore.Load();
        _uiTextLocalizer = new UiTextLocalizer(this);
        _mediaView = CollectionViewSource.GetDefaultView(MediaItems);
        _mediaView.Filter = FilterMedia;
        _adbExecutablePath = AdbLocator.FindExecutable();
        AdbStatusText.Text = _adbExecutablePath is null
            ? "ADB 없음 · Android SDK Platform-Tools를 설치하거나 adb.exe 위치를 선택하세요."
            : $"ADB 준비됨 · {_adbExecutablePath}";
        var requestedLanguage = Environment.GetCommandLineArgs()
            .FirstOrDefault(argument => argument.StartsWith("--ui-language=", StringComparison.OrdinalIgnoreCase))?
            .Split('=', 2)[1];
        if (requestedLanguage is not null)
        {
            _preferences.Language = string.Equals(requestedLanguage, "korean", StringComparison.OrdinalIgnoreCase)
                || string.Equals(requestedLanguage, "ko", StringComparison.OrdinalIgnoreCase)
                ? "Korean"
                : "English";
        }
        var requestedMode = Environment.GetCommandLineArgs()
            .FirstOrDefault(argument => argument.StartsWith("--ui-mode=", StringComparison.OrdinalIgnoreCase))?
            .Split('=', 2)[1];
        ModeCombo.SelectedIndex = string.Equals(requestedMode, "advanced", StringComparison.OrdinalIgnoreCase)
                                  || requestedMode is null && _preferences.UiMode == "Advanced"
            ? 1
            : 0;
        _preferences.UiMode = ModeCombo.SelectedIndex == 1 ? "Advanced" : "Simple";
        ApplyPreferencesToControls();
        _uiTextLocalizer.SetLanguage(_preferences.Language);
        _settingsReady = true;
        var requestedSection = Environment.GetCommandLineArgs()
            .FirstOrDefault(argument => argument.StartsWith("--ui-section=", StringComparison.OrdinalIgnoreCase))?
            .Split('=', 2)[1];
        _currentSection = requestedSection?.ToLowerInvariant() switch
        {
            "apple" => "Apple",
            "android" => "Android",
            "pc" => "PcTransfer",
            "history" => "History",
            "settings" => "Settings",
            _ => "Home"
        };
        GetNavigationButton(_currentSection).IsChecked = true;
        ApplyUiMode(save: false);
        ApplyNavigation(_currentSection);
        SyncDestinationUi();
        Loaded += async (_, _) =>
        {
            _uiTextLocalizer.ApplyCurrentLanguage();
            await RefreshDevicesAsync(showBusyOverlay: false);
            await RefreshAdbDevicesAsync(updateFooter: false,
                autoLoadFiles: _preferences.AutoLoadAndroidFiles && MediaItems.Count == 0,
                showBusyOverlay: false);
            await RefreshAndroidDevicesAsync(updateFooter: false,
                autoLoadFiles: _preferences.AutoLoadAndroidFiles && MediaItems.Count == 0,
                showBusyOverlay: false);
            _appleConnectionTimer.Start();
        };
        Closing += MainWindow_Closing;
    }

    public ObservableCollection<MediaItem> MediaItems { get; } = [];
    public ObservableCollection<PcTransferItem> PcTransferItems { get; } = [];
    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshDevicesAsync();
    private async void AdbRefreshButton_Click(object sender, RoutedEventArgs e) =>
        await RefreshAdbDevicesAsync(updateFooter: true, autoLoadFiles: true);
    private async void AndroidRefreshButton_Click(object sender, RoutedEventArgs e) =>
        await RefreshAndroidDevicesAsync(updateFooter: true, autoLoadFiles: true);

    private void ModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_settingsReady || AdvancedModeView is null || SimpleModeView is null)
        {
            return;
        }
        ApplyUiMode(save: true);
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_settingsReady || LanguageCombo.SelectedItem is not ComboBoxItem { Tag: string language })
        {
            return;
        }

        _preferences.Language = language.Equals("Korean", StringComparison.OrdinalIgnoreCase)
            ? "Korean"
            : "English";
        _uiTextLocalizer.SetLanguage(_preferences.Language);
        _mediaView.Refresh();
        MediaGrid.Items.Refresh();
        PcTransferGrid.Items.Refresh();
        _preferencesStore.Save(_preferences);
        ShowToast(
            _preferences.Language == "English" ? "Language changed" : "언어 변경",
            _preferences.Language == "English"
                ? "English is now the display language."
                : "한국어가 화면 언어로 적용되었습니다.");
    }

    private void ApplyUiMode(bool save)
    {
        var advanced = ModeCombo.SelectedIndex == 1;
        ApplyModeWindowMetrics(advanced);
        if (advanced)
        {
            DeviceCombo.SelectedItem = SimpleDeviceCombo.SelectedItem ?? DeviceCombo.SelectedItem;
            AdbDeviceCombo.SelectedItem = SimpleAdbDeviceCombo.SelectedItem ?? AdbDeviceCombo.SelectedItem;
            AndroidDeviceCombo.SelectedItem = SimpleAndroidDeviceCombo.SelectedItem ?? AndroidDeviceCombo.SelectedItem;
            AdbDcimCheck.IsChecked = SimpleAdbDcimCheck.IsChecked;
            AdbPicturesCheck.IsChecked = SimpleAdbPicturesCheck.IsChecked;
            AdbMoviesCheck.IsChecked = SimpleAdbMoviesCheck.IsChecked;
            IncludeAaeCheck.IsChecked = SimpleIncludeAaeCheck.IsChecked;
            SearchBox.Text = SimpleSearchBox.Text;
        }
        else
        {
            SimpleDeviceCombo.SelectedItem = DeviceCombo.SelectedItem ?? SimpleDeviceCombo.SelectedItem;
            SimpleAdbDeviceCombo.SelectedItem = AdbDeviceCombo.SelectedItem ?? SimpleAdbDeviceCombo.SelectedItem;
            SimpleAndroidDeviceCombo.SelectedItem = AndroidDeviceCombo.SelectedItem ?? SimpleAndroidDeviceCombo.SelectedItem;
            SimpleAdbDcimCheck.IsChecked = AdbDcimCheck.IsChecked;
            SimpleAdbPicturesCheck.IsChecked = AdbPicturesCheck.IsChecked;
            SimpleAdbMoviesCheck.IsChecked = AdbMoviesCheck.IsChecked;
            SimpleIncludeAaeCheck.IsChecked = IncludeAaeCheck.IsChecked;
            SimpleSearchBox.Text = SearchBox.Text;
        }
        AdvancedFooterActions.Visibility = advanced ? Visibility.Visible : Visibility.Collapsed;
        SimpleFooterActions.Visibility = advanced ? Visibility.Collapsed : Visibility.Visible;
        ApplyNavigation(_currentSection);
        if (save)
        {
            _preferences.UiMode = advanced ? "Advanced" : "Simple";
            SyncModeSettingsSelection(advanced);
            _preferencesStore.Save(_preferences);
            ShowToast("화면 모드 변경", advanced ? "Advanced mode가 적용되었습니다." : "Simple mode가 적용되었습니다.");
        }
    }

    private void ApplyModeWindowMetrics(bool advanced)
    {
        var sidebarWidth = advanced ? 210d : 180d;
        SidebarBorder.Width = sidebarWidth;
        var contentMargin = new Thickness(sidebarWidth + 18, 18, 18, 18);
        SimpleModeView.Margin = contentMargin;
        AdvancedModeView.Margin = contentMargin;
        PcTransferView.Margin = contentMargin;
        HistoryView.Margin = contentMargin;
        SettingsView.Margin = contentMargin;
        ProgressFooter.Margin = new Thickness(sidebarWidth, 0, 0, 0);

        MinWidth = advanced ? 1180 : 1020;
        MinHeight = advanced ? 760 : 680;
        if (WindowState != WindowState.Normal)
        {
            return;
        }

        var targetWidth = advanced ? 1600d : 1180d;
        var targetHeight = advanced ? 1000d : 760d;
        Width = Math.Min(targetWidth, SystemParameters.WorkArea.Width);
        Height = Math.Min(targetHeight, SystemParameters.WorkArea.Height);
        Left = Math.Max(SystemParameters.WorkArea.Left,
            SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2);
        Top = Math.Max(SystemParameters.WorkArea.Top,
            SystemParameters.WorkArea.Top + (SystemParameters.WorkArea.Height - Height) / 2);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }
        if (e.ClickCount == 2)
        {
            ToggleMaximized();
            return;
        }
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeButton_Click(object sender, RoutedEventArgs e) => ToggleMaximized();
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => SettingsNavButton.IsChecked = true;

    private void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        SettingsNavButton.IsChecked = true;
        ShowToast("연결 가이드", "설정 화면 오른쪽에서 Apple·ADB·MTP 연결 방법을 확인하세요.");
    }

    private void NavigationButton_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string section } && SimpleModeView is not null)
        {
            ApplyNavigation(section);
            if (IsLoaded)
            {
                ShowToast("화면 이동", section switch
                {
                    "Apple" => "Apple 백업 화면을 열었습니다.",
                    "Android" => "Android 백업 화면을 열었습니다.",
                    "PcTransfer" => "PC 파일을 휴대폰으로 보내는 화면을 열었습니다.",
                    "History" => "최근 백업 결과를 표시합니다.",
                    "Settings" => "변경한 설정은 자동 저장됩니다.",
                    _ => "백업 대시보드를 열었습니다."
                });
            }
        }
    }

    private void ApplyNavigation(string section)
    {
        _currentSection = section;
        var advanced = ModeCombo?.SelectedIndex == 1;
        var isHistory = section == "History";
        var isSettings = section == "Settings";
        var isPcTransfer = section == "PcTransfer";
        var isBackupPage = !isHistory && !isSettings && !isPcTransfer;
        var home = section == "Home";
        var apple = section == "Apple";
        var android = section == "Android";

        if (SimpleModeView is not null)
        {
            SimpleModeView.Visibility = isBackupPage && (!advanced || home) ? Visibility.Visible : Visibility.Collapsed;
            AdvancedModeView.Visibility = advanced && isBackupPage && !home ? Visibility.Visible : Visibility.Collapsed;
            AdvancedDashboardView.Visibility = advanced && home ? Visibility.Visible : Visibility.Collapsed;
            HistoryView.Visibility = isHistory ? Visibility.Visible : Visibility.Collapsed;
            SettingsView.Visibility = isSettings ? Visibility.Visible : Visibility.Collapsed;
            PcTransferView.Visibility = isPcTransfer ? Visibility.Visible : Visibility.Collapsed;
            ProgressFooter.Visibility = isBackupPage && (advanced || section != "Home")
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        _mediaView.Refresh();
        UpdateSelectionSummary();
        if (isBackupPage && !IsLoadedMediaVisibleForCurrentSection())
        {
            SetPreviewSource(null);
            SetPreviewDetailsEmpty();
            SetPreviewPlaceholder(apple
                ? "Apple 장치에서 불러온 사진과 영상만 이 화면에 표시됩니다."
                : "Android 장치에서 불러온 사진과 영상만 이 화면에 표시됩니다.");
            CountText.Text = apple ? "Apple 파일 0개" : "Android 파일 0개";
        }

        if (!isBackupPage)
        {
            return;
        }

        SimpleLandingView.Visibility = !advanced && home ? Visibility.Visible : Visibility.Collapsed;
        AdvancedAppleHero.Visibility = apple ? Visibility.Visible : Visibility.Collapsed;
        AdvancedAndroidHero.Visibility = android ? Visibility.Visible : Visibility.Collapsed;
        AdvancedAppleSection.Visibility = android ? Visibility.Collapsed : Visibility.Visible;
        AdvancedAndroidSection.Visibility = apple ? Visibility.Collapsed : Visibility.Visible;
        IncludeAaeCheck.Visibility = apple ? Visibility.Visible : Visibility.Collapsed;
        SimpleIncludeAaeCheck.Visibility = apple ? Visibility.Visible : Visibility.Collapsed;
        SupplementalBackupButton.Visibility = apple ? Visibility.Visible : Visibility.Collapsed;
        SimplePtpButton.Visibility = apple ? Visibility.Visible : Visibility.Collapsed;
        UpdateAdvancedSummaryStrip();

        if (home)
        {
            SetSimpleMethodColumns(showApple: true, showAndroid: true);
        }
        else if (apple)
        {
            SetSimpleMethodColumns(showApple: true, showAndroid: false);
        }
        else
        {
            SetSimpleMethodColumns(showApple: false, showAndroid: true);
        }
    }

    private void SetSimpleMethodColumns(bool showApple, bool showAndroid)
    {
        SimpleAppleColumn.Width = showApple ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        SimpleFirstGapColumn.Width = showApple && showAndroid ? new GridLength(12) : new GridLength(0);
        SimpleAdbColumn.Width = showAndroid ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        SimpleSecondGapColumn.Width = showAndroid ? new GridLength(12) : new GridLength(0);
        SimpleMtpColumn.Width = showAndroid ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        SimpleAppleCard.Visibility = showApple ? Visibility.Visible : Visibility.Collapsed;
        SimpleAdbCard.Visibility = showAndroid ? Visibility.Visible : Visibility.Collapsed;
        SimpleMtpCard.Visibility = showAndroid ? Visibility.Visible : Visibility.Collapsed;
    }

    private RadioButton GetNavigationButton(string section) => section switch
    {
        "Apple" => AppleNavButton,
        "Android" => AndroidNavButton,
        "PcTransfer" => PcNavButton,
        "History" => HistoryNavButton,
        "Settings" => SettingsNavButton,
        _ => HomeNavButton
    };

    private void SimpleLandingAppleButton_Click(object sender, RoutedEventArgs e) => AppleNavButton.IsChecked = true;
    private void SimpleLandingAndroidButton_Click(object sender, RoutedEventArgs e) => AndroidNavButton.IsChecked = true;
    private void UseSimpleModeButton_Click(object sender, RoutedEventArgs e) => ModeCombo.SelectedIndex = 0;
    private void UseAdvancedModeButton_Click(object sender, RoutedEventArgs e) => ModeCombo.SelectedIndex = 1;

    private void SettingsMode_Checked(object sender, RoutedEventArgs e)
    {
        if (!_settingsReady)
        {
            return;
        }

        ModeCombo.SelectedIndex = SettingsAdvancedModeRadio.IsChecked == true ? 1 : 0;
    }

    private void SettingsToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsReady)
        {
            return;
        }

        _preferences.AutoLoadAppleFiles = AutoLoadAppleCheck.IsChecked == true;
        _preferences.AutoLoadAndroidFiles = AutoLoadAndroidCheck.IsChecked == true;
        _preferences.IncludeAaeFiles = DefaultIncludeAaeCheck.IsChecked == true;
        _preferences.AutoSelectNeededFiles = AutoSelectNeededCheck.IsChecked == true;
        _preferences.ShowActionNotifications = ShowNotificationsCheck.IsChecked == true;
        _preferences.VerifyNewFilesWithSha256 = DefaultHashCheck.IsChecked == true;
        HashCheck.IsChecked = _preferences.VerifyNewFilesWithSha256;
        SyncIncludeAaeControls(_preferences.IncludeAaeFiles);
        ApplyAaeSelection(_preferences.IncludeAaeFiles);
        _preferencesStore.Save(_preferences);
        ShowToast("설정 저장", "변경한 자동화 및 검증 옵션을 저장했습니다.");
    }

    private void IncludeAaeCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsReady || _syncingAaeOption)
        {
            return;
        }

        var include = ReferenceEquals(sender, SimpleIncludeAaeCheck)
            ? SimpleIncludeAaeCheck.IsChecked == true
            : IncludeAaeCheck.IsChecked == true;
        SyncIncludeAaeControls(include);
        _preferences.IncludeAaeFiles = include;
        _preferencesStore.Save(_preferences);
        ApplyAaeSelection(include);
        ShowToast("AAE 백업 옵션", include
            ? "AAE 편집 정보 파일을 AFC 백업에 포함합니다."
            : "AAE 편집 정보 파일을 AFC 백업에서 제외합니다.");
        UpdateAdvancedSummaryStrip();
    }

    private void MtpFastScanCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsReady || _syncingMtpScanOption)
        {
            return;
        }

        var enabled = ReferenceEquals(sender, SimpleMtpFastScanCheck)
            ? SimpleMtpFastScanCheck.IsChecked == true
            : ReferenceEquals(sender, DefaultMtpFastScanCheck)
                ? DefaultMtpFastScanCheck.IsChecked == true
                : MtpFastScanCheck.IsChecked == true;
        SyncMtpFastScanControls(enabled);
        _preferences.MtpCameraRollOnly = enabled;
        _preferencesStore.Save(_preferences);
        if (_loadedMediaSource == LoadedMediaSource.AndroidMtp)
        {
            ClearLoadedMediaItems(
                LoadedMediaSource.AndroidMtp,
                "MTP 검색 범위가 변경되어 기존 목록을 비웠습니다. MTP 새로고침을 눌러 주세요.");
        }
        ShowToast("MTP 검색 범위", enabled
            ? "카메라/DCIM 폴더만 빠르게 검색합니다."
            : "Pictures·Movies를 포함한 전체 저장소를 검색합니다.");
        UpdateAdvancedSummaryStrip();
    }

    private void AdvancedSummaryOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_settingsReady)
        {
            UpdateAdvancedSummaryStrip();
        }
    }

    private void SyncMtpFastScanControls(bool enabled)
    {
        var restoreReady = _settingsReady;
        _syncingMtpScanOption = true;
        _settingsReady = false;
        MtpFastScanCheck.IsChecked = enabled;
        SimpleMtpFastScanCheck.IsChecked = enabled;
        DefaultMtpFastScanCheck.IsChecked = enabled;
        _settingsReady = restoreReady;
        _syncingMtpScanOption = false;
    }

    private void SyncIncludeAaeControls(bool include)
    {
        var restoreReady = _settingsReady;
        _syncingAaeOption = true;
        _settingsReady = false;
        IncludeAaeCheck.IsChecked = include;
        SimpleIncludeAaeCheck.IsChecked = include;
        DefaultIncludeAaeCheck.IsChecked = include;
        _settingsReady = restoreReady;
        _syncingAaeOption = false;
    }

    private void ApplyAaeSelection(bool include)
    {
        if (_loadedMediaSource != LoadedMediaSource.AppleAfc)
        {
            return;
        }

        foreach (var item in MediaItems.Where(IsAaeFile))
        {
            item.IsSelected = include;
        }

        UpdateSelectionSummary();
    }

    private void SettingsBackupDefault_Changed(object sender, RoutedEventArgs e)
    {
        if (!_settingsReady)
        {
            return;
        }

        _preferences.FolderLayout = SettingsPreserveLayoutRadio.IsChecked == true
            ? "PreserveDcim"
            : "SeparateByMediaType";
        _preferences.ExistingFilePolicy = SettingsOverwriteRadio.IsChecked == true
            ? "Overwrite"
            : "SkipExact";
        FolderLayoutCombo.SelectedIndex = _preferences.FolderLayout == "PreserveDcim" ? 1 : 0;
        ExistingPolicyCombo.SelectedIndex = _preferences.ExistingFilePolicy == "Overwrite" ? 1 : 0;
        _preferencesStore.Save(_preferences);
        ShowToast("기본 백업 옵션 저장", "새 백업 작업부터 변경한 기본값을 사용합니다.");
    }

    private void ResetSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _settingsReady = false;
        _preferences = new AppPreferences();
        ModeCombo.SelectedIndex = 0;
        ApplyPreferencesToControls();
        _settingsReady = true;
        _uiTextLocalizer.SetLanguage(_preferences.Language);
        ApplyUiMode(save: false);
        _preferencesStore.Save(_preferences);
        ShowToast("설정 초기화", "권장 기본 설정으로 되돌렸습니다.");
    }

    private void AdvancedAndroidTab_Checked(object sender, RoutedEventArgs e)
    {
        if (AdvancedAdbPanel is null || AdvancedMtpPanel is null)
        {
            return;
        }

        var showAdb = AdvancedAdbTab.IsChecked == true;
        AdvancedAdbPanel.Visibility = showAdb ? Visibility.Visible : Visibility.Collapsed;
        AdvancedMtpPanel.Visibility = showAdb ? Visibility.Collapsed : Visibility.Visible;
        AdvancedAndroidAdbNotice.Visibility = showAdb ? Visibility.Visible : Visibility.Collapsed;
        AdvancedAndroidMtpNotice.Visibility = showAdb ? Visibility.Collapsed : Visibility.Visible;
        UpdateAdvancedSummaryStrip();
        if (!_syncingAndroidMode && AdvancedAndroidHeroAdbRadio is not null)
        {
            _syncingAndroidMode = true;
            AdvancedAndroidHeroAdbRadio.IsChecked = showAdb;
            AdvancedAndroidHeroMtpRadio.IsChecked = !showAdb;
            _syncingAndroidMode = false;
        }
    }

    private void AdvancedAndroidHeroMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingAndroidMode || AdvancedAdbTab is null)
        {
            return;
        }

        _syncingAndroidMode = true;
        var showAdb = AdvancedAndroidHeroAdbRadio.IsChecked == true;
        AdvancedAdbTab.IsChecked = showAdb;
        AdvancedMtpTab.IsChecked = !showAdb;
        AdvancedAdbPanel.Visibility = showAdb ? Visibility.Visible : Visibility.Collapsed;
        AdvancedMtpPanel.Visibility = showAdb ? Visibility.Collapsed : Visibility.Visible;
        AdvancedAndroidAdbNotice.Visibility = showAdb ? Visibility.Visible : Visibility.Collapsed;
        AdvancedAndroidMtpNotice.Visibility = showAdb ? Visibility.Collapsed : Visibility.Visible;
        UpdateAdvancedSummaryStrip();
        _syncingAndroidMode = false;
        if (IsLoaded)
        {
            ShowToast("Android 연결 방식", showAdb
                ? "ADB Pull을 선택했습니다. USB 디버깅과 RSA 허용을 확인하세요."
                : "MTP를 선택했습니다. 휴대폰 USB 설정에서 파일 전송을 선택하세요.");
        }
    }

    private async void AdvancedAppleHeroRefreshButton_Click(object sender, RoutedEventArgs e) =>
        await RefreshDevicesAsync(forceAutoLoad: true);

    private void OpenDestinationButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DestinationBox.Text) || !Directory.Exists(DestinationBox.Text))
        {
            ShowError("먼저 유효한 백업 저장 폴더를 선택해 주세요.");
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DestinationBox.Text}\"") { UseShellExecute = true });
    }

    private void ApplyPreferencesToControls()
    {
        var restoreReady = _settingsReady;
        _settingsReady = false;
        LanguageCombo.SelectedIndex = _preferences.Language == "Korean" ? 1 : 0;
        SettingsSimpleModeRadio.IsChecked = _preferences.UiMode != "Advanced";
        SettingsAdvancedModeRadio.IsChecked = _preferences.UiMode == "Advanced";
        AutoLoadAppleCheck.IsChecked = _preferences.AutoLoadAppleFiles;
        AutoLoadAndroidCheck.IsChecked = _preferences.AutoLoadAndroidFiles;
        MtpFastScanCheck.IsChecked = _preferences.MtpCameraRollOnly;
        SimpleMtpFastScanCheck.IsChecked = _preferences.MtpCameraRollOnly;
        DefaultMtpFastScanCheck.IsChecked = _preferences.MtpCameraRollOnly;
        DefaultIncludeAaeCheck.IsChecked = _preferences.IncludeAaeFiles;
        AutoSelectNeededCheck.IsChecked = _preferences.AutoSelectNeededFiles;
        ShowNotificationsCheck.IsChecked = _preferences.ShowActionNotifications;
        SettingsSeparateLayoutRadio.IsChecked = _preferences.FolderLayout != "PreserveDcim";
        SettingsPreserveLayoutRadio.IsChecked = _preferences.FolderLayout == "PreserveDcim";
        SettingsSkipExactRadio.IsChecked = _preferences.ExistingFilePolicy != "Overwrite";
        SettingsOverwriteRadio.IsChecked = _preferences.ExistingFilePolicy == "Overwrite";
        DefaultHashCheck.IsChecked = _preferences.VerifyNewFilesWithSha256;
        FolderLayoutCombo.SelectedIndex = _preferences.FolderLayout == "PreserveDcim" ? 1 : 0;
        ExistingPolicyCombo.SelectedIndex = _preferences.ExistingFilePolicy == "Overwrite" ? 1 : 0;
        HashCheck.IsChecked = _preferences.VerifyNewFilesWithSha256;
        IncludeAaeCheck.IsChecked = _preferences.IncludeAaeFiles;
        SimpleIncludeAaeCheck.IsChecked = _preferences.IncludeAaeFiles;
        _settingsReady = restoreReady;
    }

    private void SyncModeSettingsSelection(bool advanced)
    {
        var restoreReady = _settingsReady;
        _settingsReady = false;
        SettingsSimpleModeRadio.IsChecked = !advanced;
        SettingsAdvancedModeRadio.IsChecked = advanced;
        _settingsReady = restoreReady;
    }

    private async void SimpleAppleRefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshDevicesAsync();

    private void SimpleAppleLoadButton_Click(object sender, RoutedEventArgs e)
    {
        DeviceCombo.SelectedItem = SimpleDeviceCombo.SelectedItem;
        ScanButton_Click(sender, e);
    }

    private void SimpleChooseAdbButton_Click(object sender, RoutedEventArgs e) => ChooseAdbButton_Click(sender, e);
    private async void SimpleAdbRefreshButton_Click(object sender, RoutedEventArgs e)
    {
        AdbDcimCheck.IsChecked = SimpleAdbDcimCheck.IsChecked;
        AdbPicturesCheck.IsChecked = SimpleAdbPicturesCheck.IsChecked;
        AdbMoviesCheck.IsChecked = SimpleAdbMoviesCheck.IsChecked;
        await RefreshAdbDevicesAsync(updateFooter: true, autoLoadFiles: true);
    }

    private void SimpleAdbBackupButton_Click(object sender, RoutedEventArgs e)
    {
        AdbDeviceCombo.SelectedItem = SimpleAdbDeviceCombo.SelectedItem;
        AdbDcimCheck.IsChecked = SimpleAdbDcimCheck.IsChecked;
        AdbPicturesCheck.IsChecked = SimpleAdbPicturesCheck.IsChecked;
        AdbMoviesCheck.IsChecked = SimpleAdbMoviesCheck.IsChecked;
        AdbBackupButton_Click(sender, e);
    }

    private async void SimpleMtpRefreshButton_Click(object sender, RoutedEventArgs e) =>
        await RefreshAndroidDevicesAsync(updateFooter: true, autoLoadFiles: true);

    private void SimpleMtpBackupButton_Click(object sender, RoutedEventArgs e)
    {
        AndroidDeviceCombo.SelectedItem = SimpleAndroidDeviceCombo.SelectedItem;
        AndroidBackupButton_Click(sender, e);
    }

    private void SimpleSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchBox is null || SearchBox.Text == SimpleSearchBox.Text)
        {
            return;
        }
        SearchBox.Text = SimpleSearchBox.Text;
    }

    private void SimplePauseButton_Click(object sender, RoutedEventArgs e) => PauseButton_Click(sender, e);
    private void SimplePtpButton_Click(object sender, RoutedEventArgs e) => SupplementalBackupButton_Click(sender, e);
    private void SimpleBackupButton_Click(object sender, RoutedEventArgs e) => BackupButton_Click(sender, e);

    private async void ChooseAdbButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Android SDK Platform-Tools의 adb.exe 선택",
            Filter = "Android Debug Bridge (adb.exe)|adb.exe|실행 파일 (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (!Path.GetFileName(dialog.FileName).Equals("adb.exe", StringComparison.OrdinalIgnoreCase))
        {
            ShowError("Android SDK Platform-Tools 폴더의 adb.exe를 선택해 주세요.");
            return;
        }

        _adbExecutablePath = dialog.FileName;
        await RefreshAdbDevicesAsync(updateFooter: true, autoLoadFiles: true);
    }

    private async Task RefreshAdbDevicesAsync(bool updateFooter, bool autoLoadFiles, bool showBusyOverlay = true)
    {
        if (_busy)
        {
            return;
        }

        _adbExecutablePath = AdbLocator.FindExecutable(_adbExecutablePath);
        if (_adbExecutablePath is null)
        {
            AdbDeviceCombo.ItemsSource = null;
            SimpleAdbDeviceCombo.ItemsSource = null;
            PcAdbDeviceCombo.ItemsSource = null;
            AdbStatusText.Text = "ADB 없음 · Android SDK Platform-Tools를 설치하거나 adb.exe 위치를 선택하세요.";
            ClearLoadedMediaItems(LoadedMediaSource.AndroidAdb, "ADB 장치 연결이 해제되어 파일 목록을 비웠습니다.");
            ShowToast("ADB 준비 필요", "Platform-Tools의 adb.exe 위치를 선택해 주세요.", true);
            if (updateFooter)
            {
                ShowError("ADB Pull을 사용하려면 Android SDK Platform-Tools가 필요합니다.\n\n" +
                          "Google 공식 Platform-Tools를 설치한 뒤 ‘adb.exe 위치 선택’을 눌러 주세요.");
            }
            return;
        }

        SetBusy(true, updateFooter ? "ADB 장치를 찾는 중…" : null, showOverlay: showBusyOverlay);
        try
        {
            var service = new AdbBackupService(_adbExecutablePath);
            var devices = await service.GetDevicesAsync(CancellationToken.None);
            AdbDeviceCombo.ItemsSource = devices;
            AdbDeviceCombo.SelectedItem = devices.FirstOrDefault(device => device.IsAuthorized)
                                          ?? devices.FirstOrDefault();
            SimpleAdbDeviceCombo.ItemsSource = devices;
            SimpleAdbDeviceCombo.SelectedItem = AdbDeviceCombo.SelectedItem;
            PcAdbDeviceCombo.ItemsSource = devices;
            PcAdbDeviceCombo.SelectedItem = devices.FirstOrDefault(device => device.IsAuthorized)
                                                ?? devices.FirstOrDefault();

            var authorized = devices.Count(device => device.IsAuthorized);
            var unauthorized = devices.Count - authorized;
            var usesBundledAdb = _adbExecutablePath.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase);
            AdbStatusText.Text = devices.Count switch
            {
                0 => "ADB 기기 없음 · USB 디버깅을 켜고 케이블을 다시 연결하세요.",
                _ when authorized == 0 => "기기 감지됨 · 휴대폰의 ‘USB 디버깅을 허용하시겠습니까?’에서 허용을 누르세요.",
                _ => $"{(usesBundledAdb ? "내장 ADB" : "외부 ADB")} 연결 {authorized:N0}대" +
                     (unauthorized > 0 ? $" · 허용 대기 {unauthorized:N0}대" : string.Empty)
            };
            var selectedAdbDevice = devices.FirstOrDefault(device => device.IsAuthorized)
                                    ?? devices.FirstOrDefault();
            SetHeaderConnectionState(
                selectedAdbDevice?.DisplayName,
                authorized > 0 ? "연결됨" : devices.Count > 0 ? "승인 대기" : "연결 안 됨",
                connected: authorized > 0,
                warning: devices.Count > 0 && authorized == 0);
            UpdateDashboardDeviceSummary();
            ShowToast(authorized > 0 ? "ADB 장치 연결됨" : "ADB 장치 확인",
                authorized > 0
                    ? $"사용 가능한 Android 장치 {authorized:N0}대를 찾았습니다."
                    : "USB 디버깅과 휴대폰의 RSA 허용 상태를 확인하세요.",
                authorized == 0);
            if (updateFooter)
            {
                ProgressText.Text = authorized > 0
                    ? "ADB 기기의 사진과 영상 목록을 자동으로 불러옵니다."
                    : "휴대폰 잠금을 풀고 USB 디버깅 RSA 허용 창을 확인하세요.";
            }

            if (autoLoadFiles && AdbDeviceCombo.SelectedItem is AdbDeviceInfo { IsAuthorized: true } selectedDevice)
            {
                await LoadSelectedAdbMediaAsync(selectedDevice, updateFooter);
            }
            else if (authorized == 0)
            {
                ClearLoadedMediaItems(LoadedMediaSource.AndroidAdb,
                    "ADB 장치가 연결되지 않아 Android 파일 목록을 비웠습니다.");
            }
        }
        catch (Exception exception)
        {
            AdbStatusText.Text = $"ADB 검색 실패: {exception.Message}";
            if (updateFooter)
            {
                ShowError($"ADB 장치 검색 실패: {exception.Message}\n\n" +
                          "USB 디버깅이 켜져 있는지, 휴대폰에서 이 PC의 RSA 키를 허용했는지 확인해 주세요.");
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RefreshAndroidDevicesAsync(bool updateFooter, bool autoLoadFiles, bool showBusyOverlay = true)
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, updateFooter ? "Android MTP 장치를 찾는 중…" : null, showOverlay: showBusyOverlay);
        try
        {
            var service = new PtpSupplementalBackupService();
            var devices = await service.GetAndroidDevicesAsync(CancellationToken.None);
            AndroidDeviceCombo.ItemsSource = devices;
            AndroidDeviceCombo.SelectedIndex = devices.Count > 0 ? 0 : -1;
            SimpleAndroidDeviceCombo.ItemsSource = devices;
            SimpleAndroidDeviceCombo.SelectedItem = AndroidDeviceCombo.SelectedItem;
            AndroidStatusText.Text = devices.Count switch
            {
                0 => "연결된 Android MTP 장치 없음 · 휴대폰에서 USB ‘파일 전송’을 선택하세요.",
                1 => $"{devices[0].Manufacturer} · {devices[0].DisplayName}",
                _ => $"Android MTP 장치 {devices.Count:N0}대 발견"
            };
            SimpleAndroidStatusText.Text = AndroidStatusText.Text;
            SetHeaderConnectionState(
                devices.FirstOrDefault()?.DisplayName,
                devices.Count > 0 ? "연결됨" : "연결 안 됨",
                connected: devices.Count > 0);
            UpdateDashboardDeviceSummary();
            ShowToast(devices.Count > 0 ? "MTP 장치 연결됨" : "MTP 장치 없음",
                devices.Count > 0
                    ? $"Android MTP 장치 {devices.Count:N0}대를 찾았습니다."
                    : "휴대폰 USB 설정에서 ‘파일 전송’을 선택하세요.",
                devices.Count == 0);
            if (updateFooter)
            {
                ProgressText.Text = devices.Count > 0
                    ? "Android MTP 장치의 사진과 영상 목록을 자동으로 불러옵니다."
                    : "Android 잠금을 풀고 USB 파일 전송 모드를 선택한 뒤 다시 시도하세요.";
            }

            if (autoLoadFiles && AndroidDeviceCombo.SelectedItem is PtpBackupDevice selectedDevice)
            {
                await LoadSelectedMtpMediaAsync(selectedDevice, updateFooter);
            }
            else if (devices.Count == 0)
            {
                ClearLoadedMediaItems(LoadedMediaSource.AndroidMtp,
                    "MTP 장치가 연결되지 않아 Android 파일 목록을 비웠습니다.");
            }
        }
        catch (Exception exception)
        {
            AndroidStatusText.Text = $"Android 검색 실패: {exception.Message}";
            if (updateFooter)
            {
                ShowError($"Android MTP 장치 검색 실패: {exception.Message}");
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task LoadSelectedAdbMediaAsync(AdbDeviceInfo device, bool showErrors)
    {
        if (_adbExecutablePath is null || !device.IsAuthorized)
        {
            return;
        }

        SetBusy(true, "ADB 사진과 영상 목록을 불러오는 중…");
        _operationCts = new CancellationTokenSource();
        try
        {
            var mediaRoots = GetSelectedAdbRoots();
            var catalogKey = BuildMediaCatalogCacheKey("adb", device.Serial, string.Join('|', mediaRoots));
            if (!showErrors
                && await _mediaCatalogCache.LoadAsync(catalogKey, _operationCts.Token) is { Files: not null } cachedCatalog)
            {
                var destinationRoot = !string.IsNullOrWhiteSpace(DestinationBox.Text)
                                      && Directory.Exists(DestinationBox.Text)
                    ? AdbBackupService.GetDeviceDestinationDirectory(DestinationBox.Text, device)
                    : null;
                var cachedFiles = cachedCatalog.Files.Select(file =>
                {
                    var destinationPath = destinationRoot is null
                        ? string.Empty
                        : AdbBackupService.GetDestinationPath(destinationRoot, file.RelativePath, file.Kind);
                    var exists = destinationPath.Length > 0
                                 && File.Exists(destinationPath)
                                 && new FileInfo(destinationPath).Length == file.Size;
                    return new AdbMediaFile(
                        file.RemotePath,
                        file.RelativePath,
                        file.Name,
                        file.Size,
                        file.ModifiedUtc,
                        file.Kind,
                        destinationPath,
                        exists);
                }).ToList();
                ReplaceLoadedMediaItems(
                    cachedFiles.Select(CreateMediaItem),
                    LoadedMediaSource.AndroidAdb,
                    device.Serial);
                ProgressText.Text = $"저장된 ADB 목록 {cachedFiles.Count:N0}개를 즉시 불러왔습니다.";
                CountText.Text = $"ADB 캐시 · {FormatCatalogAge(cachedCatalog.CapturedUtc)} · " +
                                 $"{FormatBytes(cachedFiles.Sum(file => file.Size))}";
                ShowToast("ADB 빠른 목록", "새 파일은 ADB 새로고침 또는 백업 시작 시 다시 확인합니다.");
                return;
            }

            var registryId = catalogKey;
            var registered = await _deviceRegistry.FindAsync(registryId, _operationCts.Token);
            BeginBusyProgress(
                registered?.LastScanFileCount > 0 ? registered.LastScanFileCount : null,
                registered?.LastScanDurationSeconds > 0
                    ? TimeSpan.FromSeconds(registered.LastScanDurationSeconds)
                    : null);
            var progress = new Progress<AdbBackupProgress>(UpdateAdbProgress);
            var service = new AdbBackupService(_adbExecutablePath);
            IReadOnlyList<AdbMediaFile> files;
            if (!string.IsNullOrWhiteSpace(DestinationBox.Text) && Directory.Exists(DestinationBox.Text))
            {
                var scan = await service.ScanAsync(
                    device,
                    DestinationBox.Text,
                    mediaRoots,
                    progress,
                    _operationCts.Token);
                files = scan.Files;
            }
            else
            {
                files = await service.EnumerateMediaAsync(
                    device,
                    mediaRoots,
                    progress,
                    _operationCts.Token);
            }

            var scanDuration = _busyStopwatch.Elapsed;
            ReportBusyProgress(files.Count, files.Sum(file => file.Size), files.Count, 100);
            await _deviceRegistry.RememberScanAsync(
                registryId,
                device.DisplayName,
                files.Count,
                scanDuration,
                _operationCts.Token);
            await _mediaCatalogCache.SaveAsync(
                catalogKey,
                files.Select(file => new CachedMediaFile(
                    file.RemotePath,
                    file.RelativePath,
                    file.Name,
                    file.Size,
                    file.ModifiedUtc,
                    file.Kind)),
                _operationCts.Token);

            ReplaceLoadedMediaItems(
                files.Select(CreateMediaItem),
                LoadedMediaSource.AndroidAdb,
                device.Serial);
            ProgressText.Text = $"ADB에서 사진과 영상 {files.Count:N0}개를 불러왔습니다.";
            CountText.Text = $"ADB 원본 {files.Count:N0}개 · {FormatBytes(files.Sum(file => file.Size))}";
            ShowToast("ADB 목록 불러오기 완료", $"{device.DisplayName}에서 {files.Count:N0}개를 불러왔습니다.");
        }
        catch (OperationCanceledException)
        {
            ProgressText.Text = "ADB 목록 불러오기를 중단했습니다.";
        }
        catch (Exception exception)
        {
            ClearLoadedMediaItems(LoadedMediaSource.AndroidAdb, "ADB 파일 목록을 불러오지 못했습니다.");
            if (showErrors)
            {
                ShowError($"ADB 사진·영상 목록을 읽지 못했습니다: {exception.Message}\n\n" +
                          "USB 디버깅과 휴대폰의 RSA 허용 상태를 확인해 주세요.");
            }
            else
            {
                ShowToast("ADB 목록 불러오기 실패", exception.Message, true);
            }
        }
        finally
        {
            _operationCts?.Dispose();
            _operationCts = null;
            SetBusy(false);
        }
    }

    private async Task LoadSelectedMtpMediaAsync(PtpBackupDevice device, bool showErrors)
    {
        SetBusy(true, "MTP 사진과 영상 목록을 불러오는 중…");
        _operationCts = new CancellationTokenSource();
        try
        {
            var cameraRollOnly = MtpFastScanCheck.IsChecked == true;
            var catalogKey = BuildMediaCatalogCacheKey(
                "mtp",
                device.Id,
                cameraRollOnly ? "camera-roll" : "all-media");
            if (!showErrors
                && await _mediaCatalogCache.LoadAsync(catalogKey, _operationCts.Token) is { Files: not null } cachedCatalog)
            {
                ReplaceLoadedMediaItems(
                    cachedCatalog.Files.Select(file => new MediaItem
                    {
                        RemotePath = file.RemotePath,
                        RelativePath = file.RelativePath,
                        Name = file.Name,
                        Size = file.Size,
                        ModifiedUtc = file.ModifiedUtc,
                        Kind = file.Kind,
                        IsSelected = true
                    }),
                    LoadedMediaSource.AndroidMtp,
                    device.Id);
                ProgressText.Text = $"저장된 MTP 목록 {cachedCatalog.Files.Count:N0}개를 즉시 불러왔습니다.";
                CountText.Text = $"MTP 캐시 · {FormatCatalogAge(cachedCatalog.CapturedUtc)} · " +
                                 $"{FormatBytes(cachedCatalog.Files.Sum(file => file.Size))}";
                ShowToast("MTP 빠른 목록", "새 파일은 MTP 새로고침 또는 백업 시작 시 다시 확인합니다.");
                return;
            }

            var registryId = catalogKey;
            var registered = await _deviceRegistry.FindAsync(registryId, _operationCts.Token);
            BeginBusyProgress(
                registered?.LastScanFileCount > 0 ? registered.LastScanFileCount : null,
                registered?.LastScanDurationSeconds > 0
                    ? TimeSpan.FromSeconds(registered.LastScanDurationSeconds)
                    : null);
            var progress = new Progress<PtpSupplementalProgress>(UpdatePtpProgress);
            var service = new PtpSupplementalBackupService();
            var files = await service.EnumerateAndroidMediaAsync(
                device,
                cameraRollOnly,
                progress,
                _operationCts.Token);
            var scanDuration = _busyStopwatch.Elapsed;
            ReportBusyProgress(files.Count, files.Sum(file => file.Size), files.Count, 100);
            await _deviceRegistry.RememberScanAsync(
                registryId,
                device.DisplayName,
                files.Count,
                scanDuration,
                _operationCts.Token);
            await _mediaCatalogCache.SaveAsync(
                catalogKey,
                files.Select(file => new CachedMediaFile(
                    file.ItemKey,
                    $"MTP/{file.Name}",
                    file.Name,
                    file.Size,
                    file.ModifiedUtc,
                    file.Kind)),
                _operationCts.Token);
            ReplaceLoadedMediaItems(
                files.Select(file => new MediaItem
                {
                    RemotePath = file.ItemKey,
                    RelativePath = $"MTP/{file.Name}",
                    Name = file.Name,
                    Size = file.Size,
                    ModifiedUtc = file.ModifiedUtc,
                    Kind = file.Kind,
                    IsSelected = true
                }),
                LoadedMediaSource.AndroidMtp,
                device.Id);
            ProgressText.Text = cameraRollOnly
                ? $"MTP 카메라 폴더에서 사진과 영상 {files.Count:N0}개를 불러왔습니다."
                : $"MTP 전체 저장소에서 사진과 영상 {files.Count:N0}개를 불러왔습니다.";
            CountText.Text = $"MTP 원본 {files.Count:N0}개 · {FormatBytes(files.Sum(file => file.Size))}";
            ShowToast("MTP 목록 불러오기 완료", $"{device.DisplayName}에서 {files.Count:N0}개를 불러왔습니다.");
        }
        catch (OperationCanceledException)
        {
            ProgressText.Text = "MTP 목록 불러오기를 중단했습니다.";
        }
        catch (Exception exception)
        {
            ClearLoadedMediaItems(LoadedMediaSource.AndroidMtp, "MTP 파일 목록을 불러오지 못했습니다.");
            if (showErrors)
            {
                ShowError($"MTP 사진·영상 목록을 읽지 못했습니다: {exception.Message}\n\n" +
                          "휴대폰 잠금을 풀고 USB 설정에서 ‘파일 전송/Android Auto’를 선택해 주세요.");
            }
            else
            {
                ShowToast("MTP 목록 불러오기 실패", exception.Message, true);
            }
        }
        finally
        {
            _operationCts?.Dispose();
            _operationCts = null;
            SetBusy(false);
        }
    }

    private async Task RefreshDevicesAsync(bool forceAutoLoad = false, bool showBusyOverlay = true)
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, "Apple 장치를 찾는 중…", showOverlay: showBusyOverlay);
        try
        {
            var devices = await _source.GetDevicesAsync(CancellationToken.None);
            IReadOnlyList<PtpBackupDevice> ptpAppleDevices = [];
            AppleDeviceSupportStatus? supportStatus = null;
            if (devices.Count == 0)
            {
                BusyOverlayText.Text = "AFC 장치가 없어 Windows 탐색기(PTP) 연결 상태를 확인하는 중입니다.";
                var ptpService = new PtpSupplementalBackupService();
                ptpAppleDevices = await ptpService.GetAppleDevicesAsync(CancellationToken.None);
                supportStatus = AppleDeviceSupportDiagnostics.Detect();
                await _source.DisconnectAsync();
                _connectedDevice = null;
                _appleMissingPolls = 0;
                ClearLoadedMediaItems(LoadedMediaSource.AppleAfc,
                    "Apple 장치 연결이 해제되어 사진과 영상 목록을 비웠습니다.");
            }
            else
            {
                _appleMissingPolls = 0;
            }

            DeviceCombo.ItemsSource = devices;
            DeviceCombo.SelectedIndex = devices.Count > 0 ? 0 : -1;
            SimpleDeviceCombo.ItemsSource = devices;
            SimpleDeviceCombo.SelectedItem = DeviceCombo.SelectedItem;
            ConnectionText.Text = devices.Count switch
            {
                0 when ptpAppleDevices.Count > 0 => "탐색기에서는 감지됨 · AFC 연결 준비 필요",
                0 => "연결된 Apple 장치 없음",
                1 => "Apple 장치 1대 발견",
                _ => $"Apple 장치 {devices.Count}대 발견"
            };
            SetHeaderConnectionState(
                devices.FirstOrDefault()?.DisplayName ?? ptpAppleDevices.FirstOrDefault()?.DisplayName,
                devices.Count > 0 ? "연결됨" : ptpAppleDevices.Count > 0 ? "연결 준비 필요" : "연결 안 됨",
                connected: devices.Count > 0,
                warning: devices.Count == 0 && ptpAppleDevices.Count > 0);
            SimpleConnectionText.Text = devices.Count > 0
                ? "장치를 선택하면 사진과 영상 목록을 불러옵니다."
                : BuildAppleConnectionGuidance(ptpAppleDevices, supportStatus);
            WorkflowDeviceState.Text = devices.Count > 0
                ? $"Apple 장치 {devices.Count:N0}대 감지"
                : ptpAppleDevices.Count > 0
                    ? "탐색기(PTP) 감지 · AFC 드라이버 확인 필요"
                    : "장치 연결 대기";
            UpdateDashboardDeviceSummary();
            ConnectionDot.Fill = devices.Count > 0
                ? (Brush)FindResource("SuccessBrush")
                : ptpAppleDevices.Count > 0
                    ? new SolidColorBrush(Color.FromRgb(232, 139, 46))
                    : (Brush)FindResource("DangerBrush");
            ProgressText.Text = devices.Count > 0
                ? "Apple 장치를 선택하고 사진을 불러오세요."
                : BuildAppleConnectionGuidance(ptpAppleDevices, supportStatus);
            if (DeviceCombo.SelectedItem is DeviceInfo selectedDevice &&
                (forceAutoLoad || _preferences.AutoLoadAppleFiles))
            {
                await LoadSelectedAppleMediaAsync(selectedDevice);
            }
            else
            {
                ShowToast(devices.Count > 0
                        ? "Apple 장치 발견"
                        : ptpAppleDevices.Count > 0
                            ? "탐색기 연결만 감지됨"
                            : "Apple 장치 없음",
                    devices.Count > 0
                        ? $"{devices.Count:N0}대를 찾았습니다. 장치를 선택하면 사진을 불러옵니다."
                        : BuildAppleConnectionGuidance(ptpAppleDevices, supportStatus),
                    devices.Count == 0);
            }
        }
        catch (DllNotFoundException)
        {
            ShowError("필수 AFC 라이브러리를 찾지 못했습니다. 압축을 푼 폴더 구조를 그대로 유지해 주세요.");
        }
        catch (Exception exception)
        {
            ShowError($"Apple 장치 검색 실패: {exception.Message}\n\n" +
                      "Apple Devices 또는 iTunes의 Apple 모바일 장치 드라이버 설치 상태를 확인해 주세요.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static string BuildAppleConnectionGuidance(
        IReadOnlyList<PtpBackupDevice> ptpAppleDevices,
        AppleDeviceSupportStatus? supportStatus)
    {
        if (ptpAppleDevices.Count == 0)
        {
            return "iPhone/iPad 잠금을 풀고 신뢰를 허용한 뒤 다시 새로고침하세요.";
        }

        var deviceName = ptpAppleDevices[0].DisplayName;
        if (supportStatus?.IsAvailable != true)
        {
            return $"{deviceName}은(는) Windows 탐색기에서 감지되지만 AFC용 Apple Mobile Device Service가 없습니다. " +
                   "Microsoft Store의 Apple Devices 또는 Apple 공식 iTunes를 설치하고 Windows를 다시 시작하세요.";
        }

        if (supportStatus.ServiceProcessRunning == false)
        {
            return $"{deviceName}은(는) Windows 탐색기에서 감지되지만 Apple Mobile Device Service가 실행 중이 아닙니다. " +
                   "services.msc에서 해당 서비스를 시작한 뒤 다시 새로고침하세요.";
        }

        return $"{deviceName}은(는) Windows 탐색기에서 감지되지만 AFC 통신이 응답하지 않습니다. " +
               "Apple Mobile Device Service를 다시 시작하고 USB 케이블을 재연결하세요.";
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e) =>
        await LoadSelectedAppleMediaAsync();

    private async Task LoadSelectedAppleMediaAsync(DeviceInfo? selectedDevice = null)
    {
        var device = selectedDevice ?? DeviceCombo.SelectedItem as DeviceInfo;
        if (device is null)
        {
            ShowError("먼저 연결된 아이폰을 선택해 주세요.");
            return;
        }

        _previewCts?.Cancel();
        SetBusy(true, "아이폰에 연결하는 중…");
        _operationCts = new CancellationTokenSource();
        try
        {
            BusyOverlayTitle.Text = "Apple 기기 연결 중";
            BusyOverlayText.Text = "잠금을 풀고 ‘이 컴퓨터를 신뢰’를 확인해 주세요.";
            await _source.ConnectAsync(device.Id, _operationCts.Token);
            _connectedDevice = device;
            SetHeaderConnectionState(device.DisplayName, "연결됨", connected: true);
            SimpleConnectionText.Text = $"연결됨 · {device.DisplayName}";
            WorkflowDeviceState.Text = $"{device.DisplayName} 연결됨";
            ConnectionDot.Fill = (Brush)FindResource("SuccessBrush");

            var registered = await _deviceRegistry.FindAsync(device.Id, _operationCts.Token);
            if (!string.IsNullOrWhiteSpace(registered?.BackupPath) && Directory.Exists(registered.BackupPath))
            {
                DestinationBox.Text = registered.BackupPath;
                SyncDestinationUi();
                SelectCompatibleFolderLayout(registered.BackupPath);
            }
            await _deviceRegistry.RememberSeenAsync(device.Id, device.DisplayName,
                string.IsNullOrWhiteSpace(DestinationBox.Text) ? null : DestinationBox.Text,
                _operationCts.Token);

            BeginBusyProgress(
                registered?.LastScanFileCount > 0 ? registered.LastScanFileCount : null,
                registered?.LastScanDurationSeconds > 0
                    ? TimeSpan.FromSeconds(registered.LastScanDurationSeconds)
                    : null);

            var scanProgress = new Progress<ScanProgress>(scan =>
            {
                ProgressText.Text = $"사진 목록 읽는 중 · {scan.FileCount:N0}개";
                CountText.Text = scan.CurrentPath;
                BusyOverlayTitle.Text = "사진과 영상을 불러오는 중";
                BusyOverlayText.Text = $"{scan.FileCount:N0}개 확인 · {scan.CurrentPath}";
                ReportBusyProgress(scan.FileCount);
            });
            var items = await _source.EnumerateMediaAsync(scanProgress, _operationCts.Token);
            var scanDuration = _busyStopwatch.Elapsed;
            ReportBusyProgress(items.Count, items.Sum(item => item.Size), items.Count, 100);
            await _deviceRegistry.RememberScanAsync(
                device.Id,
                device.DisplayName,
                items.Count,
                scanDuration,
                _operationCts.Token);
            var includeAae = IncludeAaeCheck.IsChecked == true;
            foreach (var item in items.Where(IsAaeFile))
            {
                item.IsSelected = includeAae;
            }

            ReplaceLoadedMediaItems(items, LoadedMediaSource.AppleAfc, device.Id);
            WorkflowFileState.Text = $"원본 {items.Count:N0}개 확인됨";
            ProgressText.Text = "사진 목록을 불러왔습니다.";
            CountText.Text = BuildSourceSummary(items);
            ShowToast("파일 불러오기 완료", $"{device.DisplayName}에서 사진과 영상 {items.Count:N0}개를 불러왔습니다.");

            if (!string.IsNullOrWhiteSpace(DestinationBox.Text))
            {
                await ApplyAnalysisAsync(BackupAnalysisMode.Quick, _operationCts.Token);
            }
            else
            {
                AnalysisNeededText.Text = "저장 폴더 선택 후 검사 가능";
                AnalysisDetailText.Text = "신규 — · 누락 — · 변경 — · 정상 —";
            }
        }
        catch (OperationCanceledException)
        {
            ProgressText.Text = "목록 불러오기를 중단했습니다.";
            ShowToast("불러오기 중단", "완료된 항목은 유지됩니다.", true);
        }
        catch (Exception exception)
        {
            ShowError($"사진 목록을 읽지 못했습니다: {exception.Message}\n\n아이폰 잠금을 풀고 이 컴퓨터를 신뢰했는지 확인해 주세요.");
        }
        finally
        {
            _operationCts?.Dispose();
            _operationCts = null;
            SetBusy(false);
        }
    }

    private void AdvancedCategoryFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton { Tag: string category }
            || PhotoFilter is null || VideoFilter is null || SidecarFilter is null || OtherFilter is null)
        {
            return;
        }

        PhotoFilter.IsChecked = category is "All" or "Photo";
        VideoFilter.IsChecked = category is "All" or "Video";
        SidecarFilter.IsChecked = category is "All" or "Sidecar";
        OtherFilter.IsChecked = category == "All";
        _mediaView?.Refresh();
        UpdateSelectionSummary();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (_mediaView is null)
        {
            return;
        }

        _mediaView.Refresh();
        UpdateSelectionSummary();
    }

    private bool FilterMedia(object value)
    {
        if (value is not MediaItem item)
        {
            return false;
        }

        if (!IsLoadedMediaVisibleForCurrentSection())
        {
            return false;
        }

        var kindVisible = item.Kind switch
        {
            MediaKind.Photo => PhotoFilter.IsChecked == true,
            MediaKind.Video => VideoFilter.IsChecked == true,
            MediaKind.Sidecar => SidecarFilter.IsChecked == true,
            _ => OtherFilter.IsChecked == true
        };

        if (!kindVisible)
        {
            return false;
        }

        var query = SearchBox.Text.Trim();
        return query.Length == 0
               || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
               || item.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void SelectVisible_Click(object sender, RoutedEventArgs e)
    {
        foreach (MediaItem item in _mediaView)
        {
            item.IsSelected = true;
        }

        UpdateSelectionSummary();
        ShowToast("파일 선택", "현재 필터에 보이는 항목을 모두 선택했습니다.");
    }

    private void DeselectVisible_Click(object sender, RoutedEventArgs e)
    {
        foreach (MediaItem item in _mediaView)
        {
            item.IsSelected = false;
        }

        UpdateSelectionSummary();
        ShowToast("선택 해제", "현재 필터에 보이는 항목의 선택을 해제했습니다.");
    }

    private async void ChooseDestination_Click(object sender, RoutedEventArgs e) =>
        await ChooseDestinationAsync();

    private async void SimpleChooseDestinationButton_Click(object sender, RoutedEventArgs e) =>
        await ChooseDestinationAsync();

    private async Task ChooseDestinationAsync()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "모바일 사진을 저장할 백업 폴더를 선택하세요",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            DestinationBox.Text = dialog.FolderName;
            SyncDestinationUi();
            SelectCompatibleFolderLayout(dialog.FolderName);
            ShowToast("저장 위치 선택", dialog.FolderName);
            if (_connectedDevice is not null)
            {
                await _deviceRegistry.RememberSeenAsync(
                    _connectedDevice.Id,
                    _connectedDevice.DisplayName,
                    dialog.FolderName,
                    CancellationToken.None);
            }

            if (_loadedMediaSource == LoadedMediaSource.AppleAfc
                && MediaItems.Count > 0
                && _source.ConnectedDeviceId is not null)
            {
                await StartAnalysisAsync(BackupAnalysisMode.Quick);
            }
            else if (_loadedMediaSource == LoadedMediaSource.AndroidAdb
                     && AdbDeviceCombo.SelectedItem is AdbDeviceInfo { IsAuthorized: true } adbDevice)
            {
                await LoadSelectedAdbMediaAsync(adbDevice, showErrors: false);
            }
        }
    }

    private async void QuickAnalyzeButton_Click(object sender, RoutedEventArgs e) =>
        await StartAnalysisAsync(BackupAnalysisMode.Quick);

    private async void PreciseAnalyzeButton_Click(object sender, RoutedEventArgs e) =>
        await StartAnalysisAsync(BackupAnalysisMode.Precise);

    private async void FolderLayoutCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _busy || MediaItems.Count == 0 || _source.ConnectedDeviceId is null ||
            string.IsNullOrWhiteSpace(DestinationBox.Text))
        {
            return;
        }

        await StartAnalysisAsync(BackupAnalysisMode.Quick);
    }

    private void SelectNeededButton_Click(object sender, RoutedEventArgs e)
    {
        var includeAae = IncludeAaeCheck.IsChecked == true;
        foreach (var item in MediaItems)
        {
            item.IsSelected = item.IsBackupNeeded && (includeAae || !IsAaeFile(item));
        }

        UpdateSelectionSummary();
        ShowToast("백업 대상 선택", "신규·누락·변경 항목만 선택했습니다.");
    }

    private async Task StartAnalysisAsync(BackupAnalysisMode mode)
    {
        if (_busy)
        {
            return;
        }

        if (_source.ConnectedDeviceId is null || MediaItems.Count == 0)
        {
            ShowError("먼저 아이폰에 연결하고 사진 목록을 불러오세요.");
            return;
        }

        if (string.IsNullOrWhiteSpace(DestinationBox.Text))
        {
            ShowError("검사할 백업 저장 폴더를 선택해 주세요.");
            return;
        }

        SetBusy(true, mode == BackupAnalysisMode.Precise ? "정밀 무결성 검사 준비 중…" : "빠른 증분 검사 준비 중…");
        _operationCts = new CancellationTokenSource();
        try
        {
            await ApplyAnalysisAsync(mode, _operationCts.Token);
        }
        catch (OperationCanceledException)
        {
            ProgressText.Text = "검사를 중단했습니다.";
        }
        catch (Exception exception)
        {
            ShowError($"백업 상태 검사 실패: {exception.Message}");
        }
        finally
        {
            _operationCts.Dispose();
            _operationCts = null;
            SetBusy(false);
        }
    }

    private async Task ApplyAnalysisAsync(BackupAnalysisMode mode, CancellationToken cancellationToken)
    {
        var deviceId = _source.ConnectedDeviceId ?? throw new InvalidOperationException("아이폰이 연결되지 않았습니다.");
        BeginBusyProgress(MediaItems.Count, exactTotal: true);
        var analysisProgress = new Progress<BackupAnalysisProgress>(state =>
        {
            var percent = state.Total == 0 ? 0 : state.Processed * 100d / state.Total;
            OverallProgress.Value = percent;
            ProgressPercentText.Text = $"{percent:0.0}%";
            ProgressText.Text = mode == BackupAnalysisMode.Precise
                ? $"정밀 검사 중 · {state.CurrentFile}"
                : $"증분 비교 중 · {state.CurrentFile}";
            CountText.Text = $"검사 {state.Processed:N0}/{state.Total:N0}";
            ReportBusyProgress(state.Processed, totalItems: state.Total, explicitPercent: percent);
        });

        _analysis = await _analyzer.AnalyzeAsync(
            MediaItems.ToList(),
            DestinationBox.Text,
            deviceId,
            mode,
            GetSelectedFolderLayout(),
            analysisProgress,
            cancellationToken);

        LastBackupText.Text = _analysis.LastBackupUtc is { } lastBackup
            ? $"마지막 백업: {lastBackup.ToLocalTime():yyyy-MM-dd HH:mm}"
            : "마지막 백업: 기록 없음";
        AnalysisNeededText.Text = $"백업 필요 {_analysis.RequiredFiles:N0}개 · {FormatBytes(_analysis.RequiredBytes)}";
        AnalysisDetailText.Text = $"신규 {_analysis.NewFiles:N0} · 누락 {_analysis.MissingFiles:N0} · " +
                                  $"변경 {_analysis.ChangedFiles + _analysis.HashMismatchFiles:N0} · 정상 {_analysis.CurrentFiles:N0}";

        var topExtensions = string.Join(" · ", _analysis.ExtensionCounts.Take(5).Select(pair => $"{pair.Key} {pair.Value:N0}"));
        var dateRange = _analysis.EarliestMediaUtc is { } earliest && _analysis.LatestMediaUtc is { } latest
            ? $"{earliest.ToLocalTime():yyyy-MM-dd} ~ {latest.ToLocalTime():yyyy-MM-dd}"
            : "날짜 정보 없음";
        AnalysisFormatText.Text = $"{BuildKindSummary(MediaItems)}\n{topExtensions}\n촬영/수정 기간 {dateRange}";
        ProgressText.Text = mode == BackupAnalysisMode.Precise ? "정밀 무결성 검사가 끝났습니다." : "빠른 증분 검사가 끝났습니다.";
        CountText.Text = $"AFC 원본 {_analysis.TotalFiles:N0}개 · 백업 확인 {_analysis.CurrentFiles:N0}개 · " +
                         $"필요 {_analysis.RequiredFiles:N0}개";
        OverallProgress.Value = 100;
        ProgressPercentText.Text = "100%";
        if (_preferences.AutoSelectNeededFiles)
        {
            var includeAae = IncludeAaeCheck.IsChecked == true;
            foreach (var item in MediaItems)
            {
                item.IsSelected = item.IsBackupNeeded && (includeAae || !IsAaeFile(item));
            }
        }
        UpdateSelectionSummary();
        ShowToast(mode == BackupAnalysisMode.Precise ? "정밀 검사 완료" : "증분 검사 완료",
            $"전체 {_analysis.TotalFiles:N0}개 중 백업 필요 {_analysis.RequiredFiles:N0}개를 확인했습니다.");
    }

    private async void BackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (_source.ConnectedDeviceId is null)
        {
            ShowError("먼저 아이폰에 연결하고 사진 목록을 불러오세요.");
            return;
        }

        if (string.IsNullOrWhiteSpace(DestinationBox.Text))
        {
            ShowError("백업 저장 폴더를 선택해 주세요.");
            return;
        }

        var includeAae = IncludeAaeCheck.IsChecked == true;
        var selected = MediaItems
            .Where(item => item.IsSelected && (includeAae || !IsAaeFile(item)))
            .ToList();
        if (selected.Count == 0)
        {
            ShowError("백업할 파일을 하나 이상 선택해 주세요.");
            return;
        }

        _previewCts?.Cancel();
        SetBusy(true, "백업 준비 중…", backupRunning: true);
        _operationCts = new CancellationTokenSource();
        _backupStopwatch.Restart();
        try
        {
            var policy = ExistingPolicyCombo.SelectedIndex == 1
                ? ExistingFilePolicy.Overwrite
                : ExistingFilePolicy.SkipExact;
            var options = new BackupOptions(
                DestinationBox.Text,
                policy,
                HashCheck.IsChecked == true,
                RetryCount: 4,
                FolderLayout: GetSelectedFolderLayout());
            var progress = new Progress<BackupProgress>(UpdateBackupProgress);
            var engine = new BackupEngine(_source);
            var result = await engine.RunAsync(selected, options, progress, _operationCts.Token);

            ProgressText.Text = result.WasCancelled ? "백업이 일시정지되었습니다." : "백업 작업이 끝났습니다.";
            CountText.Text = $"완료 {result.CompletedFiles:N0} · 건너뜀 {result.SkippedFiles:N0} · 실패 {result.FailedFiles:N0}";
            if (!result.WasCancelled)
            {
                UpdateHistorySummary(
                    "Apple AFC 원본 백업",
                    result.CompletedFiles,
                    result.SkippedFiles,
                    result.FailedFiles,
                    selected.Where(item => item.Status == TransferStatus.Completed).Sum(item => item.Size),
                    DestinationBox.Text,
                    HashCheck.IsChecked == true ? "SHA-256 검사 사용" : "파일 크기 검사");
                ShowToast(result.FailedFiles == 0 ? "Apple 백업 완료" : "Apple 백업 완료 · 오류 확인",
                    $"완료 {result.CompletedFiles:N0}개 · 건너뜀 {result.SkippedFiles:N0}개 · 실패 {result.FailedFiles:N0}개",
                    result.FailedFiles > 0);
            }
            if (!result.WasCancelled && result.FailedFiles == 0)
            {
                OverallProgress.Value = 100;
                ProgressPercentText.Text = "100%";
            }

            if (!result.WasCancelled && _connectedDevice is not null)
            {
                await _deviceRegistry.RememberBackupAsync(
                    _connectedDevice.Id,
                    _connectedDevice.DisplayName,
                    DestinationBox.Text,
                    DateTimeOffset.UtcNow,
                    CancellationToken.None);
                await ApplyAnalysisAsync(BackupAnalysisMode.Quick, CancellationToken.None);
            }
        }
        catch (Exception exception)
        {
            ShowError($"백업을 계속할 수 없습니다: {exception.Message}");
        }
        finally
        {
            _backupStopwatch.Stop();
            _operationCts?.Dispose();
            _operationCts = null;
            SetBusy(false);
        }
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        PauseButton.IsEnabled = false;
        ProgressText.Text = "현재 청크를 저장하고 일시정지하는 중…";
        ShowToast("일시정지 요청", "현재 파일 상태를 안전하게 저장한 뒤 중단합니다.");
        _operationCts?.Cancel();
    }

    private async void SupplementalBackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (_connectedDevice is null || _source.ConnectedDeviceId is null || MediaItems.Count == 0)
        {
            ShowError("먼저 iPhone/iPad를 연결하고 AFC 사진 목록을 불러오세요.");
            return;
        }

        if (string.IsNullOrWhiteSpace(DestinationBox.Text))
        {
            ShowError("AFC 백업에 사용한 저장 폴더를 선택해 주세요.");
            return;
        }

        _previewCts?.Cancel();
        SetBusy(true, "PTP 보충 백업 대상을 검사하는 중…");
        _operationCts = new CancellationTokenSource();
        _backupStopwatch.Restart();
        OverallProgress.Value = 0;
        ProgressPercentText.Text = "0%";
        try
        {
            var progress = new Progress<PtpSupplementalProgress>(UpdatePtpProgress);
            var service = new PtpSupplementalBackupService();
            using var session = await service.ScanAsync(
                _connectedDevice.Id,
                _connectedDevice.DisplayName,
                DestinationBox.Text,
                GetSelectedFolderLayout(),
                MediaItems.ToList(),
                progress,
                _operationCts.Token);
            var summary = session.Summary;

            OverallProgress.IsIndeterminate = false;
            BusyOverlay.Visibility = Visibility.Collapsed;
            if (summary.SelectedFiles == 0)
            {
                OverallProgress.Value = 100;
                ProgressPercentText.Text = "100%";
                ProgressText.Text = "PTP 보충 검사가 끝났습니다. 추가로 복사할 항목이 없습니다.";
                CountText.Text = $"PTP {summary.TotalFiles:N0}개 · AFC/기존 보충본과 모두 일치";
                ShowInformation("PTP 보충 백업",
                    $"{summary.SourceName}의 PTP 항목 {summary.TotalFiles:N0}개를 검사했습니다.\n\n" +
                    "AFC 백업 또는 기존 PTP 보충본과 모두 대응되어 추가 복사가 필요하지 않습니다.");
                return;
            }

            var confirmation = ShowConfirmation("PTP 보충 백업",
                $"장치: {summary.SourceName}\n" +
                $"PTP 전체: {summary.TotalFiles:N0}개 · {FormatBytes(summary.TotalBytes)}\n" +
                $"AFC/기존 보충본과 완전 일치: {summary.CoveredGroups:N0}묶음\n" +
                $"일부만 일치: {summary.PartialGroups:N0}묶음\n" +
                $"새 항목: {summary.MissingGroups:N0}묶음\n\n" +
                $"보충 전송: {summary.SelectedFiles:N0}개 · {FormatBytes(summary.SelectedBytes)}\n\n" +
                "일부만 일치하는 묶음은 안전을 위해 가져온 뒤 SHA-256으로 실제 중복을 제거합니다. 계속할까요?");
            if (!confirmation)
            {
                ProgressText.Text = "PTP 보충 백업을 취소했습니다.";
                CountText.Text = $"보충 대상 {summary.SelectedFiles:N0}개 · {FormatBytes(summary.SelectedBytes)}";
                return;
            }

            SetBusy(true, "PTP 보충 파일을 가져오는 중…", backupRunning: true);
            var result = await session.ImportAsync(_operationCts.Token);
            OverallProgress.IsIndeterminate = false;
            OverallProgress.Value = 100;
            ProgressPercentText.Text = "100%";
            ProgressText.Text = "PTP 보충 백업이 끝났습니다.";
            CountText.Text = $"가져옴 {result.ImportedFiles:N0} · 저장 {result.SavedFiles:N0} · " +
                             $"SHA-256 중복 제거 {result.RemovedExactDuplicates:N0}";
            UpdateHistorySummary(
                "Apple PTP 보충 백업",
                result.SavedFiles,
                result.RemovedExactDuplicates,
                0,
                result.ImportedBytes,
                result.DestinationDirectory,
                "SHA-256 완전 중복 검사");
            ShowInformation("PTP 보충 백업 완료",
                $"PTP 보충 백업을 완료했습니다.\n\n" +
                $"가져온 파일: {result.ImportedFiles:N0}개 · {FormatBytes(result.ImportedBytes)}\n" +
                $"새로 저장: {result.SavedFiles:N0}개\n" +
                $"SHA-256 완전 일치로 제거: {result.RemovedExactDuplicates:N0}개\n\n" +
                $"저장 위치: {result.DestinationDirectory}");
        }
        catch (OperationCanceledException)
        {
            OverallProgress.IsIndeterminate = false;
            ProgressText.Text = "PTP 보충 백업을 중단했습니다. 완료된 파일은 다음 검사에서 제외됩니다.";
        }
        catch (Exception exception)
        {
            OverallProgress.IsIndeterminate = false;
            ShowError($"PTP 보충 백업 실패: {exception.Message}\n\n" +
                      "iPhone/iPad 잠금을 풀고 Windows 탐색기에 Internal Storage가 보이는지 확인해 주세요.");
        }
        finally
        {
            _backupStopwatch.Stop();
            OverallProgress.IsIndeterminate = false;
            _operationCts?.Dispose();
            _operationCts = null;
            SetBusy(false);
        }
    }

    private async void AdbBackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (AdbDeviceCombo.SelectedItem is not AdbDeviceInfo device)
        {
            ShowError("ADB Android 기기를 선택해 주세요. USB 디버깅을 켠 뒤 ADB 새로고침을 누르세요.");
            return;
        }

        if (!device.IsAuthorized)
        {
            ShowError("휴대폰 잠금을 풀고 ‘USB 디버깅을 허용하시겠습니까?’ 창에서 이 PC의 RSA 키를 허용해 주세요.");
            return;
        }

        _adbExecutablePath = AdbLocator.FindExecutable(_adbExecutablePath);
        if (_adbExecutablePath is null)
        {
            ShowError("adb.exe를 찾지 못했습니다. Android SDK Platform-Tools를 설치하거나 adb.exe 위치를 선택해 주세요.");
            return;
        }

        if (string.IsNullOrWhiteSpace(DestinationBox.Text))
        {
            ShowError("Android 사진을 저장할 백업 폴더를 선택해 주세요.");
            return;
        }

        var roots = GetSelectedAdbRoots();
        if (roots.Count == 0)
        {
            ShowError("ADB로 검사할 폴더(DCIM, Pictures, Movies)를 하나 이상 선택해 주세요.");
            return;
        }

        _previewCts?.Cancel();
        SetBusy(true, "ADB 미디어 목록을 검사하는 중…");
        _operationCts = new CancellationTokenSource();
        _backupStopwatch.Restart();
        OverallProgress.Value = 0;
        OverallProgress.IsIndeterminate = true;
        ProgressPercentText.Text = "검사 중";
        try
        {
            var progress = new Progress<AdbBackupProgress>(UpdateAdbProgress);
            var service = new AdbBackupService(_adbExecutablePath);
            var scan = await service.ScanAsync(
                device,
                DestinationBox.Text,
                roots,
                progress,
                _operationCts.Token);

            if (_loadedMediaSource == LoadedMediaSource.AndroidAdb
                && string.Equals(_loadedMediaDeviceId, device.Serial, StringComparison.OrdinalIgnoreCase))
            {
                var selectedPaths = MediaItems
                    .Where(item => item.IsSelected)
                    .Select(item => item.RemotePath)
                    .ToHashSet(StringComparer.Ordinal);
                if (selectedPaths.Count == 0)
                {
                    ShowError("ADB로 백업할 사진이나 영상을 하나 이상 선택해 주세요.");
                    return;
                }

                var selectedFiles = scan.Files.Where(file => selectedPaths.Contains(file.RemotePath)).ToList();
                scan = new AdbScanResult(
                    scan.Device,
                    scan.DestinationDirectory,
                    selectedFiles,
                    selectedFiles.Count(file => file.IsAlreadyBackedUp),
                    selectedFiles.Where(file => file.IsAlreadyBackedUp).Sum(file => file.Size));
            }

            OverallProgress.IsIndeterminate = false;
            BusyOverlay.Visibility = Visibility.Collapsed;
            if (scan.PendingFileCount == 0)
            {
                OverallProgress.Value = 100;
                ProgressPercentText.Text = "100%";
                ProgressText.Text = "ADB 증분 검사가 끝났습니다. 추가로 복사할 파일이 없습니다.";
                CountText.Text = $"ADB {scan.TotalFiles:N0}개 · 모두 백업됨";
                ShowInformation("Android ADB Pull 백업",
                    $"선택한 Android 폴더의 {scan.TotalFiles:N0}개 파일이 기존 ADB 백업과 모두 일치합니다.\n\n" +
                    $"저장 위치: {scan.DestinationDirectory}");
                return;
            }

            var confirmation = ShowConfirmation("Android ADB Pull 백업",
                $"장치: {device.DisplayName}\n" +
                $"검사 폴더: {string.Join(", ", roots.Select(Path.GetFileName))}\n" +
                $"전체: {scan.TotalFiles:N0}개 · {FormatBytes(scan.TotalBytes)}\n" +
                $"기존 완료: {scan.ExistingFiles:N0}개 · {FormatBytes(scan.ExistingBytes)}\n" +
                $"이번에 ADB Pull: {scan.PendingFileCount:N0}개 · {FormatBytes(scan.PendingBytes)}\n\n" +
                "완료 파일은 다음 실행에서 건너뜁니다. 중단 시 전송 중이던 한 파일만 처음부터 다시 받습니다. 계속할까요?");
            if (!confirmation)
            {
                ProgressText.Text = "ADB Pull 백업을 취소했습니다.";
                CountText.Text = $"복사 대상 {scan.PendingFileCount:N0}개 · {FormatBytes(scan.PendingBytes)}";
                return;
            }

            OverallProgress.Value = 0;
            ProgressPercentText.Text = "0%";
            SetBusy(true, "ADB Pull 백업을 진행하는 중…", backupRunning: true);
            var result = await service.BackupAsync(scan, progress, _operationCts.Token);
            OverallProgress.IsIndeterminate = false;
            if (result.WasCancelled)
            {
                ProgressText.Text = "ADB Pull 백업을 중단했습니다. 완료된 파일부터 다음 실행에서 이어갑니다.";
                CountText.Text = $"완료 {result.CompletedFiles:N0} · 건너뜀 {result.SkippedFiles:N0} · {FormatBytes(result.CopiedBytes)}";
                return;
            }

            OverallProgress.Value = 100;
            ProgressPercentText.Text = "100%";
            ProgressText.Text = "Android ADB Pull 증분 백업이 끝났습니다.";
            CountText.Text = $"완료 {result.CompletedFiles:N0} · 건너뜀 {result.SkippedFiles:N0} · {FormatBytes(result.CopiedBytes)}";
            UpdateHistorySummary(
                "Android ADB Pull",
                result.CompletedFiles,
                result.SkippedFiles,
                0,
                result.CopiedBytes,
                result.DestinationDirectory,
                "크기 기반 증분 검사");
            ShowInformation("Android ADB Pull 백업 완료",
                $"Android ADB Pull 백업을 완료했습니다.\n\n" +
                $"새로 복사: {result.CompletedFiles:N0}개 · {FormatBytes(result.CopiedBytes)}\n" +
                $"실행 중 건너뜀: {result.SkippedFiles:N0}개\n\n" +
                $"저장 위치: {result.DestinationDirectory}");
        }
        catch (OperationCanceledException)
        {
            OverallProgress.IsIndeterminate = false;
            ProgressText.Text = "ADB Pull 백업을 중단했습니다. 완료 파일은 다음 실행에서 제외됩니다.";
        }
        catch (Exception exception)
        {
            OverallProgress.IsIndeterminate = false;
            ShowError($"Android ADB Pull 백업 실패: {exception.Message}\n\n" +
                      "USB 디버깅, 휴대폰의 RSA 허용 상태, 케이블 연결을 확인해 주세요.");
        }
        finally
        {
            _backupStopwatch.Stop();
            OverallProgress.IsIndeterminate = false;
            _operationCts?.Dispose();
            _operationCts = null;
            SetBusy(false);
        }
    }

    private async void AndroidBackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (AndroidDeviceCombo.SelectedItem is not PtpBackupDevice device)
        {
            ShowError("Android 장치를 선택해 주세요. 휴대폰에서 USB 연결을 ‘파일 전송’으로 바꾼 뒤 새로고침하세요.");
            return;
        }

        if (string.IsNullOrWhiteSpace(DestinationBox.Text))
        {
            ShowError("Android 사진을 저장할 백업 폴더를 선택해 주세요.");
            return;
        }

        _previewCts?.Cancel();
        SetBusy(true, "Android MTP 사진 목록을 검사하는 중…");
        _operationCts = new CancellationTokenSource();
        _backupStopwatch.Restart();
        OverallProgress.Value = 0;
        ProgressPercentText.Text = "0%";
        try
        {
            var progress = new Progress<PtpSupplementalProgress>(UpdatePtpProgress);
            var service = new PtpSupplementalBackupService();
            IReadOnlySet<string>? selectedItemKeys = null;
            if (_loadedMediaSource == LoadedMediaSource.AndroidMtp
                && string.Equals(_loadedMediaDeviceId, device.Id, StringComparison.OrdinalIgnoreCase))
            {
                selectedItemKeys = MediaItems
                    .Where(item => item.IsSelected)
                    .Select(item => item.RemotePath)
                    .ToHashSet(StringComparer.Ordinal);
                if (selectedItemKeys.Count == 0)
                {
                    ShowError("MTP로 백업할 사진이나 영상을 하나 이상 선택해 주세요.");
                    return;
                }
            }

            using var session = await service.ScanAndroidAsync(
                device,
                DestinationBox.Text,
                selectedItemKeys,
                MtpFastScanCheck.IsChecked == true,
                progress,
                _operationCts.Token);
            var summary = session.Summary;

            OverallProgress.IsIndeterminate = false;
            BusyOverlay.Visibility = Visibility.Collapsed;
            if (summary.SelectedFiles == 0)
            {
                OverallProgress.Value = 100;
                ProgressPercentText.Text = "100%";
                ProgressText.Text = "Android 증분 검사가 끝났습니다. 추가로 복사할 항목이 없습니다.";
                CountText.Text = $"MTP {summary.TotalFiles:N0}개 · 기존 Android 백업과 모두 일치";
                ShowInformation("Android MTP 백업",
                    $"{summary.SourceName}에서 찾은 사진·영상 {summary.TotalFiles:N0}개가 " +
                    "기존 Android 백업과 모두 대응됩니다.");
                return;
            }

            var confirmation = ShowConfirmation("Android MTP 백업",
                $"장치: {summary.SourceName}\n" +
                $"MTP 전체: {summary.TotalFiles:N0}개 · {FormatBytes(summary.TotalBytes)}\n" +
                $"기존 백업과 완전 일치: {summary.CoveredGroups:N0}묶음\n" +
                $"일부만 일치: {summary.PartialGroups:N0}묶음\n" +
                $"새 항목: {summary.MissingGroups:N0}묶음\n\n" +
                $"이번에 복사: {summary.SelectedFiles:N0}개 · {FormatBytes(summary.SelectedBytes)}\n\n" +
                "일부 일치 항목은 전송 후 SHA-256으로 완전 중복을 제거합니다. 계속할까요?");
            if (!confirmation)
            {
                ProgressText.Text = "Android MTP 백업을 취소했습니다.";
                CountText.Text = $"복사 대상 {summary.SelectedFiles:N0}개 · {FormatBytes(summary.SelectedBytes)}";
                return;
            }

            SetBusy(true, "Android MTP 백업을 진행하는 중…", backupRunning: true);
            var result = await session.ImportAsync(_operationCts.Token);
            OverallProgress.IsIndeterminate = false;
            OverallProgress.Value = 100;
            ProgressPercentText.Text = "100%";
            ProgressText.Text = "Android MTP 증분 백업이 끝났습니다.";
            CountText.Text = $"가져옴 {result.ImportedFiles:N0} · 저장 {result.SavedFiles:N0} · " +
                             $"SHA-256 중복 제거 {result.RemovedExactDuplicates:N0}";
            UpdateHistorySummary(
                "Android MTP",
                result.SavedFiles,
                result.RemovedExactDuplicates,
                0,
                result.ImportedBytes,
                result.DestinationDirectory,
                "SHA-256 완전 중복 검사");
            ShowInformation("Android MTP 백업 완료",
                $"Android MTP 백업을 완료했습니다.\n\n" +
                $"가져온 파일: {result.ImportedFiles:N0}개 · {FormatBytes(result.ImportedBytes)}\n" +
                $"새로 저장: {result.SavedFiles:N0}개\n" +
                $"SHA-256 완전 일치로 제거: {result.RemovedExactDuplicates:N0}개\n\n" +
                $"저장 위치: {result.DestinationDirectory}");
        }
        catch (OperationCanceledException)
        {
            OverallProgress.IsIndeterminate = false;
            ProgressText.Text = "Android MTP 백업을 중단했습니다. 완료된 파일은 다음 검사에서 제외됩니다.";
        }
        catch (Exception exception)
        {
            OverallProgress.IsIndeterminate = false;
            ShowError($"Android MTP 백업 실패: {exception.Message}\n\n" +
                      "휴대폰 잠금을 풀고 USB 알림에서 ‘파일 전송’을 선택했는지 확인해 주세요.");
        }
        finally
        {
            _backupStopwatch.Stop();
            OverallProgress.IsIndeterminate = false;
            _operationCts?.Dispose();
            _operationCts = null;
            SetBusy(false);
        }
    }

    private void UpdatePtpProgress(PtpSupplementalProgress progress)
    {
        ReportBusyProgress(
            progress.ProcessedItems,
            progress.ProcessedBytes,
            progress.TotalItems,
            progress.Stage is "source" or "scan" ? null : progress.Percent);
        OverallProgress.IsIndeterminate = progress.Stage is "source" or "scan";
        if (!OverallProgress.IsIndeterminate)
        {
            OverallProgress.Value = progress.Percent;
            ProgressPercentText.Text = $"{progress.Percent:0.0}%";
        }
        else
        {
            ProgressPercentText.Text = "검사 중";
        }

        ProgressText.Text = progress.Message;
        if (BusyOverlay.Visibility == Visibility.Visible)
        {
            BusyOverlayTitle.Text = progress.Stage is "source" or "scan" ? "사진과 영상을 검사하는 중" : "파일을 가져오는 중";
            BusyOverlayText.Text = progress.Message;
        }
        if (progress.TotalItems > 0)
        {
            CountText.Text = $"{progress.ProcessedItems:N0}/{progress.TotalItems:N0} · " +
                             $"{FormatBytes(progress.ProcessedBytes)} / {FormatBytes(progress.TotalBytes)}";
        }
    }

    private void PcTarget_Checked(object sender, RoutedEventArgs e)
    {
        if (PcAndroidPanel is null || PcApplePanel is null || PcStartButton is null)
        {
            return;
        }

        var android = PcAndroidTargetRadio.IsChecked == true;
        PcAndroidPanel.Visibility = android ? Visibility.Visible : Visibility.Collapsed;
        PcApplePanel.Visibility = android ? Visibility.Collapsed : Visibility.Visible;
        PcStartButton.Content = android ? "Android로 보내기" : "iPhone/iPad로 보내기";
        PcProgressDetailText.Text = android
            ? "USB 디버깅과 이 컴퓨터의 RSA 허용이 필요합니다."
            : "iCloud Photos 또는 Apple Devices의 공식 사진 동기화를 사용합니다.";
    }

    private void PcAddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "휴대폰으로 보낼 사진과 영상 선택",
            Filter = "사진·영상|*.jpg;*.jpeg;*.png;*.heic;*.heif;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.dng;*.mp4;*.mov;*.m4v;*.avi;*.mkv;*.wmv;*.3gp;*.webm;*.aae;*.xmp|모든 파일|*.*",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            AddPcTransferFiles(dialog.FileNames);
        }
    }

    private void PcAddFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "휴대폰으로 보낼 폴더 선택 (여러 개 선택 가능)",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                ReturnSpecialDirectories = false
            };
            AddPcTransferFiles(dialog.FolderNames
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*", options))
                .Where(IsSupportedPcTransferFile));
        }
        catch (Exception exception)
        {
            ShowError($"폴더에서 파일을 읽지 못했습니다: {exception.Message}");
        }
    }

    private void AddPcTransferFiles(IEnumerable<string> paths)
    {
        var existing = PcTransferItems
            .Select(item => item.LocalPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var path in paths)
        {
            if (!File.Exists(path) || !existing.Add(Path.GetFullPath(path)))
            {
                continue;
            }

            var file = new FileInfo(path);
            var item = new PcTransferItem
            {
                LocalPath = file.FullName,
                Name = file.Name,
                Size = file.Length,
                Kind = ClassifyPcTransferFile(file.Name)
            };
            item.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(PcTransferItem.IsSelected))
                {
                    UpdatePcSourceSummary();
                }
            };
            PcTransferItems.Add(item);
            added++;
        }

        UpdatePcSourceSummary();
        ShowToast("PC 파일 추가", added > 0
            ? $"휴대폰으로 보낼 파일 {added:N0}개를 추가했습니다."
            : "새로 추가할 수 있는 파일이 없습니다.");
    }

    private void PcRemoveButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in PcTransferGrid.SelectedItems.Cast<PcTransferItem>().ToList())
        {
            PcTransferItems.Remove(item);
        }
        UpdatePcSourceSummary();
    }

    private void PcClearButton_Click(object sender, RoutedEventArgs e)
    {
        PcTransferItems.Clear();
        UpdatePcSourceSummary();
    }

    private void PcSelectAllButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in PcTransferItems)
        {
            item.IsSelected = true;
        }
        UpdatePcSourceSummary();
    }

    private void PcDeselectAllButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in PcTransferItems)
        {
            item.IsSelected = false;
        }
        UpdatePcSourceSummary();
    }

    private async void PcRefreshAndroidButton_Click(object sender, RoutedEventArgs e) =>
        await RefreshAdbDevicesAsync(updateFooter: false, autoLoadFiles: false);

    private void PcAppleMethodCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PcAppleDestinationBox is null || PcAppleGuidanceText is null)
        {
            return;
        }

        if (GetPcAppleMethod() == "AppleDevices")
        {
            PcAppleDestinationBox.Text = GetAppleDevicesStagingFolder();
            PcAppleGuidanceText.Text = "파일 준비 후 Apple Devices 앱의 사진에서 ‘다음에서 사진 동기화’를 켜고 이 폴더를 선택한 뒤 적용하세요.";
        }
        else
        {
            PcAppleDestinationBox.Text = FindICloudPhotosFolder() ?? string.Empty;
            PcAppleGuidanceText.Text = "iCloud for Windows의 iCloud Photos 폴더로 복사하면 업로드 후 iPhone/iPad 사진 앱에 동기화됩니다.";
        }
    }

    private void PcChooseAppleFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = GetPcAppleMethod() == "iCloud"
                ? "iCloud Photos 업로드 폴더 선택"
                : "Apple Devices에서 동기화할 사진 폴더 선택",
            InitialDirectory = Directory.Exists(PcAppleDestinationBox.Text) ? PcAppleDestinationBox.Text : null,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true)
        {
            PcAppleDestinationBox.Text = dialog.FolderName;
        }
    }

    private async void PcStartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var selected = PcTransferItems.Where(item => item.IsSelected && File.Exists(item.LocalPath)).ToList();
        if (selected.Count == 0)
        {
            ShowError("휴대폰으로 보낼 PC 파일을 하나 이상 선택해 주세요.");
            return;
        }

        var conflictPolicy = (PcConflictCombo.SelectedItem as ComboBoxItem)?.Tag as string == "Overwrite"
            ? OutboundConflictPolicy.Overwrite
            : OutboundConflictPolicy.SkipExactAndRename;
        var verifySha256 = PcVerifyHashCheck.IsChecked == true;
        var android = PcAndroidTargetRadio.IsChecked == true;
        AdbDeviceInfo? adbDevice = null;
        string destination;
        string method;

        if (android)
        {
            if (_adbExecutablePath is null)
            {
                ShowError("내장 ADB를 찾지 못했습니다. 설정에서 adb.exe 위치를 확인해 주세요.");
                return;
            }
            adbDevice = PcAdbDeviceCombo.SelectedItem as AdbDeviceInfo;
            if (adbDevice is not { IsAuthorized: true })
            {
                ShowError("USB 디버깅을 켜고 Android 기기에서 이 컴퓨터의 RSA 연결을 허용한 뒤 새로고침해 주세요.");
                return;
            }
            destination = (PcAndroidDestinationCombo.SelectedItem as ComboBoxItem)?.Tag as string
                          ?? "/sdcard/DCIM/PC Import";
            method = "PC → Android ADB Push";
        }
        else
        {
            destination = PcAppleDestinationBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(destination))
            {
                ShowError(GetPcAppleMethod() == "iCloud"
                    ? "iCloud for Windows를 설치·로그인한 뒤 iCloud Photos 폴더를 선택해 주세요."
                    : "Apple Devices에서 동기화할 PC 폴더를 선택해 주세요.");
                return;
            }
            method = GetPcAppleMethod() == "iCloud"
                ? "PC → iPhone iCloud Photos"
                : "PC → iPhone Apple Devices";
        }

        foreach (var item in selected)
        {
            item.Status = TransferStatus.Waiting;
            item.Message = null;
            item.ProgressPercent = 0;
        }

        _operationCts = new CancellationTokenSource();
        _backupStopwatch.Restart();
        PcProgressBar.Value = 0;
        PcProgressPercentText.Text = "0%";
        PcProgressText.Text = android ? "Android 전송 준비 중" : "iPhone/iPad 동기화 폴더 준비 중";
        SetBusy(true, null, backupRunning: true);
        try
        {
            var progress = new Progress<OutboundTransferProgress>(UpdatePcTransferProgress);
            OutboundTransferResult result;
            if (android)
            {
                result = await new AdbBackupService(_adbExecutablePath!).PushFilesAsync(
                    adbDevice!,
                    selected.Select(item => item.LocalPath).ToArray(),
                    destination,
                    conflictPolicy,
                    verifySha256,
                    progress,
                    _operationCts.Token);
            }
            else
            {
                result = await new LocalFolderExportService().TransferAsync(
                    selected.Select(item => item.LocalPath).ToArray(),
                    destination,
                    conflictPolicy,
                    verifySha256,
                    progress,
                    _operationCts.Token);
            }

            PcProgressText.Text = result.WasCancelled ? "전송 중단됨" : "PC 파일 전송 완료";
            PcProgressDetailText.Text = $"완료 {result.CompletedFiles:N0}개 · 건너뜀 {result.SkippedFiles:N0}개 · 실패 {result.FailedFiles:N0}개";
            UpdateHistorySummary(
                method,
                result.CompletedFiles,
                result.SkippedFiles,
                result.FailedFiles,
                result.CopiedBytes,
                result.Destination,
                verifySha256 ? "크기 + SHA-256 검증" : "파일 크기 검증");

            if (!result.WasCancelled)
            {
                var nextStep = android
                    ? "Android 갤러리가 바로 갱신되지 않으면 갤러리 앱을 다시 열어 주세요."
                    : GetPcAppleMethod() == "iCloud"
                        ? "iCloud for Windows가 업로드를 마치면 iPhone/iPad 사진 앱에 나타납니다."
                        : "이제 Apple Devices 앱 → 기기 → 사진에서 이 폴더를 선택하고 ‘적용’을 누르세요.";
                ShowInformation("PC 파일 보내기 완료",
                    $"새로 전송: {result.CompletedFiles:N0}개 · {FormatBytes(result.CopiedBytes)}\n" +
                    $"건너뜀: {result.SkippedFiles:N0}개\n실패: {result.FailedFiles:N0}개\n\n" +
                    $"대상: {result.Destination}\n\n{nextStep}");
            }
        }
        catch (OperationCanceledException)
        {
            PcProgressText.Text = "전송을 중단했습니다.";
        }
        catch (Exception exception)
        {
            PcProgressText.Text = "전송 실패";
            ShowError($"PC 파일을 휴대폰으로 보내지 못했습니다: {exception.Message}");
        }
        finally
        {
            _backupStopwatch.Stop();
            _operationCts?.Dispose();
            _operationCts = null;
            SetBusy(false);
        }
    }

    private void PcCancelButton_Click(object sender, RoutedEventArgs e)
    {
        PcProgressText.Text = "현재 파일을 안전하게 중단하는 중…";
        _operationCts?.Cancel();
    }

    private void UpdatePcTransferProgress(OutboundTransferProgress progress)
    {
        PcProgressBar.Value = progress.Percent;
        PcProgressPercentText.Text = $"{progress.Percent:0.0}%";
        PcProgressText.Text = progress.Message;
        var elapsedSeconds = Math.Max(_backupStopwatch.Elapsed.TotalSeconds, 0.001);
        var bytesPerSecond = progress.ProcessedBytes / elapsedSeconds;
        var remainingBytes = Math.Max(0, progress.TotalBytes - progress.ProcessedBytes);
        var eta = bytesPerSecond > 1 ? TimeSpan.FromSeconds(remainingBytes / bytesPerSecond) : (TimeSpan?)null;
        PcProgressDetailText.Text = $"{progress.ProcessedFiles:N0}/{progress.TotalFiles:N0} · " +
                                    $"{FormatBytes(progress.ProcessedBytes)} / {FormatBytes(progress.TotalBytes)}" +
                                    (bytesPerSecond > 1 ? $" · {FormatBytes((long)bytesPerSecond)}/s" : string.Empty) +
                                    (eta is { } remaining ? $" · 남은 약 {FormatDuration(remaining)}" : string.Empty);

        if (progress.CurrentPath is null)
        {
            return;
        }
        var item = PcTransferItems.FirstOrDefault(candidate =>
            candidate.LocalPath.Equals(progress.CurrentPath, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return;
        }
        item.Status = progress.CurrentStatus;
        item.Message = progress.Message;
        item.ProgressPercent = progress.CurrentStatus is TransferStatus.Completed or TransferStatus.Skipped
            ? 100
            : progress.CurrentStatus == TransferStatus.Failed
                ? 0
                : progress.Percent;
    }

    private void UpdatePcSourceSummary()
    {
        if (PcSourceSummaryText is null)
        {
            return;
        }
        var selected = PcTransferItems.Where(item => item.IsSelected).ToList();
        PcSourceSummaryText.Text = PcTransferItems.Count == 0
            ? "전송할 PC 파일을 추가하세요."
            : $"전체 {PcTransferItems.Count:N0}개 · 선택 {selected.Count:N0}개 · {FormatBytes(selected.Sum(item => item.Size))}";
    }

    private static bool IsSupportedPcTransferFile(string path)
    {
        var extension = Path.GetExtension(path);
        return PcPhotoExtensions.Contains(extension)
               || PcVideoExtensions.Contains(extension)
               || PcSidecarExtensions.Contains(extension);
    }

    private static MediaKind ClassifyPcTransferFile(string path)
    {
        var extension = Path.GetExtension(path);
        if (PcPhotoExtensions.Contains(extension))
        {
            return MediaKind.Photo;
        }
        if (PcVideoExtensions.Contains(extension))
        {
            return MediaKind.Video;
        }
        return PcSidecarExtensions.Contains(extension) ? MediaKind.Sidecar : MediaKind.Other;
    }

    private string GetPcAppleMethod() =>
        (PcAppleMethodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "iCloud";

    private static string GetAppleDevicesStagingFolder()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (string.IsNullOrWhiteSpace(pictures))
        {
            pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
        }
        return Path.Combine(pictures, "Mobile Photo Sync");
    }

    private static string? FindICloudPhotosFolder()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        var candidates = new[]
        {
            string.IsNullOrWhiteSpace(pictures) ? null : Path.Combine(pictures, "iCloud Photos", "Photos"),
            string.IsNullOrWhiteSpace(pictures) ? null : Path.Combine(pictures, "iCloud Photos", "Uploads"),
            Path.Combine(profile, "Pictures", "iCloud Photos", "Photos"),
            Path.Combine(profile, "Pictures", "iCloud Photos", "Uploads"),
            string.IsNullOrWhiteSpace(oneDrive) ? null : Path.Combine(oneDrive, "Pictures", "iCloud Photos", "Photos")
        };
        return candidates.FirstOrDefault(path => path is not null && Directory.Exists(path));
    }

    private void UpdateAdbProgress(AdbBackupProgress progress)
    {
        ReportBusyProgress(
            progress.ProcessedFiles,
            progress.ProcessedBytes,
            progress.TotalFiles,
            progress.Stage == "scan" ? null : progress.Percent);
        OverallProgress.IsIndeterminate = progress.Stage == "scan";
        if (!OverallProgress.IsIndeterminate)
        {
            OverallProgress.Value = progress.Percent;
            ProgressPercentText.Text = $"{progress.Percent:0.0}%";
        }
        else
        {
            ProgressPercentText.Text = "검사 중";
        }

        ProgressText.Text = progress.Message;
        if (BusyOverlay.Visibility == Visibility.Visible)
        {
            BusyOverlayTitle.Text = progress.Stage == "scan" ? "ADB 파일 목록을 읽는 중" : "ADB Pull 진행 중";
            BusyOverlayText.Text = progress.Message;
        }
        if (progress.TotalFiles > 0)
        {
            CountText.Text = $"{progress.ProcessedFiles:N0}/{progress.TotalFiles:N0} · " +
                             $"{FormatBytes(progress.ProcessedBytes)} / {FormatBytes(progress.TotalBytes)}";
        }
    }

    private void UpdateBackupProgress(BackupProgress progress)
    {
        OverallProgress.Value = progress.Percent;
        ProgressPercentText.Text = $"{progress.Percent:0.0}%";
        ProgressText.Text = progress.Message;
        var elapsedSeconds = Math.Max(_backupStopwatch.Elapsed.TotalSeconds, 0.001);
        var bytesPerSecond = progress.BytesReadFromDevice / elapsedSeconds;
        var remainingBytes = Math.Max(0, progress.TotalBytes - progress.ProcessedBytes);
        var eta = bytesPerSecond > 1 ? TimeSpan.FromSeconds(remainingBytes / bytesPerSecond) : (TimeSpan?)null;
        var speedText = bytesPerSecond > 1 ? $" · {FormatBytes((long)bytesPerSecond)}/s" : string.Empty;
        var etaText = eta is { } remaining ? $" · 남은 약 {FormatDuration(remaining)}" : string.Empty;
        CountText.Text = $"처리 {progress.ProcessedFiles:N0}/{progress.TotalFiles:N0} · 완료 {progress.CompletedFiles:N0} · " +
                         $"건너뜀 {progress.SkippedFiles:N0} · 실패 {progress.FailedFiles:N0} · " +
                         $"{FormatBytes(progress.ProcessedBytes)} / {FormatBytes(progress.TotalBytes)}{speedText}{etaText}";
    }

    private async void MediaGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        _previewCts = new CancellationTokenSource();
        var token = _previewCts.Token;

        SetPreviewSource(null);
        if (sender is not DataGrid grid || grid.SelectedItem is not MediaItem item)
        {
            SetPreviewPlaceholder("사진을 선택하면 여기에 표시됩니다.");
            return;
        }

        SetPreviewDetails(item);

        if (item.Kind != MediaKind.Photo)
        {
            SetPreviewPlaceholder(item.Kind == MediaKind.Video
                ? "동영상은 백업 후 기본 플레이어에서 확인할 수 있습니다."
                : "이 파일 형식은 이미지 미리보기를 지원하지 않습니다.");
            return;
        }

        if (item.Size > 120L * 1024 * 1024)
        {
            SetPreviewPlaceholder("120MB가 넘는 사진은 USB 대기 시간을 줄이기 위해 미리보기를 생략합니다.");
            return;
        }

        if (_loadedMediaSource == LoadedMediaSource.AndroidMtp)
        {
            SetPreviewPlaceholder("MTP에서는 파일 정보와 선택 기능을 제공합니다. 사진 미리보기는 백업 후 확인할 수 있습니다.");
            return;
        }

        if (_loadedMediaSource == LoadedMediaSource.AndroidAdb)
        {
            if (_busy || _adbExecutablePath is null || AdbDeviceCombo.SelectedItem is not AdbDeviceInfo device)
            {
                SetPreviewPlaceholder("ADB 작업이 끝난 뒤 다시 선택하면 미리보기를 불러옵니다.");
                return;
            }

            try
            {
                SetPreviewPlaceholder("ADB로 사진 미리보기를 불러오는 중…");
                await Task.Delay(250, token);
                var previewPath = GetPreviewCachePath(item);
                if (!File.Exists(previewPath) || new FileInfo(previewPath).Length != item.Size)
                {
                    var service = new AdbBackupService(_adbExecutablePath);
                    await service.DownloadFileAsync(device, item.RemotePath, previewPath, token);
                }

                ShowPreviewFromLocalFile(previewPath);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                SetPreviewPlaceholder($"ADB 미리보기를 불러오지 못했습니다.\n{exception.Message}");
            }
            return;
        }

        if (_loadedMediaSource != LoadedMediaSource.AppleAfc)
        {
            SetPreviewPlaceholder("기기를 다시 연결하고 파일 목록을 불러오세요.");
            return;
        }

        if (_busy || _source.ConnectedDeviceId is null)
        {
            SetPreviewPlaceholder("작업이 끝난 뒤 다시 선택하면 미리보기를 불러옵니다.");
            return;
        }

        try
        {
            SetPreviewPlaceholder("아이폰에서 미리보기를 불러오는 중…");
            await Task.Delay(250, token);
            var previewPath = GetPreviewCachePath(item);
            if (!File.Exists(previewPath) || new FileInfo(previewPath).Length != item.Size)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);
                await _source.DownloadFileAsync(item.RemotePath, previewPath, 0, null, token);
            }

            ShowPreviewFromLocalFile(previewPath);
        }
        catch (OperationCanceledException)
        {
            // Selection changed; the newer selection owns the preview area.
        }
        catch (NotSupportedException)
        {
            SetPreviewPlaceholder("Windows에서 이 이미지 코덱을 열 수 없습니다. HEIF 이미지 확장 설치 여부를 확인해 주세요.");
        }
        catch (Exception exception)
        {
            SetPreviewPlaceholder($"미리보기를 불러오지 못했습니다.\n{exception.Message}");
        }
    }

    private void ShowPreviewFromLocalFile(string path)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = 1100;
        bitmap.UriSource = new Uri(path, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();
        SetPreviewSource(bitmap);
        SetPreviewPlaceholder(string.Empty, visible: false);
    }

    private void SetPreviewDetails(MediaItem item)
    {
        var meta = $"{GetKindLabel(item.Kind)} · {FormatBytes(item.Size)} · {item.ModifiedUtc?.ToLocalTime():yyyy-MM-dd HH:mm}";
        PreviewName.Text = item.Name;
        PreviewMeta.Text = meta;
        PreviewPath.Text = item.RelativePath;
        DashboardPreviewName.Text = item.Name;
        DashboardPreviewMeta.Text = meta;
        DashboardPreviewPath.Text = item.RelativePath;
        SimplePreviewName.Text = item.Name;
        SimplePreviewMeta.Text = meta;
        SimplePreviewPath.Text = item.RelativePath;
    }

    private void SetPreviewSource(ImageSource? source)
    {
        PreviewImage.Source = source;
        SimplePreviewImage.Source = source;
        DashboardPreviewImage.Source = source;
    }

    private void SetPreviewPlaceholder(string text, bool visible = true)
    {
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        PreviewPlaceholder.Text = text;
        PreviewPlaceholder.Visibility = visibility;
        SimplePreviewPlaceholder.Text = text;
        SimplePreviewPlaceholder.Visibility = visibility;
        DashboardPreviewPlaceholder.Text = text;
        DashboardPreviewPlaceholder.Visibility = visibility;
    }

    private void MediaItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MediaItem.IsSelected))
        {
            UpdateSelectionSummary();
        }
    }

    private void UpdateSelectionSummary()
    {
        var sourceVisible = IsLoadedMediaVisibleForCurrentSection();
        IReadOnlyCollection<MediaItem> visibleItems = sourceVisible ? MediaItems : Array.Empty<MediaItem>();
        var selected = visibleItems.Where(item => item.IsSelected).ToList();
        var summary = $"{selected.Count:N0}개 선택 · {FormatBytes(selected.Sum(item => item.Size))}";
        SelectionSummary.Text = summary;
        SimpleSelectionSummary.Text = summary;
        DashboardSelectionSummary.Text = summary;
        DashboardFileState.Text = visibleItems.Count == 0
            ? "원본 목록 불러오기"
            : $"전체 {visibleItems.Count:N0}개 · 선택 {selected.Count:N0}개";
    }

    private bool IsLoadedMediaVisibleForCurrentSection() => _currentSection switch
    {
        "Apple" => _loadedMediaSource == LoadedMediaSource.AppleAfc,
        "Android" => _loadedMediaSource is LoadedMediaSource.AndroidAdb or LoadedMediaSource.AndroidMtp,
        _ => true
    };

    private void ReplaceLoadedMediaItems(
        IEnumerable<MediaItem> items,
        LoadedMediaSource source,
        string deviceId)
    {
        foreach (var existing in MediaItems)
        {
            existing.PropertyChanged -= MediaItem_PropertyChanged;
        }

        MediaItems.Clear();
        foreach (var item in items)
        {
            item.PropertyChanged += MediaItem_PropertyChanged;
            MediaItems.Add(item);
        }

        _loadedMediaSource = source;
        _loadedMediaDeviceId = deviceId;
        _analysis = null;
        _mediaView.Refresh();
        UpdateSelectionSummary();
        SetPreviewSource(null);
        SetPreviewDetailsEmpty();
        SetPreviewPlaceholder(source switch
        {
            LoadedMediaSource.AndroidMtp => "MTP 파일을 선택하면 이름과 촬영 정보를 확인할 수 있습니다.",
            LoadedMediaSource.AndroidAdb => "ADB 파일을 선택하면 이름과 촬영 정보를 확인할 수 있습니다.",
            _ => "사진을 선택하면 여기에 표시됩니다."
        });
        SetBusy(_busy, showOverlay: BusyOverlay.Visibility == Visibility.Visible);
    }

    private void ClearLoadedMediaItems(LoadedMediaSource source, string message)
    {
        if (_loadedMediaSource != source)
        {
            return;
        }

        _previewCts?.Cancel();
        foreach (var item in MediaItems)
        {
            item.PropertyChanged -= MediaItem_PropertyChanged;
        }

        MediaItems.Clear();
        _loadedMediaSource = LoadedMediaSource.None;
        _loadedMediaDeviceId = null;
        _analysis = null;
        _mediaView.Refresh();
        UpdateSelectionSummary();
        WorkflowFileState.Text = "원본 목록 불러오기";
        AnalysisNeededText.Text = "파일 목록을 먼저 불러오세요";
        AnalysisDetailText.Text = "신규 — · 누락 — · 변경 — · 정상 —";
        SetPreviewSource(null);
        SetPreviewDetailsEmpty();
        SetPreviewPlaceholder("기기를 연결하면 사진과 영상 목록이 표시됩니다.");
        CountText.Text = "0개 선택";
        ProgressText.Text = message;
        SetBusy(_busy, showOverlay: BusyOverlay.Visibility == Visibility.Visible);
    }

    private void SetPreviewDetailsEmpty()
    {
        PreviewName.Text = string.Empty;
        PreviewMeta.Text = string.Empty;
        PreviewPath.Text = string.Empty;
        DashboardPreviewName.Text = "—";
        DashboardPreviewMeta.Text = "—";
        DashboardPreviewPath.Text = "—";
        SimplePreviewName.Text = string.Empty;
        SimplePreviewMeta.Text = string.Empty;
        SimplePreviewPath.Text = string.Empty;
    }

    private void BeginBusyProgress(
        int? expectedItems = null,
        TimeSpan? expectedDuration = null,
        bool exactTotal = false)
    {
        _busyExpectedItems = expectedItems is > 0 ? expectedItems : null;
        _busyKnownTotalItems = exactTotal && expectedItems is > 0 ? expectedItems : null;
        _busyExpectedDuration = expectedDuration is { TotalSeconds: > 0 } ? expectedDuration : null;
        _busyProcessedItems = 0;
        _busyProcessedBytes = 0;
        _busyExplicitPercent = null;
        _busyStopwatch.Restart();
        _busyProgressTimer.Start();
        UpdateBusyProgressDisplay();
    }

    private void ReportBusyProgress(
        int processedItems,
        long processedBytes = 0,
        int totalItems = 0,
        double? explicitPercent = null)
    {
        _busyProcessedItems = Math.Max(0, processedItems);
        _busyProcessedBytes = Math.Max(0, processedBytes);
        if (totalItems > 0)
        {
            _busyKnownTotalItems = totalItems;
        }

        _busyExplicitPercent = explicitPercent is { } percent
            ? Math.Clamp(percent, 0, 100)
            : null;
        UpdateBusyProgressDisplay();
    }

    private void UpdateBusyProgressDisplay()
    {
        var elapsed = _busyStopwatch.Elapsed;
        var elapsedSeconds = Math.Max(elapsed.TotalSeconds, 0.001);
        double? percent = null;
        var estimated = false;

        if (_busyExplicitPercent is { } explicitPercent)
        {
            percent = explicitPercent;
        }
        else if (_busyKnownTotalItems is > 0)
        {
            percent = Math.Clamp(_busyProcessedItems * 100d / _busyKnownTotalItems.Value, 0, 100);
        }
        else if (_busyExpectedItems is > 0 && _busyProcessedItems > 0)
        {
            percent = Math.Clamp(_busyProcessedItems * 100d / _busyExpectedItems.Value, 0, 99);
            estimated = true;
        }
        else if (_busyExpectedDuration is { TotalSeconds: > 0 })
        {
            percent = Math.Clamp(elapsed.TotalSeconds * 100d / _busyExpectedDuration.Value.TotalSeconds, 0, 95);
            estimated = true;
        }

        BusyOverlayProgress.IsIndeterminate = percent is null;
        if (percent is { } visiblePercent)
        {
            BusyOverlayProgress.Value = visiblePercent;
            BusyOverlayPercentText.Text = estimated
                ? $"예상 {visiblePercent:0}%"
                : $"{visiblePercent:0.0}%";
        }
        else
        {
            BusyOverlayPercentText.Text = "계산 중";
        }

        var stats = _busyProcessedItems > 0
            ? $"{_busyProcessedItems:N0}개 확인"
            : "원본 항목 확인 중";
        if (_busyProcessedBytes > 0)
        {
            stats += $" · {FormatBytes(_busyProcessedBytes)}";
        }

        if (_busyProcessedItems > 0 && elapsed.TotalSeconds >= 0.5)
        {
            stats += $" · {_busyProcessedItems / elapsedSeconds:0.0}개/초";
        }
        else if (_busyProcessedBytes > 0 && elapsed.TotalSeconds >= 0.5)
        {
            stats += $" · {FormatBytes((long)(_busyProcessedBytes / elapsedSeconds))}/초";
        }
        BusyOverlayStatsText.Text = stats;

        TimeSpan? remaining = null;
        if (percent is > 0 and < 100)
        {
            remaining = TimeSpan.FromSeconds(elapsed.TotalSeconds * (100 - percent.Value) / percent.Value);
        }
        else if (_busyExpectedDuration is { } expected && elapsed < expected)
        {
            remaining = expected - elapsed;
        }

        var remainingText = percent is >= 100
            ? "완료 처리 중"
            : remaining is { TotalSeconds: >= 1 } eta && eta.TotalDays < 7
                ? $"남은 약 {FormatClock(eta)}"
                : "예상 시간 계산 중";
        BusyOverlayTimeText.Text = $"경과 {FormatClock(elapsed)} · {remainingText}";
    }

    private static string FormatClock(TimeSpan duration) => duration.TotalHours >= 1
        ? duration.ToString(@"hh\:mm\:ss")
        : duration.ToString(@"mm\:ss");

    private void SetBusy(bool busy, string? message = null, bool backupRunning = false, bool showOverlay = true)
    {
        var wasBusy = _busy;
        _busy = busy;
        if (busy && !wasBusy)
        {
            BeginBusyProgress();
        }
        else if (!busy && wasBusy)
        {
            _busyProgressTimer.Stop();
            _busyStopwatch.Stop();
        }
        var appleFilesReady = _loadedMediaSource == LoadedMediaSource.AppleAfc && MediaItems.Count > 0;
        var adbFilesReady = _loadedMediaSource == LoadedMediaSource.AndroidAdb && MediaItems.Count > 0;
        var mtpFilesReady = _loadedMediaSource == LoadedMediaSource.AndroidMtp && MediaItems.Count > 0;
        BusyOverlay.Visibility = busy && !backupRunning && showOverlay
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (busy && !backupRunning && showOverlay)
        {
            BusyOverlayTitle.Text = message?.Contains("검사", StringComparison.Ordinal) == true
                ? "파일을 검사하는 중"
                : message?.Contains("장치", StringComparison.Ordinal) == true || message?.Contains("아이폰", StringComparison.Ordinal) == true
                    ? "장치를 확인하는 중"
                    : "처리 중";
            BusyOverlayText.Text = message ?? "잠시만 기다려 주세요.";
        }
        RefreshButton.IsEnabled = !busy;
        ScanButton.IsEnabled = !busy;
        BackupButton.IsEnabled = !busy && appleFilesReady;
        SupplementalBackupButton.IsEnabled = !busy && appleFilesReady;
        AdbRefreshButton.IsEnabled = !busy;
        AdbBackupButton.IsEnabled = !busy && adbFilesReady;
        ChooseAdbButton.IsEnabled = !busy;
        AdbDeviceCombo.IsEnabled = !busy;
        AdbDcimCheck.IsEnabled = !busy;
        AdbPicturesCheck.IsEnabled = !busy;
        AdbMoviesCheck.IsEnabled = !busy;
        AndroidRefreshButton.IsEnabled = !busy;
        AndroidBackupButton.IsEnabled = !busy && mtpFilesReady;
        AndroidDeviceCombo.IsEnabled = !busy;
        MtpFastScanCheck.IsEnabled = !busy;
        DeviceCombo.IsEnabled = !busy;
        ExistingPolicyCombo.IsEnabled = !busy;
        FolderLayoutCombo.IsEnabled = !busy;
        HashCheck.IsEnabled = !busy;
        IncludeAaeCheck.IsEnabled = !busy;
        QuickAnalyzeButton.IsEnabled = !busy && appleFilesReady && !string.IsNullOrWhiteSpace(DestinationBox.Text);
        PreciseAnalyzeButton.IsEnabled = !busy && appleFilesReady && !string.IsNullOrWhiteSpace(DestinationBox.Text);
        SelectNeededButton.IsEnabled = !busy && appleFilesReady && _analysis is not null;
        PauseButton.IsEnabled = busy && backupRunning;
        SimpleAppleRefreshButton.IsEnabled = !busy;
        SimpleAppleLoadButton.IsEnabled = !busy;
        SimpleDeviceCombo.IsEnabled = !busy;
        SimpleIncludeAaeCheck.IsEnabled = !busy;
        SimpleChooseDestinationButton.IsEnabled = !busy;
        SimpleChooseAdbButton.IsEnabled = !busy;
        SimpleAdbRefreshButton.IsEnabled = !busy;
        SimpleAdbBackupButton.IsEnabled = !busy && adbFilesReady;
        SimpleAdbDeviceCombo.IsEnabled = !busy;
        SimpleAdbDcimCheck.IsEnabled = !busy;
        SimpleAdbPicturesCheck.IsEnabled = !busy;
        SimpleAdbMoviesCheck.IsEnabled = !busy;
        SimpleMtpRefreshButton.IsEnabled = !busy;
        SimpleMtpBackupButton.IsEnabled = !busy && mtpFilesReady;
        SimpleAndroidDeviceCombo.IsEnabled = !busy;
        SimpleMtpFastScanCheck.IsEnabled = !busy;
        SimpleBackupButton.IsEnabled = !busy && appleFilesReady;
        SimplePtpButton.IsEnabled = !busy && appleFilesReady;
        SimplePauseButton.IsEnabled = busy && backupRunning;
        PcTransferGrid.IsEnabled = !busy;
        PcAddFilesButton.IsEnabled = !busy;
        PcAddFolderButton.IsEnabled = !busy;
        PcRemoveButton.IsEnabled = !busy;
        PcClearButton.IsEnabled = !busy;
        PcAndroidTargetRadio.IsEnabled = !busy;
        PcAppleTargetRadio.IsEnabled = !busy;
        PcAdbDeviceCombo.IsEnabled = !busy;
        PcRefreshAndroidButton.IsEnabled = !busy;
        PcAndroidDestinationCombo.IsEnabled = !busy;
        PcAppleMethodCombo.IsEnabled = !busy;
        PcChooseAppleFolderButton.IsEnabled = !busy;
        PcConflictCombo.IsEnabled = !busy;
        PcVerifyHashCheck.IsEnabled = !busy;
        PcStartButton.IsEnabled = !busy;
        PcCancelButton.IsEnabled = busy && backupRunning && _currentSection == "PcTransfer";
        if (message is not null)
        {
            ProgressText.Text = message;
        }
    }

    private async void AppleConnectionTimer_Tick(object? sender, EventArgs e)
    {
        if (_checkingAppleConnection || _busy || _source.ConnectedDeviceId is not { } connectedDeviceId)
        {
            return;
        }

        _checkingAppleConnection = true;
        try
        {
            var devices = await _source.GetDevicesAsync(CancellationToken.None);
            if (devices.Any(device => device.Id.Equals(connectedDeviceId, StringComparison.OrdinalIgnoreCase)))
            {
                _appleMissingPolls = 0;
                return;
            }

            _appleMissingPolls++;
            if (_appleMissingPolls < 2)
            {
                return;
            }

            await _source.DisconnectAsync();
            _connectedDevice = null;
            DeviceCombo.ItemsSource = devices;
            SimpleDeviceCombo.ItemsSource = devices;
            SetHeaderConnectionState(null, "연결 안 됨", connected: false);
            SimpleConnectionText.Text = "iPhone/iPad가 분리되었습니다. 다시 연결한 뒤 새로고침하세요.";
            WorkflowDeviceState.Text = "장치 연결 대기";
            ClearLoadedMediaItems(LoadedMediaSource.AppleAfc,
                "Apple 장치 연결이 해제되어 사진과 영상 목록을 비웠습니다.");
            ShowToast("Apple 장치 연결 해제", "남아 있던 사진과 영상 목록을 정리했습니다.", true);
            _appleMissingPolls = 0;
        }
        catch (DllNotFoundException)
        {
            // 실행 중 라이브러리 상태가 바뀐 경우 다음 수동 새로고침에서 안내한다.
        }
        catch (IPhoneDeviceException)
        {
            // 일시적인 usbmux 응답 실패는 목록을 즉시 지우지 않고 다음 주기에 다시 확인한다.
        }
        finally
        {
            _checkingAppleConnection = false;
        }
    }

    private async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        _appleConnectionTimer.Stop();
        _busyProgressTimer.Stop();
        _operationCts?.Cancel();
        _previewCts?.Cancel();
        await _source.DisposeAsync();
    }

    private string GetPreviewCachePath(MediaItem item)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IPhonePhotoBackup", "PreviewCache");
        var identity = $"{_loadedMediaSource}|{_loadedMediaDeviceId}|{item.RemotePath}";
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
        return Path.Combine(root, id + Path.GetExtension(item.Name));
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }

    private static string GetKindLabel(MediaKind kind) => kind switch
    {
        MediaKind.Photo => "사진",
        MediaKind.Video => "동영상",
        MediaKind.Sidecar => "편집 정보",
        _ => "기타"
    };

    private static bool IsAaeFile(MediaItem item) =>
        Path.GetExtension(item.Name).Equals(".AAE", StringComparison.OrdinalIgnoreCase);

    private static MediaItem CreateMediaItem(AdbMediaFile file) => new()
    {
        RemotePath = file.RemotePath,
        RelativePath = file.RelativePath,
        Name = file.Name,
        Size = file.Size,
        ModifiedUtc = file.ModifiedUtc,
        Kind = file.Kind,
        IsSelected = !file.IsAlreadyBackedUp,
        BackupNeed = file.IsAlreadyBackedUp ? BackupNeedStatus.Current : BackupNeedStatus.New
    };

    private static string BuildMediaCatalogCacheKey(string source, string deviceId, string scope) =>
        $"{source}|{deviceId}|{scope}";

    private static string FormatCatalogAge(DateTimeOffset capturedUtc)
    {
        var age = DateTimeOffset.UtcNow - capturedUtc;
        if (age < TimeSpan.FromMinutes(1))
        {
            return "방금 갱신";
        }

        if (age < TimeSpan.FromHours(1))
        {
            return $"{Math.Max(1, (int)age.TotalMinutes)}분 전 갱신";
        }

        if (age < TimeSpan.FromDays(1))
        {
            return $"{Math.Max(1, (int)age.TotalHours)}시간 전 갱신";
        }

        return $"{capturedUtc.ToLocalTime():yyyy-MM-dd HH:mm} 갱신";
    }

    private IReadOnlyList<string> GetSelectedAdbRoots()
    {
        var roots = new List<string>(3);
        if (AdbDcimCheck.IsChecked == true)
        {
            roots.Add("/sdcard/DCIM");
        }
        if (AdbPicturesCheck.IsChecked == true)
        {
            roots.Add("/sdcard/Pictures");
        }
        if (AdbMoviesCheck.IsChecked == true)
        {
            roots.Add("/sdcard/Movies");
        }
        return roots;
    }

    private void SyncDestinationUi()
    {
        var destination = string.IsNullOrWhiteSpace(DestinationBox.Text)
            ? "아직 선택되지 않았습니다. 먼저 저장 폴더를 선택하세요."
            : DestinationBox.Text;
        SimpleDestinationText.Text = destination;
        WorkflowDestinationState.Text = string.IsNullOrWhiteSpace(DestinationBox.Text)
            ? "저장 폴더와 옵션 선택"
            : DestinationBox.Text;
        DashboardDestinationState.Text = string.IsNullOrWhiteSpace(DestinationBox.Text)
            ? "저장 폴더와 옵션"
            : "저장 위치 선택 완료";
        DashboardDestinationText.Text = string.IsNullOrWhiteSpace(DestinationBox.Text)
            ? "선택되지 않음"
            : DestinationBox.Text;
        UpdateAdvancedSummaryStrip();
    }

    private void UpdateAdvancedSummaryStrip()
    {
        if (AdvancedMethodSummaryText is null)
        {
            return;
        }

        var android = _currentSection == "Android";
        var useAdb = AdvancedAndroidHeroMtpRadio?.IsChecked != true;
        AdvancedMethodSummaryText.Text = android
            ? useAdb ? "ADB Pull" : "MTP"
            : "AFC 원본 백업";
        AdvancedSourceSummaryText.Text = android
            ? useAdb
                ? string.Join(", ", GetSelectedAdbRoots().Select(Path.GetFileName))
                : MtpFastScanCheck.IsChecked == true ? "DCIM / Camera" : "DCIM, Pictures, Movies"
            : IncludeAaeCheck.IsChecked == true ? "DCIM + AAE" : "DCIM";
        AdvancedDestinationSummaryText.Text = string.IsNullOrWhiteSpace(DestinationBox.Text)
            ? "선택되지 않음"
            : DestinationBox.Text;
        AdvancedProtectionSummaryText.Text = HashCheck.IsChecked == true
            ? "빠른 중복 검사 + SHA-256"
            : "빠른 중복 검사";
    }

    private void UpdateDashboardDeviceSummary()
    {
        var appleDeviceName = DeviceCombo.SelectedItem is DeviceInfo apple ? apple.DisplayName : null;
        var androidDeviceName = AdbDeviceCombo.SelectedItem is AdbDeviceInfo adb
            ? adb.DisplayName
            : AndroidDeviceCombo.SelectedItem is PtpBackupDevice android
                ? android.DisplayName
                : null;
        var deviceName = _currentSection switch
        {
            "Apple" => appleDeviceName,
            "Android" => androidDeviceName,
            _ => appleDeviceName ?? androidDeviceName
        };
        TopSelectedDeviceText.Text = deviceName ?? "없음";
        DashboardConnectedDeviceText.Text = deviceName ?? "연결 대기";
        DashboardDeviceState.Text = deviceName ?? "Apple 또는 Android 선택";
        AdvancedAppleHeroDeviceText.Text = appleDeviceName ?? "Apple 기기 검색 전";
        AdvancedAndroidHeroDeviceText.Text = androidDeviceName ?? "Android 기기 검색 전";
    }

    private void SetHeaderConnectionState(
        string? deviceName,
        string status,
        bool connected,
        bool warning = false)
    {
        TopSelectedDeviceText.Text = string.IsNullOrWhiteSpace(deviceName) ? "없음" : deviceName;
        ConnectionText.Text = status;
        ConnectionDot.Fill = connected
            ? (Brush)FindResource("SuccessBrush")
            : warning
                ? (Brush)FindResource("WarningBrush")
                : (Brush)FindResource("DangerBrush");
        ConnectionBadge.Background = new SolidColorBrush(connected
            ? Color.FromRgb(241, 250, 244)
            : warning
                ? Color.FromRgb(255, 248, 235)
                : Color.FromRgb(255, 243, 244));
        ConnectionBadge.BorderBrush = new SolidColorBrush(connected
            ? Color.FromRgb(194, 226, 202)
            : warning
                ? Color.FromRgb(246, 213, 157)
                : Color.FromRgb(242, 195, 201));
    }

    private void UpdateHistorySummary(
        string method,
        int completed,
        int skipped,
        int failed,
        long bytes,
        string destination,
        string integrity)
    {
        var elapsed = _backupStopwatch.Elapsed;
        var duration = elapsed.TotalHours >= 1
            ? elapsed.ToString(@"hh\:mm\:ss")
            : elapsed.ToString(@"mm\:ss");
        var hasFailures = failed > 0;

        HistoryHeadline.Text = hasFailures ? "백업 완료 · 일부 오류" : "백업 완료";
        HistorySummaryText.Text = $"{DateTime.Now:yyyy-MM-dd HH:mm} · {method}";
        DashboardLastBackupText.Text = $"{DateTime.Now:MM-dd HH:mm}";
        HistoryCompletedText.Text = $"{completed:N0}개";
        HistorySkippedText.Text = $"{skipped:N0}개";
        HistoryFailedText.Text = $"{failed:N0}개";
        HistoryBytesText.Text = FormatBytes(bytes);
        HistoryDurationText.Text = duration;
        HistorySpeedText.Text = elapsed.TotalSeconds > 0.01
            ? $"{FormatBytes((long)(bytes / elapsed.TotalSeconds))}/s"
            : "—";
        HistoryLastOperationText.Text = $"{method} · {completed:N0}개 저장";
        HistoryStatusText.Text = hasFailures ? "오류 포함" : "완료";
        HistoryStatusText.Foreground = hasFailures
            ? new SolidColorBrush(Color.FromRgb(201, 71, 71))
            : new SolidColorBrush(Color.FromRgb(39, 169, 79));
        HistoryDestinationText.Text = destination;
        HistoryMethodText.Text = method;
        HistoryIntegrityText.Text = integrity;
        SidebarSummaryText.Text = $"새 파일 {completed:N0}개\n건너뜀 {skipped:N0}개\n오류 파일 {failed:N0}개";
    }

    private BackupFolderLayout GetSelectedFolderLayout() => FolderLayoutCombo.SelectedIndex == 1
        ? BackupFolderLayout.PreserveDcim
        : BackupFolderLayout.SeparateByMediaType;

    private void SelectCompatibleFolderLayout(string destinationDirectory)
    {
        var hasLegacyDcim = Directory.Exists(Path.Combine(destinationDirectory, "DCIM"));
        var hasSeparatedFolders = Directory.Exists(Path.Combine(destinationDirectory, "Photos"))
                                  || Directory.Exists(Path.Combine(destinationDirectory, "Videos"));
        FolderLayoutCombo.SelectedIndex = hasLegacyDcim && !hasSeparatedFolders ? 1 : 0;
    }

    private static string BuildSourceSummary(IEnumerable<MediaItem> items)
    {
        var list = items as IReadOnlyCollection<MediaItem> ?? items.ToList();
        return $"AFC 원본 총 {list.Count:N0}개 · {FormatBytes(list.Sum(item => item.Size))} · {BuildKindSummary(list)}";
    }

    private static string BuildKindSummary(IEnumerable<MediaItem> items)
    {
        var list = items as IReadOnlyCollection<MediaItem> ?? items.ToList();
        var photos = list.Where(item => item.Kind == MediaKind.Photo).ToList();
        var videos = list.Where(item => item.Kind == MediaKind.Video).ToList();
        var auxiliary = list.Where(item => item.Kind is MediaKind.Sidecar or MediaKind.Other).ToList();
        return $"사진 {photos.Count:N0}개/{FormatBytes(photos.Sum(item => item.Size))} · " +
               $"영상 {videos.Count:N0}개/{FormatBytes(videos.Sum(item => item.Size))} · " +
               $"보조·기타 {auxiliary.Count:N0}개/{FormatBytes(auxiliary.Sum(item => item.Size))}";
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalHours >= 1)
        {
            return $"{(int)duration.TotalHours}시간 {duration.Minutes}분";
        }

        if (duration.TotalMinutes >= 1)
        {
            return $"{duration.Minutes}분 {duration.Seconds}초";
        }

        return $"{Math.Max(1, duration.Seconds)}초";
    }

    private void ShowError(string message)
    {
        ProgressText.Text = message.Split('\n')[0];
        ShowToast("확인이 필요합니다", message.Split('\n')[0], true);
        var dialog = new ModernDialogWindow("확인이 필요합니다", message, confirmation: false, warning: true)
        {
            Owner = this
        };
        dialog.ShowDialog();
    }

    private void ShowInformation(string title, string message)
    {
        ShowToast(title, message.Split('\n')[0]);
        var dialog = new ModernDialogWindow(title, message, confirmation: false, warning: false)
        {
            Owner = this
        };
        dialog.ShowDialog();
    }

    private bool ShowConfirmation(string title, string message)
    {
        BusyOverlay.Visibility = Visibility.Collapsed;
        var dialog = new ModernDialogWindow(title, message, confirmation: true, warning: false)
        {
            Owner = this
        };
        return dialog.ShowDialog() == true;
    }

    private void ShowToast(string title, string message, bool isWarning = false)
    {
        if (!_preferences.ShowActionNotifications || !IsLoaded || ToastHost is null)
        {
            return;
        }

        _toastTimer?.Stop();
        ToastTitle.Text = title;
        ToastMessage.Text = message;
        ToastIcon.Text = isWarning ? "\uE7BA" : "\uE73E";
        ToastIcon.Foreground = isWarning
            ? new SolidColorBrush(Color.FromRgb(194, 112, 0))
            : (Brush)FindResource("AccentBrush");
        ToastIconBackground.Background = isWarning
            ? new SolidColorBrush(Color.FromRgb(255, 243, 214))
            : (Brush)FindResource("AccentDarkBrush");
        ToastHost.BorderBrush = isWarning
            ? new SolidColorBrush(Color.FromRgb(235, 192, 112))
            : new SolidColorBrush(Color.FromRgb(187, 216, 233));
        ToastHost.Visibility = Visibility.Visible;
        ToastHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
        ToastTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            var fade = new DoubleAnimation(ToastHost.Opacity, 0, TimeSpan.FromMilliseconds(180));
            fade.Completed += (_, _) => ToastHost.Visibility = Visibility.Collapsed;
            ToastHost.BeginAnimation(OpacityProperty, fade);
        };
        _toastTimer.Start();
    }
}
