using FxePet.Core;
using FxePet.Native;
using System.Windows;
using System.Windows.Threading;

namespace FxePet.UI;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Func<BeatSnapshot> _getBeatSnapshot;
    private readonly Action _onSettingsChanged;
    private readonly Action _onThirstyIntervalChanged;
    private readonly DispatcherTimer _bpmRefreshTimer;
    private bool _initializing = true;

    public SettingsWindow(
        AppSettings settings,
        Func<BeatSnapshot> getBeatSnapshot,
        Action onSettingsChanged,
        Action onThirstyIntervalChanged)
    {
        InitializeComponent();
        _settings = settings;
        _getBeatSnapshot = getBeatSnapshot;
        _onSettingsChanged = onSettingsChanged;
        _onThirstyIntervalChanged = onThirstyIntervalChanged;
        SyncControlsFromSettings();

        _bpmRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _bpmRefreshTimer.Tick += (_, _) => UpdateLiveBpmText();
        _bpmRefreshTimer.Start();
        Closed += (_, _) => _bpmRefreshTimer.Stop();
        UpdateLiveBpmText();
    }

    private void UpdateLiveBpmText()
    {
        if (!_settings.MusicDanceEnabled)
        {
            LiveBpmText.Text = "音乐律动已关闭";
            return;
        }

        var snap = _getBeatSnapshot();
        if (!snap.IsAudioActive)
        {
            LiveBpmText.Text = "等待音乐播放...";
        }
        else if (snap.IsBeatLocked)
        {
            string bpmStr = Math.Abs(snap.RawBpm - snap.EffectiveBpm) > 1.0
                ? $"{snap.RawBpm:0} BPM → {snap.EffectiveBpm:0} BPM（已锁拍）"
                : $"{snap.RawBpm:0} BPM（已锁拍）";
            LiveBpmText.Text = bpmStr;
        }
        else
        {
            LiveBpmText.Text = $"分析节拍中... ({snap.Confidence:P0})";
        }
    }

    private static string FormatCropLabel(double pct) => $"{(int)Math.Round(pct)}%";

    public void SyncControlsFromSettings()
    {
        _initializing = true;
        _settings.EnsureDrinkDateCurrent();

        HeightSlider.Value = _settings.PetHeightPx;
        HeightValueText.Text = $"{(int)_settings.PetHeightPx} px";

        CropSlider.Value = _settings.CrawlBottomCropPercent;
        CropValueText.Text = FormatCropLabel(_settings.CrawlBottomCropPercent);

        SpeedSlider.Value = _settings.CrawlSpeedPxPerSec;
        SpeedSlider.IsEnabled = !_settings.RandomCrawlSpeedEnabled;
        SpeedValueText.Text = _settings.RandomCrawlSpeedEnabled ? "随机" : $"{(int)_settings.CrawlSpeedPxPerSec} px/s";
        RandomSpeedCheck.IsChecked = _settings.RandomCrawlSpeedEnabled;

        CrawlNormalRadio.IsChecked = !_settings.WriggleCrawlEnabled;
        CrawlWriggleRadio.IsChecked = _settings.WriggleCrawlEnabled;

        WriggleAmpSlider.Value = _settings.WriggleAmplitudePercent;
        WriggleAmpValueText.Text = $"{(int)Math.Round(_settings.WriggleAmplitudePercent)}%";
        WriggleFreqSlider.Value = _settings.WriggleFrequencyHz;
        WriggleFreqValueText.Text = $"{_settings.WriggleFrequencyHz:0.0} 次/秒";
        WriggleAmpPanel.Visibility = _settings.WriggleCrawlEnabled ? Visibility.Visible : Visibility.Collapsed;

        BoundaryAllRadio.IsChecked = _settings.BoundaryMode == CrawlBoundaryMode.AllWindowsOuterEmpty;
        BoundaryFocusRadio.IsChecked = _settings.BoundaryMode == CrawlBoundaryMode.ForegroundWindowAndScreen;
        CornerTuckCheck.IsChecked = _settings.CornerTuckEnabled;

        double minM = Math.Clamp(Math.Round(_settings.ThirstyMinMinutes), 1, 15);
        ThirstySlider.Value = minM;
        ThirstyIntervalText.Text = $"{_settings.ThirstyMinMinutes:0.#} ~ {_settings.ThirstyMaxMinutes:0.#} 分钟";

        int currentStage = AppSettings.GetDrinkTier(Math.Max(1, _settings.TodayDrinkCount));
        DrinkCountText.Text = $"今日已共饮：{_settings.TodayDrinkCount} 杯（当前 {currentStage} 阶段）";

        MusicDanceCheck.IsChecked = _settings.MusicDanceEnabled;
        BpmSyncCheck.IsChecked = _settings.BpmSyncEnabled;
        ThirstyEventCheck.IsChecked = _settings.ThirstyEventEnabled;
        AlwaysHappyDrinkCheck.IsChecked = _settings.AlwaysHappyDrink;
        ClickThroughCheck.IsChecked = _settings.ClickThrough;
        RandomTurnCheck.IsChecked = _settings.RandomTurnaround;
        ShakeDropCheck.IsChecked = _settings.ShakeDropEnabled;
        HideFullscreenCheck.IsChecked = _settings.HideOnFullscreen;
        StartupCheck.IsChecked = _settings.StartWithWindows;
        _initializing = false;
    }

    private void OnHeightChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        _settings.PetHeightPx = HeightSlider.Value;
        HeightValueText.Text = $"{(int)_settings.PetHeightPx} px";
        _settings.Save();
        _onSettingsChanged();
    }

    private void OnCropChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        _settings.CrawlBottomCropPercent = CropSlider.Value;
        CropValueText.Text = FormatCropLabel(_settings.CrawlBottomCropPercent);
        _settings.Save();
        _onSettingsChanged();
    }

    private void OnSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        _settings.CrawlSpeedPxPerSec = SpeedSlider.Value;
        SpeedValueText.Text = $"{(int)_settings.CrawlSpeedPxPerSec} px/s";
        _settings.Save();
        _onSettingsChanged();
    }

    private void OnThirstyIntervalChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        double minM = ThirstySlider.Value;
        double maxM = Math.Round(minM * 1.8, 1);
        _settings.ThirstyMinMinutes = minM;
        _settings.ThirstyMaxMinutes = maxM;
        ThirstyIntervalText.Text = $"{minM:0.#} ~ {maxM:0.#} 分钟";
        _settings.Save();
        _onThirstyIntervalChanged();
        _onSettingsChanged();
    }

    private void OnResetDrinksClick(object sender, RoutedEventArgs e)
    {
        _settings.ResetDrinkCount();
        SyncControlsFromSettings();
        _onSettingsChanged();
    }

    private void OnWriggleAmpChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        _settings.WriggleAmplitudePercent = WriggleAmpSlider.Value;
        WriggleAmpValueText.Text = $"{(int)Math.Round(_settings.WriggleAmplitudePercent)}%";
        _settings.Save();
        _onSettingsChanged();
    }

    private void OnWriggleFreqChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        _settings.WriggleFrequencyHz = Math.Round(WriggleFreqSlider.Value, 1);
        WriggleFreqValueText.Text = $"{_settings.WriggleFrequencyHz:0.0} 次/秒";
        _settings.Save();
        _onSettingsChanged();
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
        SpeedValueText.Text = _settings.RandomCrawlSpeedEnabled ? "随机" : $"{(int)_settings.CrawlSpeedPxPerSec} px/s";
        _settings.CornerTuckEnabled = CornerTuckCheck.IsChecked == true;
        _settings.MusicDanceEnabled = MusicDanceCheck.IsChecked == true;
        _settings.BpmSyncEnabled = BpmSyncCheck.IsChecked == true;
        _settings.ThirstyEventEnabled = ThirstyEventCheck.IsChecked == true;
        _settings.AlwaysHappyDrink = AlwaysHappyDrinkCheck.IsChecked == true;
        _settings.ClickThrough = ClickThroughCheck.IsChecked == true;
        _settings.RandomTurnaround = RandomTurnCheck.IsChecked == true;
        _settings.ShakeDropEnabled = ShakeDropCheck.IsChecked == true;
        _settings.HideOnFullscreen = HideFullscreenCheck.IsChecked == true;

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
        _settings.PetHeightPx = 72.0;
        _settings.CrawlBottomCropPercent = 0.0;
        _settings.CrawlSpeedPxPerSec = 135.0;
        _settings.RandomCrawlSpeedEnabled = false;
        _settings.WriggleCrawlEnabled = false;
        _settings.WriggleAmplitudePercent = 50.0;
        _settings.WriggleFrequencyHz = 2.0;
        _settings.CornerTuckEnabled = true;
        _settings.BoundaryMode = CrawlBoundaryMode.AllWindowsOuterEmpty;
        _settings.ThirstyMinMinutes = 3.0;
        _settings.ThirstyMaxMinutes = 6.0;
        _settings.MusicDanceEnabled = true;
        _settings.BpmSyncEnabled = true;
        _settings.ThirstyEventEnabled = true;
        _settings.AlwaysHappyDrink = false;
        _settings.ClickThrough = false;
        _settings.RandomTurnaround = true;
        _settings.ShakeDropEnabled = true;
        _settings.HideOnFullscreen = true;
        _settings.Save();

        SyncControlsFromSettings();
        _onThirstyIntervalChanged();
        _onSettingsChanged();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
