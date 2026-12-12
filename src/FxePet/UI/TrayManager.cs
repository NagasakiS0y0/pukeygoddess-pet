using FxePet.Core;
using System.Drawing;
using System.Windows.Forms;

namespace FxePet.UI;

public sealed class TrayManager : IDisposable
{
    private readonly AppSettings _settings;
    private readonly PetController _controller;
    private readonly Action _onSettingsChanged;
    private readonly Action _onOpenSettings;
    private readonly Action _onExit;

    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;

    private readonly ToolStripMenuItem _drinkItem;
    private readonly ToolStripMenuItem _thirstyTestItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _hideItem;
    private readonly ToolStripMenuItem _musicDanceItem;
    private readonly ToolStripMenuItem _thirstyEnableItem;
    private readonly ToolStripMenuItem _clickThroughItem;
    private readonly ToolStripMenuItem _fullscreenHideItem;
    private readonly ToolStripMenuItem _startupItem;

    public TrayManager(
        AppSettings settings,
        PetController controller,
        Action onSettingsChanged,
        Action onOpenSettings,
        Action onExit)
    {
        _settings = settings;
        _controller = controller;
        _onSettingsChanged = onSettingsChanged;
        _onOpenSettings = onOpenSettings;
        _onExit = onExit;

        _menu = new ContextMenuStrip();

        _drinkItem = new ToolStripMenuItem("请她喝一杯", null, (_, _) => _controller.TriggerDrinkTogether());
        _thirstyTestItem = new ToolStripMenuItem("让她现在想喝酒", null, (_, _) => _controller.TriggerThirstyNow());
        var resetDrinkItem = new ToolStripMenuItem("重置今日杯数", null, (_, _) => ResetDrinks());

        _pauseItem = new ToolStripMenuItem("暂停爬行", null, (_, _) => TogglePause());
        _hideItem = new ToolStripMenuItem("隐藏桌宠", null, (_, _) => ToggleHidden());
        var reverseItem = new ToolStripMenuItem("手动调头", null, (_, _) => _controller.ReverseDirection());
        var respawnItem = new ToolStripMenuItem("随机换个位置", null, (_, _) => _controller.RespawnRandom());

        _musicDanceItem = new ToolStripMenuItem("音乐播放联动跳舞", null, (_, _) => ToggleMusicDance());
        _thirstyEnableItem = new ToolStripMenuItem("定时触发想喝酒", null, (_, _) => ToggleThirstyEvent());
        _clickThroughItem = new ToolStripMenuItem("完全鼠标穿透（防误触）", null, (_, _) => ToggleClickThrough());
        _fullscreenHideItem = new ToolStripMenuItem("全屏游戏/视频自动隐藏", null, (_, _) => ToggleFullscreenHide());
        var settingsItem = new ToolStripMenuItem("外观与事件设置...", null, (_, _) => _onOpenSettings());
        _startupItem = new ToolStripMenuItem("开机自动启动", null, (_, _) => ToggleStartup());
        var exitItem = new ToolStripMenuItem("退出", null, (_, _) => _onExit());

        _menu.Items.Add(_drinkItem);
        _menu.Items.Add(_thirstyTestItem);
        _menu.Items.Add(resetDrinkItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_hideItem);
        _menu.Items.Add(reverseItem);
        _menu.Items.Add(respawnItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_musicDanceItem);
        _menu.Items.Add(_thirstyEnableItem);
        _menu.Items.Add(_clickThroughItem);
        _menu.Items.Add(_fullscreenHideItem);
        _menu.Items.Add(settingsItem);
        _menu.Items.Add(_startupItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _menu.Opening += (_, _) => SyncMenuStates();

        _notifyIcon = new NotifyIcon
        {
            Text = "pukeygoddess-pet",
            Icon = LoadTrayIcon(),
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => ToggleHidden();

        SyncMenuStates();
    }

    public void ShowContextMenuAt(int screenX, int screenY)
    {
        SyncMenuStates();
        _menu.Show(new System.Drawing.Point(screenX, screenY));
    }

    public void SyncMenuStates()
    {
        _settings.EnsureDrinkDateCurrent();
        int currentStage = AppSettings.GetDrinkTier(Math.Max(1, _settings.TodayDrinkCount));
        _drinkItem.Text = $"请她喝一杯（今日已饮 {_settings.TodayDrinkCount} 杯 · 当前 {currentStage} 阶段）";

        _pauseItem.Text = _settings.Paused ? "继续爬行" : "暂停爬行";
        _hideItem.Text = _controller.IsManuallyHidden ? "显示桌宠" : "隐藏桌宠";
        _musicDanceItem.Checked = _settings.MusicDanceEnabled;
        _thirstyEnableItem.Checked = _settings.ThirstyEventEnabled;
        _clickThroughItem.Checked = _settings.ClickThrough;
        _fullscreenHideItem.Checked = _settings.HideOnFullscreen;
        _startupItem.Checked = _settings.StartWithWindows;
    }

    private void ResetDrinks()
    {
        _settings.ResetDrinkCount();
        SyncMenuStates();
        _onSettingsChanged();
    }

    private void TogglePause()
    {
        _settings.Paused = !_settings.Paused;
        _settings.Save();
        SyncMenuStates();
        _onSettingsChanged();
    }

    private void ToggleHidden()
    {
        _controller.SetManualHidden(!_controller.IsManuallyHidden);
        SyncMenuStates();
    }

    private void ToggleMusicDance()
    {
        _settings.MusicDanceEnabled = !_settings.MusicDanceEnabled;
        _settings.Save();
        SyncMenuStates();
        _onSettingsChanged();
    }

    private void ToggleThirstyEvent()
    {
        _settings.ThirstyEventEnabled = !_settings.ThirstyEventEnabled;
        _settings.Save();
        if (_settings.ThirstyEventEnabled)
            _controller.ScheduleNextThirsty();
        SyncMenuStates();
        _onSettingsChanged();
    }

    private void ToggleClickThrough()
    {
        _settings.ClickThrough = !_settings.ClickThrough;
        _settings.Save();
        SyncMenuStates();
        _onSettingsChanged();
    }

    private void ToggleFullscreenHide()
    {
        _settings.HideOnFullscreen = !_settings.HideOnFullscreen;
        _settings.Save();
        SyncMenuStates();
        _onSettingsChanged();
    }

    private void ToggleStartup()
    {
        _settings.ApplyStartupSetting(!_settings.StartWithWindows);
        _settings.Save();
        SyncMenuStates();
        _onSettingsChanged();
    }

    private static Icon LoadTrayIcon()
    {
        try
        {
            var streamInfo = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute));
            if (streamInfo != null)
            {
                return new Icon(streamInfo.Stream);
            }
        }
        catch
        {
            // Fall back to system icon
        }
        return SystemIcons.Application;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
    }
}
