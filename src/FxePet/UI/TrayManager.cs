using FxePet.Core;
using FxePet.Native;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;

namespace FxePet.UI;

/// <summary>
/// Pure Win32 Shell_NotifyIcon tray host paired with a dark-charcoal &amp; sakura-pink WPF ContextMenu
/// (zero WinForms / System.Drawing dependency).
/// </summary>
public sealed class TrayManager : IDisposable
{
    private const uint TrayIconId = 1;
    private const int WmTrayIcon = Win32Api.WM_APP + 1;
    private const int WmActivate = 0x0006;
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsVisible = 0x10000000;

    private readonly AppSettings _settings;
    private readonly PetController _controller;
    private readonly Action _onSettingsChanged;
    private readonly Action _onOpenSettings;
    private readonly Action _onExit;

    private readonly HwndSource _trayHwndSource;
    private readonly uint _taskbarCreatedMsg;
    private IntPtr _hIcon;
    private IntPtr _popupHwnd;
    private bool _ownsIcon;
    private bool _trayAdded;

    private readonly ContextMenu _menu;
    private readonly MenuItem _drinkItem;
    private readonly MenuItem _pauseItem;
    private readonly MenuItem _hideItem;
    private readonly MenuItem _clickThroughItem;

    private static readonly string MenuResourcesXaml = """
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
            <Style TargetType="ContextMenu">
                <Setter Property="Background" Value="#1D1D26" />
                <Setter Property="BorderBrush" Value="#3A3A4C" />
                <Setter Property="BorderThickness" Value="1" />
                <Setter Property="Foreground" Value="#ECECF2" />
                <Setter Property="FontFamily" Value="Microsoft YaHei UI, Segoe UI" />
                <Setter Property="FontSize" Value="12.5" />
                <Setter Property="HasDropShadow" Value="True" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ContextMenu">
                            <Border Background="{TemplateBinding Background}"
                                    BorderBrush="{TemplateBinding BorderBrush}"
                                    BorderThickness="{TemplateBinding BorderThickness}"
                                    CornerRadius="8"
                                    Padding="4,5"
                                    SnapsToDevicePixels="True">
                                <StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Cycle" />
                            </Border>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style TargetType="MenuItem">
                <Setter Property="Foreground" Value="#ECECF2" />
                <Setter Property="Background" Value="Transparent" />
                <Setter Property="FontFamily" Value="Microsoft YaHei UI, Segoe UI" />
                <Setter Property="FontSize" Value="12.5" />
                <Setter Property="Cursor" Value="Hand" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="MenuItem">
                            <Border x:Name="Bd"
                                    Background="{TemplateBinding Background}"
                                    BorderBrush="Transparent"
                                    BorderThickness="1"
                                    CornerRadius="5"
                                    Padding="8,5.5,14,5.5"
                                    Margin="1,1"
                                    SnapsToDevicePixels="True">
                                <Grid>
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="18" />
                                        <ColumnDefinition Width="*" />
                                    </Grid.ColumnDefinitions>
                                    <Path x:Name="CheckMark"
                                          Grid.Column="0"
                                          Data="M 1.5,5.5 L 4.5,8.5 L 10.5,2"
                                          Stroke="#F7A8BE"
                                          StrokeThickness="1.8"
                                          StrokeStartLineCap="Round"
                                          StrokeEndLineCap="Round"
                                          StrokeLineJoin="Round"
                                          Width="12" Height="11"
                                          HorizontalAlignment="Left"
                                          VerticalAlignment="Center"
                                          Visibility="Collapsed" />
                                    <ContentPresenter Grid.Column="1"
                                                      ContentSource="Header"
                                                      VerticalAlignment="Center"
                                                      RecognizesAccessKey="True" />
                                </Grid>
                            </Border>
                            <ControlTemplate.Triggers>
                                <Trigger Property="IsChecked" Value="True">
                                    <Setter TargetName="CheckMark" Property="Visibility" Value="Visible" />
                                </Trigger>
                                <Trigger Property="IsHighlighted" Value="True">
                                    <Setter TargetName="Bd" Property="Background" Value="#312431" />
                                    <Setter TargetName="Bd" Property="BorderBrush" Value="#694053" />
                                    <Setter Property="Foreground" Value="#FFFFFF" />
                                </Trigger>
                                <Trigger Property="IsEnabled" Value="False">
                                    <Setter Property="Opacity" Value="0.45" />
                                </Trigger>
                            </ControlTemplate.Triggers>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>

            <Style TargetType="Separator">
                <Setter Property="Height" Value="1" />
                <Setter Property="Margin" Value="8,4,8,4" />
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="Separator">
                            <Border Height="1" Background="#323242" />
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>
        </ResourceDictionary>
        """;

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

