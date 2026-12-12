using FxePet.Core;
using System.Windows;

namespace FxePet.UI;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _onSettingsChanged;
    private readonly Action _onThirstyIntervalChanged;
    private bool _initializing = true;

    public SettingsWindow(
        AppSettings settings,
        Action onSettingsChanged,
        Action onThirstyIntervalChanged)
    {
        InitializeComponent();
        _settings = settings;
        _onSettingsChanged = onSettingsChanged;
        _onThirstyIntervalChanged = onThirstyIntervalChanged;
        SyncControlsFromSettings();
    }

    public void SyncControlsFromSettings()
    {
        _initializing = true;
        _settings.EnsureDrinkDateCurrent();

        HeightSlider.Value = _settings.PetHeightPx;
        HeightValueText.Text = $"{(int)_settings.PetHeightPx} px";

        SpeedSlider.Value = _settings.CrawlSpeedPxPerSec;
        SpeedValueText.Text = $"{(int)_settings.CrawlSpeedPxPerSec} px/s";

        double minM = Math.Clamp(Math.Round(_settings.ThirstyMinMinutes), 1, 15);
        ThirstySlider.Value = minM;
        ThirstyIntervalText.Text = $"{_settings.ThirstyMinMinutes:0.#} ~ {_settings.ThirstyMaxMinutes:0.#} 分钟";

        int currentStage = AppSettings.GetDrinkTier(Math.Max(1, _settings.TodayDrinkCount));
        DrinkCountText.Text = $"今日已共饮：{_settings.TodayDrinkCount} 杯（当前 {currentStage} 阶段）";

        MusicDanceCheck.IsChecked = _settings.MusicDanceEnabled;
        ThirstyEventCheck.IsChecked = _settings.ThirstyEventEnabled;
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

    private void OnOptionToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;

        bool prevThirsty = _settings.ThirstyEventEnabled;

        _settings.MusicDanceEnabled = MusicDanceCheck.IsChecked == true;
        _settings.ThirstyEventEnabled = ThirstyEventCheck.IsChecked == true;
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
        _settings.CrawlSpeedPxPerSec = 135.0;
        _settings.ThirstyMinMinutes = 3.0;
        _settings.ThirstyMaxMinutes = 6.0;
        _settings.MusicDanceEnabled = true;
        _settings.ThirstyEventEnabled = true;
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
