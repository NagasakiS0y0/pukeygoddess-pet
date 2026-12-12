using FxePet.Core;
using FxePet.Native;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace FxePet.UI;

public partial class PetWindow : Window
{
    private readonly PetController _controller;
    private readonly AppSettings _settings;
    private readonly Action<int, int> _showContextMenu;

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastTickSec;
    private IntPtr _hwnd;

    // Click vs Drag disambiguation (so tapping in Thirsty state drinks together cleanly)
    private bool _mouseDown;
    private bool _dragStarted;
    private int _mouseDownX;
    private int _mouseDownY;

    private int _lastWinX = int.MinValue;
    private int _lastWinY = int.MinValue;
    private int _lastWinSize = -1;

    public PetWindow(
        PetController controller,
        ClipLibrary clipLibrary,
        AppSettings settings,
        Action<int, int> showContextMenu)
    {
        InitializeComponent();
        _controller = controller;
        _settings = settings;
        _showContextMenu = showContextMenu;

        CanvasHost.SetClipLibrary(clipLibrary);

        SourceInitialized += OnSourceInitialized;
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseLeftButtonUp;
        LostMouseCapture += OnLostMouseCapture;
        MouseRightButtonUp += OnMouseRightButtonUp;

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _timer.Tick += OnFrameTick;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyWindowStyles();

        _lastTickSec = _clock.Elapsed.TotalSeconds;
        _timer.Start();
    }

    public void ApplyWindowStyles()
    {
        if (_hwnd == IntPtr.Zero) return;

        long exStyle = Win32Api.GetWindowLongPtr(_hwnd, Win32Api.GWL_EXSTYLE).ToInt64();
        exStyle |= Win32Api.WS_EX_TOOLWINDOW | Win32Api.WS_EX_NOACTIVATE;

        if (_settings.ClickThrough)
            exStyle |= Win32Api.WS_EX_TRANSPARENT;
        else
            exStyle &= ~Win32Api.WS_EX_TRANSPARENT;

        Win32Api.SetWindowLongPtr(_hwnd, Win32Api.GWL_EXSTYLE, new IntPtr(exStyle));
        Win32Api.SetWindowPos(
            _hwnd,
            Win32Api.HWND_TOPMOST,
            0, 0, 0, 0,
            Win32Api.SWP_NOMOVE | Win32Api.SWP_NOSIZE | Win32Api.SWP_NOACTIVATE | Win32Api.SWP_FRAMECHANGED);
    }

    private void OnFrameTick(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = now - _lastTickSec;
        _lastTickSec = now;

        var snapshot = _controller.Tick(dt);

        if (!snapshot.Visible)
        {
            if (Visibility == Visibility.Visible)
                Visibility = Visibility.Hidden;
            return;
        }

        if (Visibility != Visibility.Visible)
        {
            Visibility = Visibility.Visible;
            ApplyWindowStyles();
        }

        // Show inviting hand cursor when waiting to drink together!
        var desiredCursor = snapshot.State == PetState.Thirsty ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
        if (Cursor != desiredCursor)
            Cursor = desiredCursor;

        // Size square host window large enough for both 360° crawling rotation AND wide/tall event clips
        double neededPx = snapshot.ActiveClipId != null
            ? Math.Max(snapshot.RenderWidth * 1.30, snapshot.RenderHeight * 2.55)
            : Math.Max(snapshot.RenderWidth, snapshot.RenderHeight) * 2.80;

        int winSizePx = (int)Math.Ceiling(neededPx);
        if (winSizePx % 2 != 0) winSizePx++;

        int winX = (int)Math.Round(snapshot.AnchorX - winSizePx * 0.5);
        int winY = (int)Math.Round(snapshot.AnchorY - winSizePx * 0.5);

        if (_hwnd != IntPtr.Zero &&
            (winX != _lastWinX || winY != _lastWinY || winSizePx != _lastWinSize))
        {
            _lastWinX = winX;
            _lastWinY = winY;
            _lastWinSize = winSizePx;

            Win32Api.SetWindowPos(
                _hwnd,
                Win32Api.HWND_TOPMOST,
                winX,
                winY,
                winSizePx,
                winSizePx,
                Win32Api.SWP_NOACTIVATE);
        }

        CanvasHost.UpdateSnapshot(snapshot);
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_settings.ClickThrough || _controller.State == PetState.Closing) return;

        if (Win32Api.GetCursorPos(out var pt))
        {
            _mouseDown = true;
            _dragStarted = false;
            _mouseDownX = pt.X;
            _mouseDownY = pt.Y;
            CaptureMouse();
            e.Handled = true;
        }
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_mouseDown) return;

        if (Win32Api.GetCursorPos(out var pt))
        {
            if (!_dragStarted)
            {
                int dx = pt.X - _mouseDownX;
                int dy = pt.Y - _mouseDownY;
                if (dx * dx + dy * dy >= 36) // >= 6px movement begins dragging
                {
                    _dragStarted = true;
                    _controller.BeginDrag(pt.X, pt.Y);
                }
            }

            if (_dragStarted)
            {
                _controller.UpdateDrag(pt.X, pt.Y, 0.016);
            }
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        CompleteMouseInteraction(allowClick: true);
        e.Handled = true;
    }

    private void OnLostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        CompleteMouseInteraction(allowClick: false);
    }

    private void CompleteMouseInteraction(bool allowClick)
    {
        if (!_mouseDown) return;
        bool wasDragging = _dragStarted;
        _mouseDown = false;
        _dragStarted = false;

        if (IsMouseCaptured)
            ReleaseMouseCapture();

        if (wasDragging)
        {
            if (Win32Api.GetCursorPos(out var pt))
            {
                _controller.EndDrag(pt.X, pt.Y);
            }
        }
        else if (allowClick)
        {
            _controller.HandleSingleClick();
        }
    }

    private void OnMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_settings.ClickThrough) return;

        if (Win32Api.GetCursorPos(out var pt))
        {
            _showContextMenu(pt.X, pt.Y);
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