        var menuRes = (ResourceDictionary)XamlReader.Parse(MenuResourcesXaml);
        _menu = new ContextMenu
        {
            Resources = menuRes,
            Placement = PlacementMode.MousePoint,
            StaysOpen = false
        };

        _drinkItem = CreateMenuItem("请她喝一杯", () => _controller.TriggerDrinkTogether());
        var thirstyNowItem = CreateMenuItem("让她现在想喝酒", () => _controller.TriggerThirstyNow());

        _pauseItem = CreateMenuItem("暂停爬行", TogglePause);
        _hideItem = CreateMenuItem("隐藏桌宠", ToggleHidden);
        var reverseItem = CreateMenuItem("手动调头", () => _controller.ReverseDirection());
        var respawnItem = CreateMenuItem("随机换个位置", () => _controller.RespawnRandom());
        _clickThroughItem = CreateMenuItem("完全鼠标穿透（防误触）", ToggleClickThrough);
        _clickThroughItem.IsCheckable = true;

        var settingsItem = CreateMenuItem("设置...", () => _onOpenSettings());
        var exitItem = CreateMenuItem("退出", () => _onExit());

        _menu.Items.Add(_drinkItem);
        _menu.Items.Add(thirstyNowItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_hideItem);
        _menu.Items.Add(reverseItem);
        _menu.Items.Add(respawnItem);
        _menu.Items.Add(_clickThroughItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(settingsItem);
        _menu.Items.Add(exitItem);

        _menu.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(_menu) is HwndSource popupSrc && popupSrc.Handle != IntPtr.Zero)
            {
                _popupHwnd = popupSrc.Handle;
                Win32Api.EnableRoundedCorners(popupSrc.Handle);
            }
        };
        _menu.Closed += (_, _) => _popupHwnd = IntPtr.Zero;

        // Off-screen 1x1 WS_EX_TOOLWINDOW host: invisible to taskbar/Alt+Tab, yet can hold real
        // Win32 foreground activation so WPF ContextMenu stays open and dismisses cleanly on outside clicks.
        var hwParams = new HwndSourceParameters("FxePetTrayHost")
        {
            PositionX = -32000,
            PositionY = -32000,
            Width = 1,
            Height = 1,
            WindowStyle = WsPopup | WsVisible,
            ExtendedWindowStyle = (int)Win32Api.WS_EX_TOOLWINDOW
        };
        _trayHwndSource = new HwndSource(hwParams);
        _trayHwndSource.AddHook(TrayWndProc);
        _taskbarCreatedMsg = Win32Api.RegisterWindowMessage("TaskbarCreated");

        (_hIcon, _ownsIcon) = LoadTrayIconHandle();
        AddTrayIcon();
        SyncMenuStates();
    }

    private static MenuItem CreateMenuItem(string header, Action onClick)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => onClick();
        return item;
    }

    private void AddTrayIcon()
    {
        var data = new Win32Api.NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<Win32Api.NOTIFYICONDATAW>(),
            hWnd = _trayHwndSource.Handle,
            uID = TrayIconId,
            uFlags = Win32Api.NIF_MESSAGE | Win32Api.NIF_ICON | Win32Api.NIF_TIP,
            uCallbackMessage = WmTrayIcon,
            hIcon = _hIcon,
            szTip = "pukeygoddess-pet"
        };
        _trayAdded = Win32Api.Shell_NotifyIcon(Win32Api.NIM_ADD, ref data);
    }

    private void RemoveTrayIcon()
    {
        if (!_trayAdded) return;
        var data = new Win32Api.NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<Win32Api.NOTIFYICONDATAW>(),
            hWnd = _trayHwndSource.Handle,
            uID = TrayIconId
        };
        Win32Api.Shell_NotifyIcon(Win32Api.NIM_DELETE, ref data);
        _trayAdded = false;
    }

    private IntPtr TrayWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmTrayIcon)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == Win32Api.WM_LBUTTONDBLCLK)
            {
                ToggleHidden();
                handled = true;
            }
            else if (mouseMsg == Win32Api.WM_RBUTTONUP)
            {
                QueueShowContextMenu();
                handled = true;
            }
        }
        else if (msg == WmActivate)
        {
            int state = (int)(wParam.ToInt64() & 0xFFFF);
            if (state == 0 && _menu.IsOpen && lParam != _popupHwnd)
            {
                _menu.IsOpen = false;
            }
        }
        else if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            AddTrayIcon();
        }
        return IntPtr.Zero;
    }

    public void ShowContextMenuAt(int screenX, int screenY)
    {
        QueueShowContextMenu();
    }

    private void QueueShowContextMenu()
    {
        var disp = Application.Current?.Dispatcher;
        if (disp != null)
        {
            disp.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, ShowContextMenuAtCursor);
        }
        else
        {
            ShowContextMenuAtCursor();
        }
    }

    private void ShowContextMenuAtCursor()
    {
        SyncMenuStates();
        if (_menu.IsOpen)
        {
            _menu.IsOpen = false;
        }
        Win32Api.SetForegroundWindow(_trayHwndSource.Handle);
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
    }

    public void SyncMenuStates()
    {
        _settings.EnsureDrinkDateCurrent();
        int currentStage = _settings.GetDrinkTier(Math.Max(1, _settings.TodayDrinkCount));
        _drinkItem.Header = $"请她喝一杯（今日已饮 {_settings.TodayDrinkCount} 杯 · 当前 {currentStage} 阶段）";

        _pauseItem.Header = _settings.Paused ? "继续爬行" : "暂停爬行";
        _hideItem.Header = _controller.IsManuallyHidden ? "显示桌宠" : "隐藏桌宠";
        _clickThroughItem.IsChecked = _settings.ClickThrough;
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

    private void ToggleClickThrough()
    {
        _settings.ClickThrough = !_settings.ClickThrough;
        _settings.Save();
        SyncMenuStates();
        _onSettingsChanged();
    }

    private static (IntPtr HIcon, bool OwnsHandle) LoadTrayIconHandle()
    {
        try
        {
            var streamInfo = Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute));
            if (streamInfo != null)
            {
                using var ms = new MemoryStream();
                streamInfo.Stream.CopyTo(ms);
                byte[] data = ms.ToArray();

                if (data.Length >= 22 && BitConverter.ToUInt16(data, 2) == 1)
                {
                    int count = BitConverter.ToUInt16(data, 4);
                    int targetCx = Math.Max(16, Win32Api.GetSystemMetrics(Win32Api.SM_CXSMICON));
                    int targetCy = Math.Max(16, Win32Api.GetSystemMetrics(Win32Api.SM_CYSMICON));

                    int bestOffset = -1;
                    int bestSize = 0;
                    int bestScore = int.MaxValue;

                    for (int i = 0; i < count; i++)
                    {
                        int entryPos = 6 + i * 16;
                        if (entryPos + 16 > data.Length) break;

                        int w = data[entryPos] == 0 ? 256 : data[entryPos];
                        int bytesInRes = BitConverter.ToInt32(data, entryPos + 8);
                        int imgOffset = BitConverter.ToInt32(data, entryPos + 12);
                        if (bytesInRes <= 0 || imgOffset < 0 || imgOffset + bytesInRes > data.Length)
                            continue;

                        // Prefer smallest icon >= targetCx, otherwise largest available
                        int score = w >= targetCx ? (w - targetCx) : (1000 + targetCx - w);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestOffset = imgOffset;
                            bestSize = bytesInRes;
                        }
                    }

                    if (bestOffset >= 0 && bestSize > 0)
                    {
                        byte[] frame = new byte[bestSize];
                        Buffer.BlockCopy(data, bestOffset, frame, 0, bestSize);
                        IntPtr hIcon = Win32Api.CreateIconFromResourceEx(
                            frame, (uint)frame.Length, fIcon: true, 0x00030000, targetCx, targetCy, 0);
                        if (hIcon != IntPtr.Zero)
                        {
                            return (hIcon, true);
                        }
                    }
                }
            }
        }
        catch
        {
            // Fall back to standard application icon
        }

        return (Win32Api.LoadIcon(IntPtr.Zero, new IntPtr(32512)), false);
    }

    public void Dispose()
    {
        _menu.IsOpen = false;
        RemoveTrayIcon();
        _trayHwndSource.RemoveHook(TrayWndProc);
        _trayHwndSource.Dispose();
        if (_ownsIcon && _hIcon != IntPtr.Zero)
        {
            Win32Api.DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }
    }
}
