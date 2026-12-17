using FxePet.Core;
using FxePet.Native;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace FxePet.UI;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Func<BeatSnapshot> _getBeatSnapshot;
    private readonly Func<string?> _getActiveAudioApp;
    private readonly Func<List<AudioSessionApp>> _getAudioApps;
    private readonly Action _onSettingsChanged;
    private readonly Action _onThirstyIntervalChanged;
    private readonly Action _onImmediateShutdown;
    private readonly DispatcherTimer _bpmRefreshTimer;
    private readonly DispatcherTimer _debouncedSaveTimer;
    private CancellationTokenSource? _updateCts;
    private UpdateCheckResult? _latestUpdateResult;

    private static int _selectedTabIndex;

    private bool _initializing = true;
    private bool _pendingSave;

    public SettingsWindow(
        AppSettings settings,
        Func<BeatSnapshot> getBeatSnapshot,
        Func<string?> getActiveAudioApp,
        Func<List<AudioSessionApp>> getAudioApps,
        Action onSettingsChanged,
        Action onThirstyIntervalChanged,
        Action onImmediateShutdown)
    {
        InitializeComponent();
        _settings = settings;
        _getBeatSnapshot = getBeatSnapshot;
        _getActiveAudioApp = getActiveAudioApp;
        _getAudioApps = getAudioApps;
        _onSettingsChanged = onSettingsChanged;
        _onThirstyIntervalChanged = onThirstyIntervalChanged;
        _onImmediateShutdown = onImmediateShutdown;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Api.EnableDarkTitleBar(hwnd);
        };

        _debouncedSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _debouncedSaveTimer.Tick += (_, _) =>
        {
            _debouncedSaveTimer.Stop();
            FlushPendingSave();
        };

        MainTabs.SelectedIndex = Math.Clamp(_selectedTabIndex, 0, MainTabs.Items.Count - 1);

        SyncControlsFromSettings();
        if (_settings.AudioWhitelistEnabled)
        {
            RebuildWhitelistCheckboxes();
        }

        _bpmRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _bpmRefreshTimer.Tick += (_, _) => UpdateLiveBpmText();
        _bpmRefreshTimer.Start();
        Closing += (_, _) =>
        {
            CommitAllPendingEdits();
            FlushPendingSave();
        };
        Closed += (_, _) =>
        {
            _selectedTabIndex = MainTabs.SelectedIndex;
            _bpmRefreshTimer.Stop();
            _debouncedSaveTimer.Stop();
            _updateCts?.Cancel();
            _updateCts?.Dispose();
            FlushPendingSave();
        };
        VersionText.Text = $"当前版本：{AppUpdater.CurrentVersionTag}";
        UpdateLiveBpmText();
    }

    private void ScheduleDebouncedSave()
    {
        _pendingSave = true;
        _debouncedSaveTimer.Stop();
        _debouncedSaveTimer.Start();
    }

    private void FlushPendingSave()
    {
        if (!_pendingSave) return;
        _pendingSave = false;
        _settings.Save();
    }

    private void UpdateLiveBpmText()
    {
        if (!_settings.MusicDanceEnabled)
        {
            LiveBpmText.Text = "音乐律动已关闭";
            return;
        }

        var snap = _getBeatSnapshot();
        string? src = _getActiveAudioApp();
        string srcSuffix = !string.IsNullOrWhiteSpace(src) ? $" · {src}" : string.Empty;

        if (!snap.IsAudioActive)
        {
            LiveBpmText.Text = _settings.AudioWhitelistEnabled ? "等待白名单程序播放..." : "等待音乐播放...";
        }
        else if (snap.IsBeatLocked)
        {
            string bpmStr = Math.Abs(snap.RawBpm - snap.EffectiveBpm) > 1.0
                ? $"{snap.RawBpm:0}→{snap.EffectiveBpm:0} BPM"
                : $"{snap.RawBpm:0} BPM";
            LiveBpmText.Text = $"{bpmStr}{srcSuffix}";
        }
        else
        {
            LiveBpmText.Text = $"分析节拍中 ({snap.Confidence:P0}){srcSuffix}";
        }
    }

    public void SyncControlsFromSettings()
    {
        _initializing = true;
        _settings.EnsureDrinkDateCurrent();

        HeightSlider.Value = _settings.PetHeightPx;
        HeightStepper.SetValueSilently(_settings.PetHeightPx);

        CropSlider.Value = _settings.CrawlBottomCropPercent;
        CropStepper.SetValueSilently(_settings.CrawlBottomCropPercent);

        BrightnessSlider.Value = _settings.PetBrightnessPercent;
        BrightnessStepper.SetValueSilently(_settings.PetBrightnessPercent);

        OpacitySlider.Value = _settings.PetOpacityPercent;
        OpacityStepper.SetValueSilently(_settings.PetOpacityPercent);

        SpeedSlider.Value = _settings.CrawlSpeedPxPerSec;
        SpeedSlider.IsEnabled = !_settings.RandomCrawlSpeedEnabled;
        SpeedStepper.DisplayOverride = _settings.RandomCrawlSpeedEnabled ? "随机" : null;
        SpeedStepper.SetValueSilently(_settings.CrawlSpeedPxPerSec);
        RandomSpeedCheck.IsChecked = _settings.RandomCrawlSpeedEnabled;

        CrawlNormalRadio.IsChecked = !_settings.WriggleCrawlEnabled;
        CrawlWriggleRadio.IsChecked = _settings.WriggleCrawlEnabled;

        WriggleAmpSlider.Value = _settings.WriggleAmplitudePercent;
        WriggleAmpStepper.SetValueSilently(_settings.WriggleAmplitudePercent);
        WriggleFreqSlider.Value = _settings.WriggleFrequencyHz;
        WriggleFreqStepper.SetValueSilently(_settings.WriggleFrequencyHz);
        WriggleAmpPanel.Visibility = _settings.WriggleCrawlEnabled ? Visibility.Visible : Visibility.Collapsed;

        BoundaryAllRadio.IsChecked = _settings.BoundaryMode == CrawlBoundaryMode.AllWindowsOuterEmpty;
        BoundaryFocusRadio.IsChecked = _settings.BoundaryMode == CrawlBoundaryMode.ForegroundWindowAndScreen;
        CornerTuckCheck.IsChecked = _settings.CornerTuckEnabled;
        MultiMonitorCheck.IsChecked = _settings.MultiMonitorCrawlEnabled;

        double minM = Math.Clamp(Math.Round(_settings.ThirstyMinMinutes), 1, 15);
        ThirstySlider.Value = minM;
        ThirstyStepper.SetValueSilently(minM);

        int currentStage = _settings.GetDrinkTier(Math.Max(1, _settings.TodayDrinkCount));
        DrinkCountText.Text = $"今日已共饮：{_settings.TodayDrinkCount} 杯（当前 {currentStage} 阶段）";
        if (!Tier2CupsBox.IsKeyboardFocused)
            Tier2CupsBox.Text = _settings.DrinkTier2MinCups.ToString();
        if (!Tier3CupsBox.IsKeyboardFocused)
            Tier3CupsBox.Text = _settings.DrinkTier3MinCups.ToString();

        MusicDanceCheck.IsChecked = _settings.MusicDanceEnabled;
        BpmSyncCheck.IsChecked = _settings.BpmSyncEnabled;

        AudioAllRadio.IsChecked = !_settings.AudioWhitelistEnabled;
        AudioWhitelistRadio.IsChecked = _settings.AudioWhitelistEnabled;
        AudioWhitelistPanel.Visibility = _settings.AudioWhitelistEnabled ? Visibility.Visible : Visibility.Collapsed;

        ThirstyEventCheck.IsChecked = _settings.ThirstyEventEnabled;
        AlwaysHappyDrinkCheck.IsChecked = _settings.AlwaysHappyDrink;
        RandomTurnCheck.IsChecked = _settings.RandomTurnaround;
        RandomTurnSlider.Value = _settings.RandomTurnaroundChancePercent;
        RandomTurnStepper.SetValueSilently(_settings.RandomTurnaroundChancePercent);
        RandomTurnPanel.Visibility = _settings.RandomTurnaround ? Visibility.Visible : Visibility.Collapsed;

        ClickThroughCheck.IsChecked = _settings.ClickThrough;
        ShakeDropCheck.IsChecked = _settings.ShakeDropEnabled;
        HideFullscreenCheck.IsChecked = _settings.HideOnFullscreen;
        LiveCaptureCheck.IsChecked = _settings.LiveCaptureEnabled;
        StartupCheck.IsChecked = _settings.StartWithWindows;
        _initializing = false;
    }

    private void RebuildWhitelistCheckboxes()
    {
        WhitelistItemsHost.Children.Clear();

        var liveApps = _getAudioApps();
        var liveMap = new Dictionary<string, AudioSessionApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in liveApps)
        {
            liveMap[AudioSessionFilter.NormalizeProcessName(app.ProcessName)] = app;
        }

        var orderedNames = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var app in liveApps)
        {
            string norm = AudioSessionFilter.NormalizeProcessName(app.ProcessName);
            if (seen.Add(norm)) orderedNames.Add(norm);
        }

        foreach (var saved in _settings.AudioWhitelistApps)
        {
            string norm = AudioSessionFilter.NormalizeProcessName(saved);
            if (!string.IsNullOrWhiteSpace(norm) && seen.Add(norm))
                orderedNames.Add(norm);
        }

        foreach (var procName in orderedNames)
        {
            bool isChecked = AudioSessionFilter.IsWhitelisted(procName, _settings.AudioWhitelistApps);
            bool isAudibleNow = liveMap.TryGetValue(procName, out var live) && live.PeakLevel >= 0.005f;
            string label = isAudibleNow ? $"{procName}  ●" : procName;

            var cb = new CheckBox
            {
                Content = label,
                IsChecked = isChecked,
                Tag = procName,
                Margin = new Thickness(0, 2, 0, 2),
                FontSize = 12,
                Foreground = isAudibleNow
                    ? new SolidColorBrush(Color.FromRgb(247, 168, 190))
                    : new SolidColorBrush(Color.FromRgb(220, 220, 228))
            };
            cb.Click += OnWhitelistItemToggled;
            WhitelistItemsHost.Children.Add(cb);
        }
    }

    private void OnWhitelistItemToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.Tag is not string procName)
            return;

        if (cb.IsChecked == true)
        {
            if (!AudioSessionFilter.IsWhitelisted(procName, _settings.AudioWhitelistApps))
                _settings.AudioWhitelistApps.Add(procName);
        }
        else
        {
            _settings.AudioWhitelistApps.RemoveAll(
                x => string.Equals(AudioSessionFilter.NormalizeProcessName(x), procName, StringComparison.OrdinalIgnoreCase));
        }

        _settings.Save();
        _onSettingsChanged();
    }

    private void OnAddWhitelistProcClick(object sender, RoutedEventArgs e)
    {
        string raw = CustomProcTextBox.Text;
        string norm = AudioSessionFilter.NormalizeProcessName(raw);
        if (string.IsNullOrWhiteSpace(norm)) return;

        if (!AudioSessionFilter.IsWhitelisted(norm, _settings.AudioWhitelistApps))
        {
            _settings.AudioWhitelistApps.Add(norm);
            _settings.Save();
            _onSettingsChanged();
        }

        CustomProcTextBox.Clear();
        RebuildWhitelistCheckboxes();
    }

    private void OnRefreshAudioAppsClick(object sender, RoutedEventArgs e)
    {
        RebuildWhitelistCheckboxes();
    }

    private void OnAudioFilterModeChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _settings.AudioWhitelistEnabled = AudioWhitelistRadio.IsChecked == true;
        AudioWhitelistPanel.Visibility = _settings.AudioWhitelistEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (_settings.AudioWhitelistEnabled)
        {
            RebuildWhitelistCheckboxes();
        }
        _settings.Save();
        _onSettingsChanged();
        UpdateLiveBpmText();
    }

    private void SetSliderSilently(Slider slider, double value)
    {
        bool prev = _initializing;
        _initializing = true;
        slider.Value = value;
        _initializing = prev;
    }

    private void OnHeightSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double v = Math.Round(HeightSlider.Value);
        _settings.PetHeightPx = v;
        HeightStepper.SetValueSilently(v);
        ScheduleDebouncedSave();
    }

    private void OnHeightStepperChanged(object? sender, double v)
    {
        if (_initializing) return;
        _settings.PetHeightPx = v;
        SetSliderSilently(HeightSlider, v);
        ScheduleDebouncedSave();
    }

    private void OnCropSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double v = Math.Round(CropSlider.Value);
        _settings.CrawlBottomCropPercent = v;
        CropStepper.SetValueSilently(v);
        ScheduleDebouncedSave();
    }

    private void OnCropStepperChanged(object? sender, double v)
    {
        if (_initializing) return;
        _settings.CrawlBottomCropPercent = v;
        SetSliderSilently(CropSlider, v);
        ScheduleDebouncedSave();
    }

    private void OnBrightnessSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double v = Math.Round(BrightnessSlider.Value);
        _settings.PetBrightnessPercent = v;
        BrightnessStepper.SetValueSilently(v);
        ScheduleDebouncedSave();
    }

    private void OnBrightnessStepperChanged(object? sender, double v)
    {
        if (_initializing) return;
        _settings.PetBrightnessPercent = v;
        SetSliderSilently(BrightnessSlider, v);
        ScheduleDebouncedSave();
    }

    private void OnOpacitySliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double v = Math.Round(OpacitySlider.Value);
        _settings.PetOpacityPercent = v;
        OpacityStepper.SetValueSilently(v);
        ScheduleDebouncedSave();
    }

    private void OnOpacityStepperChanged(object? sender, double v)
    {
        if (_initializing) return;
        _settings.PetOpacityPercent = v;
        SetSliderSilently(OpacitySlider, v);
        ScheduleDebouncedSave();
    }

    private void OnSpeedSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double v = Math.Round(SpeedSlider.Value);
        _settings.CrawlSpeedPxPerSec = v;
        SpeedStepper.SetValueSilently(v);
        ScheduleDebouncedSave();
    }

    private void OnSpeedStepperChanged(object? sender, double v)
    {
        if (_initializing) return;
        _settings.CrawlSpeedPxPerSec = v;
        SetSliderSilently(SpeedSlider, v);
        ScheduleDebouncedSave();
    }

    private void OnWriggleAmpSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double v = Math.Round(WriggleAmpSlider.Value);
        _settings.WriggleAmplitudePercent = v;
        WriggleAmpStepper.SetValueSilently(v);
        ScheduleDebouncedSave();
    }

    private void OnWriggleAmpStepperChanged(object? sender, double v)
    {
        if (_initializing) return;
        _settings.WriggleAmplitudePercent = v;
        SetSliderSilently(WriggleAmpSlider, v);
        ScheduleDebouncedSave();
    }

    private void OnWriggleFreqSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double v = Math.Round(WriggleFreqSlider.Value, 1);
        _settings.WriggleFrequencyHz = v;
        WriggleFreqStepper.SetValueSilently(v);
        ScheduleDebouncedSave();
    }

    private void OnWriggleFreqStepperChanged(object? sender, double v)
    {
        if (_initializing) return;
        _settings.WriggleFrequencyHz = v;
        SetSliderSilently(WriggleFreqSlider, v);
        ScheduleDebouncedSave();
    }

    private void ApplyThirstyMinutes(double minM)
    {
        double rounded = Math.Clamp(Math.Round(minM), 1, 15);
        _settings.ThirstyMinMinutes = rounded;
        _settings.ThirstyMaxMinutes = Math.Round(rounded * 1.8, 1);
        _onThirstyIntervalChanged();
        ScheduleDebouncedSave();
    }

    private void OnThirstySliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double v = Math.Round(ThirstySlider.Value);
        ThirstyStepper.SetValueSilently(v);
        ApplyThirstyMinutes(v);
    }

    private void OnThirstyStepperChanged(object? sender, double v)
    {
        if (_initializing) return;
        SetSliderSilently(ThirstySlider, v);
        ApplyThirstyMinutes(v);
    }

    private void OnRandomTurnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double v = Math.Round(RandomTurnSlider.Value);
        _settings.RandomTurnaroundChancePercent = v;
        RandomTurnStepper.SetValueSilently(v);
        ScheduleDebouncedSave();
    }

    private void OnRandomTurnStepperChanged(object? sender, double v)
    {
        if (_initializing) return;
        _settings.RandomTurnaroundChancePercent = v;
        SetSliderSilently(RandomTurnSlider, v);
        ScheduleDebouncedSave();
    }

    private void OnResetDrinksClick(object sender, RoutedEventArgs e)
    {
        _settings.ResetDrinkCount();
        SyncControlsFromSettings();
        _onSettingsChanged();
    }

    private void CommitAllPendingEdits()
    {
        HeightStepper.CommitPendingEdit();
        CropStepper.CommitPendingEdit();
        BrightnessStepper.CommitPendingEdit();
        OpacityStepper.CommitPendingEdit();
        SpeedStepper.CommitPendingEdit();
        WriggleAmpStepper.CommitPendingEdit();
        WriggleFreqStepper.CommitPendingEdit();
        ThirstyStepper.CommitPendingEdit();
        RandomTurnStepper.CommitPendingEdit();
        CommitDrinkTierInputs(onlyIfChanged: true);
    }

    private void CommitDrinkTierInputs(bool onlyIfChanged = false)
    {
        if (_initializing) return;

        int tier2 = int.TryParse(Tier2CupsBox.Text.Trim(), out int t2)
            ? Math.Clamp(t2, 1, 999)
            : _settings.DrinkTier2MinCups;
        int tier3 = int.TryParse(Tier3CupsBox.Text.Trim(), out int t3)
            ? Math.Clamp(t3, 1, 999)
            : _settings.DrinkTier3MinCups;

        if (tier3 < tier2)
            tier3 = tier2;

        bool changed = tier2 != _settings.DrinkTier2MinCups || tier3 != _settings.DrinkTier3MinCups;
        if (onlyIfChanged && !changed)
            return;

        _settings.DrinkTier2MinCups = tier2;
        _settings.DrinkTier3MinCups = tier3;
        if (changed)
        {
            _settings.Save();
            _onSettingsChanged();
        }
        Tier2CupsBox.Text = _settings.DrinkTier2MinCups.ToString();
        Tier3CupsBox.Text = _settings.DrinkTier3MinCups.ToString();
        int currentStage = _settings.GetDrinkTier(Math.Max(1, _settings.TodayDrinkCount));
        DrinkCountText.Text = $"今日已共饮：{_settings.TodayDrinkCount} 杯（当前 {currentStage} 阶段）";
    }

    private void OnDrinkTierBoxLostFocus(object sender, RoutedEventArgs e)
    {
        CommitDrinkTierInputs();
    }

    private void OnDrinkTierBoxKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            CommitDrinkTierInputs();
            if (sender is TextBox tb) tb.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Escape)
        {
            Tier2CupsBox.Text = _settings.DrinkTier2MinCups.ToString();
            Tier3CupsBox.Text = _settings.DrinkTier3MinCups.ToString();
            e.Handled = true;
        }
    }

    private void OnCrawlModeChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _settings.WriggleCrawlEnabled = CrawlWriggleRadio.IsChecked == true;
        WriggleAmpPanel.Visibility = _settings.WriggleCrawlEnabled ? Visibility.Visible : Visibility.Collapsed;
        _settings.BoundaryMode = BoundaryFocusRadio.IsChecked == true
            ? CrawlBoundaryMode.ForegroundWindowAndScreen
            : CrawlBoundaryMode.AllWindowsOuterEmpty;
        _settings.Save();
        _onSettingsChanged();
    }

    private void OnOptionToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;

        bool prevThirsty = _settings.ThirstyEventEnabled;

        _settings.RandomCrawlSpeedEnabled = RandomSpeedCheck.IsChecked == true;
        SpeedSlider.IsEnabled = !_settings.RandomCrawlSpeedEnabled;
        SpeedStepper.DisplayOverride = _settings.RandomCrawlSpeedEnabled ? "随机" : null;
        SpeedStepper.SetValueSilently(_settings.CrawlSpeedPxPerSec);

        _settings.CornerTuckEnabled = CornerTuckCheck.IsChecked == true;
        _settings.MultiMonitorCrawlEnabled = MultiMonitorCheck.IsChecked == true;
        _settings.MusicDanceEnabled = MusicDanceCheck.IsChecked == true;
        _settings.BpmSyncEnabled = BpmSyncCheck.IsChecked == true;
        _settings.ThirstyEventEnabled = ThirstyEventCheck.IsChecked == true;
        _settings.AlwaysHappyDrink = AlwaysHappyDrinkCheck.IsChecked == true;
        _settings.ClickThrough = ClickThroughCheck.IsChecked == true;
        _settings.RandomTurnaround = RandomTurnCheck.IsChecked == true;
        RandomTurnPanel.Visibility = _settings.RandomTurnaround ? Visibility.Visible : Visibility.Collapsed;
        _settings.ShakeDropEnabled = ShakeDropCheck.IsChecked == true;
        _settings.HideOnFullscreen = HideFullscreenCheck.IsChecked == true;
        _settings.LiveCaptureEnabled = LiveCaptureCheck.IsChecked == true;

        if (!prevThirsty && _settings.ThirstyEventEnabled)
            _onThirstyIntervalChanged();

        bool wantStartup = StartupCheck.IsChecked == true;
        if (wantStartup != _settings.StartWithWindows)
        {
            _settings.ApplyStartupSetting(wantStartup);
        }

        _settings.Save();
        _onSettingsChanged();
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        System.Windows.Input.Keyboard.ClearFocus();
        _settings.PetHeightPx = 72.0;
        _settings.CrawlBottomCropPercent = 0.0;
        _settings.PetBrightnessPercent = 100.0;
        _settings.PetOpacityPercent = 100.0;
        _settings.CrawlSpeedPxPerSec = 135.0;
        _settings.RandomCrawlSpeedEnabled = false;
        _settings.WriggleCrawlEnabled = false;
        _settings.WriggleAmplitudePercent = 50.0;
        _settings.WriggleFrequencyHz = 2.0;
        _settings.CornerTuckEnabled = true;
        _settings.MultiMonitorCrawlEnabled = false;
        _settings.BoundaryMode = CrawlBoundaryMode.AllWindowsOuterEmpty;
        _settings.ThirstyMinMinutes = 3.0;
        _settings.ThirstyMaxMinutes = 6.0;
        _settings.DrinkTier2MinCups = 4;
        _settings.DrinkTier3MinCups = 7;
        _settings.MusicDanceEnabled = true;
        _settings.BpmSyncEnabled = true;
        _settings.AudioWhitelistEnabled = false;
        _settings.AudioWhitelistApps = AppSettings.CreateDefaultAudioWhitelist();
        _settings.ThirstyEventEnabled = true;
        _settings.AlwaysHappyDrink = false;
        _settings.ClickThrough = false;
        _settings.RandomTurnaround = true;
        _settings.RandomTurnaroundChancePercent = 35.0;
        _settings.ShakeDropEnabled = true;
        _settings.HideOnFullscreen = true;
        _settings.LiveCaptureEnabled = false;
        _settings.Save();

        SyncControlsFromSettings();
        if (_settings.AudioWhitelistEnabled)
        {
            RebuildWhitelistCheckboxes();
        }
        _onThirstyIntervalChanged();
        _onSettingsChanged();
    }

    private void OnOpenReleasesClick(object sender, RoutedEventArgs e)
    {
        AppUpdater.OpenReleasesPage(_latestUpdateResult?.ReleaseUrl);
    }

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();

        CheckUpdateBtn.IsEnabled = false;
        CheckUpdateBtn.Content = "检查中...";
        UpdateStatusPanel.Visibility = Visibility.Visible;
        UpdateProgressRow.Visibility = Visibility.Collapsed;
        UpdateActionRow.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = "正在连接 GitHub Releases...";

        var result = await AppUpdater.CheckForUpdateAsync(_updateCts.Token);
        _latestUpdateResult = result;

        CheckUpdateBtn.IsEnabled = true;
        CheckUpdateBtn.Content = "检查更新";

        if (!result.Success)
        {
            UpdateStatusText.Text = result.ErrorMessage ?? "检查更新失败，请点击 Releases 手动查看。";
            return;
        }

        if (!result.HasUpdate)
        {
            UpdateStatusText.Text = $"已是最新版本（GitHub 最新：{result.LatestTag}）";
            return;
        }

        string sizeStr = result.AssetSizeBytes > 0
            ? $"（约 {result.AssetSizeBytes / 1024.0 / 1024.0:0.0} MB）"
            : string.Empty;
        string editionStr = result.IsStandaloneEdition ? "standalone 独立版" : "轻量版";
        UpdateStatusText.Text = $"发现新版本 {result.LatestTag} · 将匹配{editionStr}{sizeStr}";

        if (!string.IsNullOrWhiteSpace(result.DownloadUrl))
        {
            DownloadUpdateBtn.IsEnabled = true;
            DownloadUpdateBtn.Content = "下载并更新";
            UpdateActionRow.Visibility = Visibility.Visible;
        }
    }

    private async void OnDownloadUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_latestUpdateResult == null) return;

        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();

        CheckUpdateBtn.IsEnabled = false;
        DownloadUpdateBtn.IsEnabled = false;
        DownloadUpdateBtn.Content = "下载中...";
        UpdateProgressRow.Visibility = Visibility.Visible;
        UpdateProgressFill.Width = 0;

        var progress = new Progress<double>(ratio =>
        {
            double trackWidth = UpdateProgressRow.ActualWidth > 10 ? UpdateProgressRow.ActualWidth : 300;
            UpdateProgressFill.Width = trackWidth * Math.Clamp(ratio, 0.0, 1.0);
            UpdateStatusText.Text = $"正在下载 {_latestUpdateResult.LatestTag} ... {ratio:P0}";
        });

        var outcome = await AppUpdater.DownloadAndApplyUpdateAsync(
            _latestUpdateResult,
            progress,
            requestImmediateShutdown: () => Dispatcher.BeginInvoke(_onImmediateShutdown),
            _updateCts.Token);

        if (!outcome.Success)
        {
            CheckUpdateBtn.IsEnabled = true;
            DownloadUpdateBtn.IsEnabled = true;
            DownloadUpdateBtn.Content = "重试下载";
            UpdateStatusText.Text = outcome.ErrorMessage ?? "下载失败，请点击 Releases 手动下载。";
        }
        else if (!outcome.RestartingToApply)
        {
            CheckUpdateBtn.IsEnabled = true;
            DownloadUpdateBtn.IsEnabled = false;
            DownloadUpdateBtn.Content = "已下载";
            UpdateStatusText.Text = $"已下载到：{outcome.SavedFilePath}";
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
