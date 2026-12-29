using FxePet.Geometry;
using FxePet.Native;
using System.Diagnostics;

namespace FxePet.Core;

public enum PetState
{
    Startup,
    Crawling,
    Falling,
    Dizzy,
    Dragging,
    MusicDancing,
    Thirsty,
    DrinkingToast,
    DrinkingResult,
    Closing
}

public readonly record struct ConvexCornerMask(
    double VertexX,
    double VertexY,
    double SolidDirX,
    double SolidDirY);

public sealed class PetRenderSnapshot
{
    public double AnchorX { get; init; }
    public double AnchorY { get; init; }
    public PixelRect ActiveWorkArea { get; init; }
    public double RenderWidth { get; init; }
    public double RenderHeight { get; init; }
    public double BottomCropRatio { get; init; }
    public double Brightness { get; init; } = 1.0;
    public double Opacity { get; init; } = 1.0;
    public double RotationDeg { get; init; }
    public bool FlipHorizontal { get; init; }
    public double SquashX { get; init; } = 1.0;
    public double SquashY { get; init; } = 1.0;
    public ConvexCornerMask? CornerMask { get; init; }
    public string? ActiveClipId { get; init; }
    public int FrameIndex { get; init; }
    public PetState State { get; init; }
    public double DizzyIntensity { get; init; }
    public double DizzyPhaseRad { get; init; }
    public bool Visible { get; init; }
}

public sealed class PetController
{
    public const double CrawlSpriteAspectRatio = 496.0 / 374.0;
    public const double EventStandingHeightMultiplier = 1.65;
    public const double DragPivotHeightRatio = 0.82;

    private readonly DesktopWindowScanner _scanner;
    private readonly AudioSessionFilter _audioSessionFilter;
    private readonly BeatSyncEngine _beatSyncEngine;
    private readonly ClipLibrary _clipLibrary;
    private readonly WindowMotionTracker _motionTracker = new();
    private readonly AppSettings _settings;
    private readonly Random _rng = new();

    // Background desktop/audio polling snapshots (keeps WPF UI thread 100% non-blocking!)
    private readonly CancellationTokenSource _bgCts = new();
    private readonly Thread _bgScanThread;
    private readonly object _bgSync = new();
    private volatile MonitorInfo _bgMonitor;
    private volatile bool _bgMultiMonitor;
    private volatile bool _bgForegroundOnly;
    private volatile bool _bgHideFullscreen;
    private volatile bool _bgMusicEnabled;
    private volatile bool _bgWhitelistEnabled;
    private volatile string[] _bgWhitelistCopy = Array.Empty<string>();

    private List<TrackedWindow>? _pendingWindows;
    private List<PixelRect>? _pendingWorkAreas;
    private bool _pendingFullscreenHidden;
    private bool _hasPendingDesktopSnapshot;
    private double _primaryDpiScale = 1.0;
    private double _targetDpiRatio = 1.0;
    private double _visualDpiRatio = 1.0;

    private AudioFilterStatus _latestAudioStatus;

    private MonitorInfo _activeMonitor;
    private DesktopContourResult _contour;
    private List<PixelRect>? _lastContourWorkAreas;
    private List<TrackedWindow>? _lastContourWindows;
    private double _lastContourGapThreshold = -1.0;

    // Crawling state
    private BoundaryLoop? _currentLoop;
    private BoundarySegment? _currentSegment;
    private double _loopDistance;
    private int _direction = 1; // +1 = forward along loop (original left-facing on Floor), -1 = backward (flipped)
    private IntPtr _attachedHwnd = IntPtr.Zero;
    private EdgeKind _attachedEdgeKind = EdgeKind.Floor;

    // World anchor (logical point on boundary loop in physical screen pixels)
    private double _anchorX;
    private double _anchorY;

    // Visual render anchor (equals logical anchor except when tucked inside a protruding convex corner)
    private double _renderAnchorX;
    private double _renderAnchorY;
    private ConvexCornerMask? _activeCornerMask;

    // Wriggle (inchworm) crawl phase & random speed state
    private double _wrigglePhaseRad;
    private double _currentRandomSpeed = 135.0;
    private double _targetRandomSpeed = 135.0;
    private double _nextRandomSpeedSec;

    // Visual transforms
    private double _visualRotationDeg;
    private double _targetRotationDeg;
    private double _squashX = 1.0;
    private double _squashY = 1.0;

    // Animation timing
    private double _elapsedSec;
    private double _animAccumSec;
    private int _crawlFrameIndex;
    private double _nextRandomTurnSec;

    // Event clip playback
    private string? _activeClipId;
    private int _clipFrameIndex;
    private double _clipFrameAccumSec;
    private bool _clipLoops;
    private double _clipEndHoldSec;
    private double _clipEndHoldAccumSec;
    private bool _clipHoldingEnd;

    // Music dancing state
    private bool _isMusicPlaying;
    private double _nextMusicClipSwitchSec;
    private double _lastCacheEvictSec;
    private string? _activeAudioSourceName;

    // Thirsty & drinking state
    private double _nextThirstySec;
    private double _thirstyStartSec;
    private const double ThirstyTimeoutSec = 55.0;
    private int _currentDrinkTier = 1;
    private bool _pendingThirstyOnFloor;

    // Shutdown callback
    private Action? _onShutdownFinished;

    // Falling & Dizzy physics
    private const double FallGravity = 2400.0;
    private static readonly double[] FloorBounceRestitution = { 0.64, 0.52, 0.38, 0.25 };
    private double _velX;
    private double _velY;
    private double _angularVelDeg;
    private int _floorBounceCount;
    private double _dizzyTimerSec;
    private double _dizzyImpactScale = 1.0;
    private const double DizzyDurationSec = 1.65;
    private bool _landingAttachedToFloor;
    private double _fallIgnoreWindowFloorsUntilSec;
    private IntPtr _fallIgnoreHwnd = IntPtr.Zero;

    // Dragging & throw inertia tracking (real monotonic clock so release velocity matches cursor 1:1)
    private readonly Stopwatch _dragClock = Stopwatch.StartNew();
    private readonly List<(double TimeSec, double X, double Y)> _dragSamples = new(32);
    private double _dragPrevTickX;
    private double _dragSmoothVelX;
    private double _dragAngularVelDeg;
    private bool _magnetPulling;
    private double _dragTargetX;
    private double _dragTargetY;

    // Fullscreen & visibility
    private bool _manualHidden;
    private bool _fullscreenHidden;

    public event Action? StateChanged;

    public PetState State { get; private set; } = PetState.Crawling;
    public bool IsManuallyHidden => _manualHidden;
    public bool IsMusicDetected => _isMusicPlaying;
    public BeatSnapshot LatestBeatSnapshot { get; private set; }
    public string? ActiveAudioSourceName => _activeAudioSourceName;

    public double CrawlHeight => _settings.PetHeightPx * _visualDpiRatio;
    public double VisibleCrawlHeight => CrawlHeight * (1.0 - _settings.CrawlBottomCropPercent / 100.0);
    public double CrawlWidth => CrawlHeight * CrawlSpriteAspectRatio;
    public double EventStandingHeight => CrawlHeight * EventStandingHeightMultiplier;

    public PetController(
        DesktopWindowScanner scanner,
        AudioSessionFilter audioSessionFilter,
        BeatSyncEngine beatSyncEngine,
        ClipLibrary clipLibrary,
        AppSettings settings)
    {
        _scanner = scanner;
        _audioSessionFilter = audioSessionFilter;
        _beatSyncEngine = beatSyncEngine;
        _clipLibrary = clipLibrary;
        _settings = settings;
        _activeMonitor = _scanner.GetPrimaryMonitor();
        _bgMonitor = _activeMonitor;
        _primaryDpiScale = Math.Max(0.5, _scanner.GetPrimaryDpiScale());
        _targetDpiRatio = 1.0;
        _visualDpiRatio = 1.0;
        SyncBackgroundConfig();
        _contour = ScanCurrentMonitorSync();

        SpawnAtRandomFloorEdge();
        ScheduleNextRandomTurn();
        ScheduleNextRandomSpeed(immediate: true);
        ScheduleNextThirsty();

        _bgScanThread = new Thread(BackgroundPollLoop)
        {
            IsBackground = true,
            Name = "DesktopAndAudioScanThread",
            Priority = ThreadPriority.BelowNormal
        };
        _bgScanThread.Start();

        if (_clipLibrary.HasClip("startup"))
        {
            StartClipState(PetState.Startup, "startup", loop: false);
        }
        else
        {
            State = PetState.Crawling;
        }
    }

    public void Dispose()
    {
        _bgCts.Cancel();
        try { _bgScanThread.Join(300); } catch { }
        _bgCts.Dispose();
    }

    private void SyncBackgroundConfig()
    {
        _bgMonitor = _activeMonitor;
        _bgMultiMonitor = _settings.MultiMonitorCrawlEnabled;
        _bgForegroundOnly = _settings.BoundaryMode == CrawlBoundaryMode.ForegroundWindowAndScreen;
        _bgHideFullscreen = _settings.HideOnFullscreen;
        _bgMusicEnabled = _settings.MusicDanceEnabled;
        _bgWhitelistEnabled = _settings.AudioWhitelistEnabled;
        var wl = _settings.AudioWhitelistApps;
        if (_bgWhitelistCopy.Length != wl.Count)
            _bgWhitelistCopy = wl.ToArray();
    }

    public void RefreshWhitelistSnapshot()
    {
        _bgWhitelistCopy = _settings.AudioWhitelistApps.ToArray();
    }

    private void UpdateActiveMonitorForPosition(double x, double y)
    {
        int px = (int)Math.Round(x);
        int py = (int)Math.Round(y);
        var b = _activeMonitor.Bounds;
        // Fast O(1) interior check avoids calling Win32 MonitorFromPoint at 60~240Hz while on the same display
        if (px > b.Left && px < b.Right - 1 && py > b.Top && py < b.Bottom - 1)
            return;

        var mon = _scanner.GetMonitorForPoint(px, py);
        if (mon.DeviceName != _activeMonitor.DeviceName)
        {
            _activeMonitor = mon;
            _bgMonitor = mon;
            double monDpi = _scanner.GetDpiScaleForMonitor(mon);
            double primary = Volatile.Read(ref _primaryDpiScale);
            Volatile.Write(ref _targetDpiRatio, Math.Clamp(monDpi / Math.Max(0.5, primary), 0.4, 2.5));
        }
    }

    private void BackgroundPollLoop()
    {
        var token = _bgCts.Token;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double lastAudioPollSec = -10.0;

        while (!token.IsCancellationRequested)
        {
            try
            {
                double nowSec = sw.Elapsed.TotalSeconds;
                var allMonitors = _scanner.GetAllMonitors();
                double primaryDpi = _scanner.GetPrimaryDpiScale();
                if (primaryDpi >= 0.5) Volatile.Write(ref _primaryDpiScale, primaryDpi);

                // Refresh live DPI ratio in case the user changed Windows display scaling at runtime
                var trackedMon = _bgMonitor;
                double activeMonDpi = _scanner.GetDpiScaleForMonitor(trackedMon);
                double safePrimary = Math.Max(0.5, Volatile.Read(ref _primaryDpiScale));
                if (activeMonDpi >= 0.5)
                {
                    Volatile.Write(ref _targetDpiRatio, Math.Clamp(activeMonDpi / safePrimary, 0.4, 2.5));
                }

                var workAreas = new List<PixelRect>(allMonitors.Length);
                bool fsHidden = false;

                if (_bgMultiMonitor && allMonitors.Length > 1)
                {
                    foreach (var m in allMonitors)
                    {
                        if (_bgHideFullscreen && _scanner.IsFullscreenAppActiveOnMonitor(m))
                            continue;
                        workAreas.Add(m.WorkingArea);
                    }

                    if (workAreas.Count == 0)
                    {
                        // Every monitor is currently running a fullscreen app -> hide pet
                        fsHidden = true;
                        foreach (var m in allMonitors)
                            workAreas.Add(m.WorkingArea);
                    }
                }
                else
                {
                    var monitor = _bgMonitor;
                    // Hot-plug guard: ensure tracked monitor is still connected
                    bool stillConnected = false;
                    foreach (var m in allMonitors)
                    {
                        if (m.DeviceName == monitor.DeviceName)
                        {
                            monitor = m;
                            stillConnected = true;
                            break;
                        }
                    }
                    if (!stillConnected) monitor = _scanner.GetPrimaryMonitor();

                    workAreas.Add(monitor.WorkingArea);
                    fsHidden = _bgHideFullscreen && _scanner.IsFullscreenAppActiveOnMonitor(monitor);
                }

                var windows = _scanner.ScanVisibleWindowsInAreas(workAreas, foregroundOnly: _bgForegroundOnly);

                lock (_bgSync)
                {
                    _pendingWorkAreas = workAreas;
                    _pendingWindows = windows;
                    _pendingFullscreenHidden = fsHidden;
                    _hasPendingDesktopSnapshot = true;
                }

                // Poll WASAPI per-process audio sessions ~4 Hz off the UI thread!
                if (nowSec - lastAudioPollSec >= 0.24)
                {
                    lastAudioPollSec = nowSec;
                    if (_bgMusicEnabled)
                    {
                        var st = _audioSessionFilter.Poll(
                            nowSec,
                            _bgWhitelistEnabled,
                            _bgWhitelistCopy,
                            peakThreshold: 0.008f);
                        lock (_bgSync) { _latestAudioStatus = st; }
                    }
                    else
                    {
                        lock (_bgSync) { _latestAudioStatus = default; }
                    }
                }
            }
            catch
            {
                // Ignore transient Win32/COM errors
            }

            try { Task.Delay(55, token).Wait(token); } catch { break; }
        }
    }

    public void SetManualHidden(bool hidden)
    {
        if (State == PetState.Closing) return;
        _manualHidden = hidden;
    }

    public void ReverseDirection()
    {
        _direction = -_direction;
        ScheduleNextRandomTurn();
    }

    public void RespawnRandom()
    {
        if (State == PetState.Closing) return;
        _contour = ScanCurrentMonitorSync();
        ExitClipStateTo(PetState.Crawling);
        _squashX = 1.0;
        _squashY = 1.0;
        _fallIgnoreHwnd = IntPtr.Zero;
        _fallIgnoreWindowFloorsUntilSec = 0;
        _pendingThirstyOnFloor = false;
        SpawnAtRandomEdge();
        ScheduleNextRandomTurn();
    }

    public void TriggerThirstyNow()
    {
        if (State == PetState.Closing || State == PetState.DrinkingToast || State == PetState.DrinkingResult)
            return;

        _manualHidden = false;
        EnsureOnFloorForEvent();
        _pendingThirstyOnFloor = false;
        _thirstyStartSec = _elapsedSec;
        StartClipState(PetState.Thirsty, "thirsty", loop: true);
        StateChanged?.Invoke();
    }

    public void TriggerDrinkTogether()
    {
        if (State == PetState.Closing || State == PetState.DrinkingToast || State == PetState.DrinkingResult)
            return;

        _manualHidden = false;
        EnsureOnFloorForEvent();
        _pendingThirstyOnFloor = false;

        int cupCount = _settings.IncrementDrinkCount();
        _currentDrinkTier = _settings.GetDrinkTier(cupCount);
        string toastClip = $"toast_{_currentDrinkTier}";

        StartClipState(PetState.DrinkingToast, toastClip, loop: false);
        StateChanged?.Invoke();
    }

    public bool HandleSingleClick()
    {
        if (State == PetState.Thirsty)
        {
            TriggerDrinkTogether();
            return true;
        }
        return false;
    }

    public void RequestShutdown(Action onFinished)
    {
        if (State == PetState.Closing)
        {
            // Second click on Exit -> quit immediately
            onFinished();
            return;
        }

        _onShutdownFinished = onFinished;
        _manualHidden = false;
        _fullscreenHidden = false;
        _visualRotationDeg = 0;
        _targetRotationDeg = 0;
        _squashX = 1.0;
        _squashY = 1.0;

        if (_clipLibrary.HasClip("shutdown"))
        {
            StartClipState(PetState.Closing, "shutdown", loop: false);
            StateChanged?.Invoke();
        }
        else
        {
            onFinished();
        }
    }

    public bool TryBeginMagneticCatch(double cursorX, double cursorY)
    {
        if (State != PetState.Falling) return false;

        double centerX = _anchorX;
        double centerY = _anchorY - CrawlHeight * 0.5;
        var wa = _contour.GetMonitorWorkAreaForPoint(centerX, centerY);
        double magnetRadius = Math.Max(
            Math.Clamp(Math.Min(wa.Width, wa.Height) * 0.35, 300.0, 520.0),
            CrawlWidth * 2.2);

        double dx = cursorX - centerX;
        double dy = cursorY - centerY;
        if (dx * dx + dy * dy > magnetRadius * magnetRadius)
            return false;

        BeginMagneticCatch(cursorX, cursorY);
        return true;
    }

    public void BeginMagneticCatch(double cursorX, double cursorY)
    {
        if (State == PetState.Closing) return;

        if (State != PetState.Falling)
        {
            BeginDrag(cursorX, cursorY);
            return;
        }

        double targetX = cursorX;
        double targetY = cursorY + CrawlHeight * 0.45;
        double dx = targetX - _anchorX;
        double dy = targetY - _anchorY;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        bool pullSmoothly = dist > CrawlHeight * 0.65;

        double now = _dragClock.Elapsed.TotalSeconds;
        ExitClipStateTo(PetState.Dragging);
        _attachedHwnd = IntPtr.Zero;
        _fallIgnoreHwnd = IntPtr.Zero;
        _fallIgnoreWindowFloorsUntilSec = 0;
        _dragPrevTickX = cursorX;
        _dragSmoothVelX = 0;
        _dragAngularVelDeg = 0;
        _dragSamples.Clear();
        _dragSamples.Add((now, cursorX, cursorY));
        _targetRotationDeg = 0;
        _dragTargetX = targetX;
        _dragTargetY = targetY;

        if (pullSmoothly)
        {
            // Keep current world position and magnetically zip toward the cursor in Tick
            _magnetPulling = true;
            _squashX = 1.0;
            _squashY = 1.0;
        }
        else
        {
            _magnetPulling = false;
            _squashX = 1.18;
            _squashY = 0.84;
            _anchorX = targetX;
            _anchorY = targetY;
        }
    }

    public void BeginDrag(double cursorX, double cursorY)
    {
        if (State == PetState.Closing) return;

        double now = _dragClock.Elapsed.TotalSeconds;
        bool wasFalling = State == PetState.Falling;
        ExitClipStateTo(PetState.Dragging);
        _attachedHwnd = IntPtr.Zero;
        _fallIgnoreHwnd = IntPtr.Zero;
        _fallIgnoreWindowFloorsUntilSec = 0;
        _dragPrevTickX = cursorX;
        _dragSmoothVelX = 0;
        _dragAngularVelDeg = 0;
        _dragSamples.Clear();
        _dragSamples.Add((now, cursorX, cursorY));
        _targetRotationDeg = 0;
        _magnetPulling = false;
        _squashX = wasFalling ? 1.18 : 1.0;
        _squashY = wasFalling ? 0.84 : 1.0;
        _anchorX = cursorX;
        _anchorY = cursorY + CrawlHeight * 0.45;
        _dragTargetX = _anchorX;
        _dragTargetY = _anchorY;
    }

    public void UpdateDrag(double cursorX, double cursorY, double dt)
    {
        if (State != PetState.Dragging) return;

        double now = _dragClock.Elapsed.TotalSeconds;
        if (_dragSamples.Count > 0 && now - _dragSamples[^1].TimeSec < 0.001)
        {
            _dragSamples[^1] = (_dragSamples[^1].TimeSec, cursorX, cursorY);
        }
        else
        {
            _dragSamples.Add((now, cursorX, cursorY));
        }

        int prune = 0;
        while (prune < _dragSamples.Count && now - _dragSamples[prune].TimeSec > 0.100)
            prune++;
        if (prune > 0)
            _dragSamples.RemoveRange(0, prune);

        _dragTargetX = cursorX;
        _dragTargetY = cursorY + CrawlHeight * 0.45;
        if (!_magnetPulling)
        {
            _anchorX = _dragTargetX;
            _anchorY = _dragTargetY;
        }

        // Switch active monitor seamlessly if dragged onto another display
        UpdateActiveMonitorForPosition(cursorX, cursorY);
    }

    public void EndDrag(double cursorX, double cursorY)
    {
        if (State != PetState.Dragging) return;

        double now = _dragClock.Elapsed.TotalSeconds;
        _magnetPulling = false;
        UpdateActiveMonitorForPosition(cursorX, cursorY);

        // Compute silky 1:1 release velocity using real monotonic timestamps so slow tosses
        // fly low, fast flicks fly high, and launch speed seamlessly matches the cursor.
        var (rawVx, rawVy) = ComputeReleaseVelocity(now, cursorX, cursorY);
        _dragSamples.Clear();

        double maxVx = 2800.0 * _visualDpiRatio;
        double maxUpSpeed = 3000.0 * _visualDpiRatio;
        double maxDownSpeed = 2400.0 * _visualDpiRatio;
        double throwVx = Math.Clamp(rawVx, -maxVx, maxVx);
        double throwVy = Math.Clamp(rawVy, -maxUpSpeed, maxDownSpeed);

        double throwSpeed = Math.Sqrt(throwVx * throwVx + throwVy * throwVy);
        bool isFlickThrow = throwSpeed >= 240.0;

        // Gentle placement near an edge -> snap directly onto it!
        if (!isFlickThrow)
        {
            double snapRadius = Math.Max(52.0, CrawlHeight * 0.85);
            var closest = ContourBuilder.FindClosest(_contour, _anchorX, _anchorY);
            if (closest.HasValue && closest.Value.Distance <= snapRadius)
            {
                AttachTo(closest.Value.Loop, closest.Value.Segment, closest.Value.LoopDist, closest.Value.X, closest.Value.Y);
                State = PetState.Crawling;
                _squashX = 1.15;
                _squashY = 0.88;
                return;
            }
        }

        // Launch 1:1 with exact mouse release speed (zero abrupt slowdown / stutter on release!).
        TriggerFall(
            initialVx: throwVx,
            initialVy: throwVy,
            ignoreWindowFloorsSec: isFlickThrow ? 0.22 : 0.0);
    }

    private (double Vx, double Vy) ComputeReleaseVelocity(double now, double cursorX, double cursorY)
    {
        if (_dragSamples.Count == 0)
            return (0, 0);

        // Hand paused before letting go -> clean drop with zero residual throw velocity.
        double lastT = _dragSamples[^1].TimeSec;
        if (now - lastT > 0.065)
            return (0, 0);

        const double maxWindowSec = 0.075;
        const double maxGapSec = 0.045;
        const double decayTauSec = 0.032;

        double weightSum = 0;
        double weightedVx = 0;
        double weightedVy = 0;

        double currT = now;
        double currX = cursorX;
        double currY = cursorY;

        double tailDt = currT - lastT;
        if (tailDt >= 0.001 && tailDt <= maxGapSec)
        {
            double lastX = _dragSamples[^1].X;
            double lastY = _dragSamples[^1].Y;
            double w = tailDt * Math.Exp(-(0.5 * tailDt) / decayTauSec);
            weightedVx += ((currX - lastX) / tailDt) * w;
            weightedVy += ((currY - lastY) / tailDt) * w;
            weightSum += w;
            currT = lastT;
            currX = lastX;
            currY = lastY;
        }
        else if (tailDt < 0.001)
        {
            currT = lastT;
        }

        for (int i = _dragSamples.Count - 2; i >= 0; i--)
        {
            var prev = _dragSamples[i];
            double dtSeg = currT - prev.TimeSec;
            if (dtSeg <= 0.0005)
                continue;
            if (dtSeg > maxGapSec)
                break;
            if (now - prev.TimeSec > maxWindowSec && weightSum > 0)
                break;

            double midAge = now - 0.5 * (currT + prev.TimeSec);
            double w = dtSeg * Math.Exp(-midAge / decayTauSec);
            weightedVx += ((currX - prev.X) / dtSeg) * w;
            weightedVy += ((currY - prev.Y) / dtSeg) * w;
            weightSum += w;

            currT = prev.TimeSec;
            currX = prev.X;
            currY = prev.Y;
        }

        if (weightSum <= 1e-6)
            return (0, 0);

        return (weightedVx / weightSum, weightedVy / weightSum);
    }

    public PetRenderSnapshot Tick(double dt)
    {
        dt = Math.Clamp(dt, 0.001, 0.05);
        _elapsedSec += dt;
        double targetDpi = Volatile.Read(ref _targetDpiRatio);
        _visualDpiRatio += (targetDpi - _visualDpiRatio) * Math.Min(1.0, dt * 12.0);
        SyncBackgroundConfig();

        // Consume latest off-thread desktop scan snapshot without ever blocking the UI thread!
        if (_hasPendingDesktopSnapshot)
        {
            RefreshDesktopGeometryFromBg();
        }

        // Periodically evict idle decoded event clip bitmaps to keep RAM lean
        if (_elapsedSec - _lastCacheEvictSec >= 3.0)
        {
            _lastCacheEvictSec = _elapsedSec;
            _clipLibrary.EvictIdleClips(_elapsedSec, idleSeconds: 5.0, keepClipId: _activeClipId);
        }

        // Read off-thread WASAPI per-process audio filter status (zero UI-thread COM calls!)
        if (_settings.MusicDanceEnabled && State != PetState.Closing)
        {
            AudioFilterStatus sessionStatus;
            lock (_bgSync) { sessionStatus = _latestAudioStatus; }

            bool musicActive = sessionStatus.IsAudioActive;
            _isMusicPlaying = musicActive;
            _activeAudioSourceName = musicActive ? sessionStatus.ActiveProcessName : null;
            _beatSyncEngine.SetAnalysisGate(musicActive);
            LatestBeatSnapshot = _beatSyncEngine.GetSnapshot();
        }
        else
        {
            _beatSyncEngine.SetAnalysisGate(false);
            LatestBeatSnapshot = default;
            _activeAudioSourceName = null;
            _isMusicPlaying = false;
        }

        // Check thirsty schedule timer
        if (_settings.ThirstyEventEnabled &&
            !_settings.Paused &&
            !_manualHidden &&
            !_fullscreenHidden &&
            _elapsedSec >= _nextThirstySec &&
            (State == PetState.Crawling || State == PetState.MusicDancing))
        {
            _pendingThirstyOnFloor = true;
        }

        bool isClosing = State == PetState.Closing;
        bool shouldSimulate = isClosing || (!_settings.Paused && !_manualHidden && !_fullscreenHidden);

        if (shouldSimulate)
        {
            // Advance either event clip frames OR 3-frame crawl boil
            if (_activeClipId != null)
            {
                TickActiveClip(dt);
            }
            else
            {
                double activeSpeed = _settings.RandomCrawlSpeedEnabled ? _currentRandomSpeed : _settings.CrawlSpeedPxPerSec;
                double frameInterval = State switch
                {
                    PetState.Crawling => Math.Clamp(0.08 * (135.0 / Math.Max(60.0, activeSpeed)), 0.04, 0.13),
                    PetState.Falling => 0.05,
                    PetState.Dragging => 0.095,
                    PetState.Dizzy => 0.22,
                    _ => 0.08
                };
                _animAccumSec += dt;
                if (_animAccumSec >= frameInterval)
                {
                    _animAccumSec %= frameInterval;
                    _crawlFrameIndex = (_crawlFrameIndex + 1) % 3;
                }
            }

            // State-specific logic
            switch (State)
            {
                case PetState.Crawling:
                    TickCrawling(dt);
                    TryEnterFloorEventsFromCrawling();
                    break;
                case PetState.Falling:
                    TickFalling(dt);
                    break;
                case PetState.Dizzy:
                    TickDizzy(dt);
                    break;
                case PetState.Dragging:
                {
                    // Update smoothed horizontal hand speed each frame so stopping decays cleanly to 0
                    double rawTickVx = (_dragTargetX - _dragPrevTickX) / dt;
                    _dragPrevTickX = _dragTargetX;
                    rawTickVx = Math.Clamp(rawTickVx, -2600.0, 2600.0);
                    double velLerp = 1.0 - Math.Exp(-18.0 * dt);
                    _dragSmoothVelX += (rawTickVx - _dragSmoothVelX) * velLerp;

                    if (_magnetPulling)
                    {
                        double pullLerp = 1.0 - Math.Exp(-26.0 * dt);
                        _anchorX += (_dragTargetX - _anchorX) * pullLerp;
                        _anchorY += (_dragTargetY - _anchorY) * pullLerp;
                        double mdx = _dragTargetX - _anchorX;
                        double mdy = _dragTargetY - _anchorY;
                        if (mdx * mdx + mdy * mdy <= 4.0)
                        {
                            _anchorX = _dragTargetX;
                            _anchorY = _dragTargetY;
                            _magnetPulling = false;
                            _squashX = 1.18;
                            _squashY = 0.84;
                        }
                        if (_settings.MultiMonitorCrawlEnabled)
                        {
                            UpdateActiveMonitorForPosition(_anchorX, _anchorY);
                        }
                    }

                    // Silky damped pendulum spring (sub-stepped for stability across all refresh rates)
                    // Pulling right (+Vx) swings the hanging body left (+deg around top pivot).
                    double targetDeg = Math.Clamp(_dragSmoothVelX * 0.028, -48.0, 48.0);
                    const double omega = 16.0;
                    const double zeta = 0.34;
                    const double stiffness = omega * omega;
                    const double damping = 2.0 * zeta * omega;

                    double angle = NormalizeSignedAngle(_visualRotationDeg);
                    double rem = dt;
                    while (rem > 1e-6)
                    {
                        double step = Math.Min(rem, 0.006);
                        double err = NormalizeSignedAngle(targetDeg - angle);
                        double accel = stiffness * err - damping * _dragAngularVelDeg;
                        _dragAngularVelDeg = Math.Clamp(_dragAngularVelDeg + accel * step, -960.0, 960.0);
                        angle = NormalizeSignedAngle(angle + _dragAngularVelDeg * step);
                        rem -= step;
                    }
                    _visualRotationDeg = NormalizeAngle(angle);
                    break;
                }
                case PetState.MusicDancing:
                    TickMusicDancing(dt);
                    break;
                case PetState.Thirsty:
                    TickThirsty(dt);
                    break;
                case PetState.Startup:
                case PetState.DrinkingToast:
                case PetState.DrinkingResult:
                case PetState.Closing:
                    _visualRotationDeg = SlewAngle(_visualRotationDeg, 0.0, 720.0 * dt);
                    break;
            }
        }

        // Recover squash/stretch gently in non-dizzy, non-wriggle states
        if (State != PetState.Dizzy && !(State == PetState.Crawling && _settings.WriggleCrawlEnabled))
        {
            _squashX += (1.0 - _squashX) * Math.Min(1.0, dt * 12.0);
            _squashY += (1.0 - _squashY) * Math.Min(1.0, dt * 12.0);
        }

        if (State != PetState.Crawling)
        {
            _renderAnchorX = _anchorX;
            _renderAnchorY = _anchorY;
            _activeCornerMask = null;
        }

        double dizzyIntensity = 0;
        if (State == PetState.Dizzy)
        {
            double t = _dizzyTimerSec / DizzyDurationSec;
            dizzyIntensity = t < 0.12 ? t / 0.12 : (t > 0.85 ? (1.0 - t) / 0.15 : 1.0);
            dizzyIntensity = Math.Clamp(dizzyIntensity, 0.0, 1.0);
        }

        // Compute render dimensions based on whether playing a normalized event clip or crawl loop
        double renderW = CrawlWidth;
        double renderH = CrawlHeight;
        bool flipH = _direction < 0;

        if (_activeClipId != null)
        {
            var meta = _clipLibrary.GetMetadata(_activeClipId);
            if (meta != null)
            {
                renderH = EventStandingHeight * meta.HeightRatioToStanding;
                renderW = renderH * meta.AspectRatio;
            }
            flipH = false; // Event animations always play in their authentic authored orientation
        }

        double bottomCropRatio = (_activeClipId == null && State == PetState.Crawling)
            ? Math.Clamp(_settings.CrawlBottomCropPercent / 100.0, 0.0, 0.60)
            : 0.0;

        return new PetRenderSnapshot
        {
            AnchorX = _renderAnchorX,
            AnchorY = _renderAnchorY,
            ActiveWorkArea = _contour.GetMonitorWorkAreaForPoint(_renderAnchorX, _renderAnchorY),
            RenderWidth = renderW,
            RenderHeight = renderH,
            BottomCropRatio = bottomCropRatio,
            Brightness = Math.Clamp(_settings.PetBrightnessPercent / 100.0, 0.30, 1.40),
            Opacity = Math.Clamp(_settings.PetOpacityPercent / 100.0, 0.15, 1.0),
            RotationDeg = _visualRotationDeg,
            FlipHorizontal = flipH,
            SquashX = _squashX,
            SquashY = _squashY,
            CornerMask = _activeCornerMask,
            ActiveClipId = _activeClipId,
            FrameIndex = _activeClipId != null ? _clipFrameIndex : _crawlFrameIndex,
            State = State,
            DizzyIntensity = dizzyIntensity,
            DizzyPhaseRad = _dizzyTimerSec * 6.2,
            Visible = isClosing || (!_manualHidden && !_fullscreenHidden)
        };
    }

    private void TickActiveClip(double dt)
    {
        if (_activeClipId == null) return;
        var clip = _clipLibrary.GetClip(_activeClipId, _elapsedSec);
        if (clip == null || clip.Frames.Length == 0)
        {
            OnActiveClipCompleted();
            return;
        }

        // When dancing to music with BPM sync enabled & locked, drive frames directly from the PLL beat phase!
        if (State == PetState.MusicDancing &&
            _settings.BpmSyncEnabled &&
            LatestBeatSnapshot.IsBeatLocked)
        {
            _clipFrameIndex = clip.SampleFrameAtBeat(LatestBeatSnapshot.TotalBeats);
            return;
        }

        if (_clipHoldingEnd)
        {
            _clipEndHoldAccumSec += dt;
            if (_clipEndHoldAccumSec >= _clipEndHoldSec)
            {
                _clipHoldingEnd = false;
                OnActiveClipCompleted();
            }
            return;
        }

        _clipFrameAccumSec += dt;
        double frameDur = clip.GetFrameDurationSec(_clipFrameIndex);
        while (_clipFrameAccumSec >= frameDur)
        {
            _clipFrameAccumSec -= frameDur;
            _clipFrameIndex++;

            if (_clipFrameIndex >= clip.Frames.Length)
            {
                if (_clipLoops)
                {
                    _clipFrameIndex = 0;
                }
                else
                {
                    _clipFrameIndex = clip.Frames.Length - 1;
                    if (_clipEndHoldSec > 0)
                    {
                        _clipHoldingEnd = true;
                        _clipEndHoldAccumSec = _clipFrameAccumSec;
                        _clipFrameAccumSec = 0;
                        if (_clipEndHoldAccumSec >= _clipEndHoldSec)
                        {
                            _clipHoldingEnd = false;
                            OnActiveClipCompleted();
                        }
                    }
                    else
                    {
                        OnActiveClipCompleted();
                    }
                    return;
                }
            }

            frameDur = clip.GetFrameDurationSec(_clipFrameIndex);
        }
    }

    private void OnActiveClipCompleted()
    {
        switch (State)
        {
            case PetState.Startup:
                ExitClipStateTo(PetState.Crawling);
                break;

            case PetState.DrinkingToast:
            {
                bool happy = _settings.AlwaysHappyDrink || _rng.Next(2) == 0;
                string resultClip = happy ? $"drink_{_currentDrinkTier}_happy" : $"drink_{_currentDrinkTier}_sad";
                StartClipState(PetState.DrinkingResult, resultClip, loop: false, endHoldSec: 0.75);
                break;
            }

            case PetState.DrinkingResult:
                ScheduleNextThirsty();
                if (_settings.MusicDanceEnabled && _isMusicPlaying)
                {
                    EnterMusicDancing();
                }
                else
                {
                    ExitClipStateTo(PetState.Crawling);
                }
                StateChanged?.Invoke();
                break;

            case PetState.Closing:
                var cb = _onShutdownFinished;
                _onShutdownFinished = null;
                cb?.Invoke();
                break;
        }
    }

    private void TryEnterFloorEventsFromCrawling()
    {
        // Priority 1: Thirsty event (upright on Floor so drinking/toast stays right-side-up)
        if (_attachedEdgeKind == EdgeKind.Floor &&
            _pendingThirstyOnFloor &&
            _settings.ThirstyEventEnabled)
        {
            _pendingThirstyOnFloor = false;
            _thirstyStartSec = _elapsedSec;
            StartClipState(PetState.Thirsty, "thirsty", loop: true);
            StateChanged?.Invoke();
            return;
        }

        // Priority 2: Music dancing — works immediately on ANY edge (floor, left/right side walls, ceiling)
        if (_settings.MusicDanceEnabled && _isMusicPlaying)
        {
            EnterMusicDancing();
        }
    }

    private void EnterMusicDancing()
    {
        string nextClip = PickRandomMusicClip(excludeCurrent: true);
        double edgeRot = _currentSegment?.RotationDegrees ?? _targetRotationDeg;
        StartClipState(PetState.MusicDancing, nextClip, loop: true, targetRotationDeg: edgeRot);
        _nextMusicClipSwitchSec = _elapsedSec + 5.5 + _rng.NextDouble() * 5.5;
        StateChanged?.Invoke();
    }

    private void TickMusicDancing(double dt)
    {
        _visualRotationDeg = SlewAngle(_visualRotationDeg, _targetRotationDeg, 720.0 * dt);

        // Thirsty can interrupt music dancing when on a Floor edge
        if (_attachedEdgeKind == EdgeKind.Floor &&
            _pendingThirstyOnFloor &&
            _settings.ThirstyEventEnabled)
        {
            _pendingThirstyOnFloor = false;
            _thirstyStartSec = _elapsedSec;
            StartClipState(PetState.Thirsty, "thirsty", loop: true);
            StateChanged?.Invoke();
            return;
        }

        if (!_settings.MusicDanceEnabled || !_isMusicPlaying)
        {
            ExitClipStateTo(PetState.Crawling);
            StateChanged?.Invoke();
            return;
        }

        if (_elapsedSec >= _nextMusicClipSwitchSec)
        {
            string nextClip = PickRandomMusicClip(excludeCurrent: true);
            double edgeRot = _currentSegment?.RotationDegrees ?? _targetRotationDeg;
            StartClipState(PetState.MusicDancing, nextClip, loop: true, targetRotationDeg: edgeRot);
            _nextMusicClipSwitchSec = _elapsedSec + 5.5 + _rng.NextDouble() * 5.5;
        }
    }

    private void TickThirsty(double dt)
    {
        _visualRotationDeg = SlewAngle(_visualRotationDeg, 0.0, 720.0 * dt);

        if (!_settings.ThirstyEventEnabled || (_elapsedSec - _thirstyStartSec) >= ThirstyTimeoutSec)
        {
            ScheduleNextThirsty();
            if (_settings.MusicDanceEnabled && _isMusicPlaying)
            {
                EnterMusicDancing();
            }
            else
            {
                ExitClipStateTo(PetState.Crawling);
            }
            StateChanged?.Invoke();
        }
    }

    private string PickRandomMusicClip(bool excludeCurrent)
    {
        var ids = ClipLibrary.MusicClipIds;
        if (ids.Length == 1) return ids[0];

        string chosen;
        int guard = 0;
        do
        {
            chosen = ids[_rng.Next(ids.Length)];
            guard++;
        } while (excludeCurrent && chosen == _activeClipId && guard < 8);
        return chosen;
    }

    private void StartClipState(
        PetState newState,
        string clipId,
        bool loop,
        double endHoldSec = 0.0,
        double targetRotationDeg = 0.0)
    {
        State = newState;
        _activeClipId = clipId;
        _clipFrameIndex = 0;
        _clipFrameAccumSec = 0;
        _clipLoops = loop;
        _clipEndHoldSec = endHoldSec;
        _clipEndHoldAccumSec = 0;
        _clipHoldingEnd = false;
        _targetRotationDeg = targetRotationDeg;
    }

    private void ExitClipStateTo(PetState newState)
    {
        State = newState;
        _activeClipId = null;
        _clipFrameIndex = 0;
        _clipFrameAccumSec = 0;
        _clipLoops = false;
        _clipEndHoldSec = 0;
        _clipEndHoldAccumSec = 0;
        _clipHoldingEnd = false;
    }

    private bool IsContourInputUnchanged(List<PixelRect> workAreas, List<TrackedWindow> windows, double gapThreshold)
    {
        if (_lastContourWorkAreas == null || _lastContourWindows == null)
            return false;
        if (Math.Abs(gapThreshold - _lastContourGapThreshold) >= 0.5)
            return false;
        if (workAreas.Count != _lastContourWorkAreas.Count || windows.Count != _lastContourWindows.Count)
            return false;

        for (int i = 0; i < workAreas.Count; i++)
        {
            if (workAreas[i] != _lastContourWorkAreas[i])
                return false;
        }
        for (int i = 0; i < windows.Count; i++)
        {
            var a = windows[i];
            var b = _lastContourWindows[i];
            if (a.Hwnd != b.Hwnd || a.Rect != b.Rect || a.IsMaximized != b.IsMaximized)
                return false;
        }
        return true;
    }

    private DesktopContourResult ScanCurrentMonitorSync()
    {
        bool fgOnly = _settings.BoundaryMode == CrawlBoundaryMode.ForegroundWindowAndScreen;
        var workAreas = new List<PixelRect>();

        if (_settings.MultiMonitorCrawlEnabled)
        {
            foreach (var m in _scanner.GetAllMonitors())
            {
                if (_settings.HideOnFullscreen && _scanner.IsFullscreenAppActiveOnMonitor(m))
                    continue;
                workAreas.Add(m.WorkingArea);
            }
        }

        if (workAreas.Count == 0)
        {
            workAreas.Add(_activeMonitor.WorkingArea);
        }

        var windows = _scanner.ScanVisibleWindowsInAreas(workAreas, foregroundOnly: fgOnly);
        _motionTracker.Update(windows, _elapsedSec);

        double gapThreshold = Math.Max(22.0, VisibleCrawlHeight * 1.12);
        var built = ContourBuilder.BuildMultiMonitor(workAreas, windows, gapThreshold);
        _lastContourWorkAreas = workAreas;
        _lastContourWindows = windows;
        _lastContourGapThreshold = gapThreshold;
        return built;
    }

    private bool IsStandingOnEdgeState() =>
        State == PetState.Crawling ||
        State == PetState.Startup ||
        State == PetState.MusicDancing ||
        State == PetState.Thirsty ||
        State == PetState.DrinkingToast ||
        State == PetState.DrinkingResult;

    private void RefreshDesktopGeometryFromBg()
    {
        List<PixelRect>? workAreas;
        List<TrackedWindow>? windows;
        bool fsHidden;
        lock (_bgSync)
        {
            if (!_hasPendingDesktopSnapshot || _pendingWindows == null || _pendingWorkAreas == null)
                return;
            workAreas = _pendingWorkAreas;
            windows = _pendingWindows;
            fsHidden = _pendingFullscreenHidden;
            _hasPendingDesktopSnapshot = false;
        }

        if (State == PetState.Closing)
            return;

        _fullscreenHidden = _settings.HideOnFullscreen && fsHidden;

        if (State == PetState.Dragging)
            return;

        bool wasAttachedToWindow = IsStandingOnEdgeState() && _attachedHwnd != IntPtr.Zero;
        IntPtr prevHwnd = _attachedHwnd;
        EdgeKind prevEdgeKind = _attachedEdgeKind;

        _motionTracker.Update(windows, _elapsedSec);
        double gapThreshold = Math.Max(22.0, VisibleCrawlHeight * 1.12);
        bool contourChanged = !IsContourInputUnchanged(workAreas, windows, gapThreshold);
        if (contourChanged)
        {
            _contour = ContourBuilder.BuildMultiMonitor(workAreas, windows, gapThreshold);
            _lastContourWorkAreas = workAreas;
            _lastContourWindows = windows;
            _lastContourGapThreshold = gapThreshold;
        }

        if (State == PetState.Falling)
            return;

        if (!contourChanged && _currentLoop != null && _currentSegment != null && State != PetState.Dizzy)
        {
            // Desktop geometry is completely unchanged; only check pending shake events and skip redundant re-projection
            if (wasAttachedToWindow &&
                _settings.ShakeDropEnabled &&
                State != PetState.DrinkingToast &&
                State != PetState.DrinkingResult &&
                _motionTracker.TryConsumeShakeEvent(prevHwnd, _elapsedSec, out double shakeVx))
            {
                TriggerFall(
                    initialVx: shakeVx,
                    initialVy: -260.0,
                    ignoreWindowFloorsSec: 0.45,
                    ignoreHwnd: prevHwnd);
            }
            return;
        }

        if (State == PetState.Dizzy)
        {
            if (_attachedHwnd != IntPtr.Zero)
            {
                if (!_motionTracker.IsWindowPresent(_attachedHwnd))
                {
                    TriggerFall(0, 0);
                    return;
                }
                if (_motionTracker.TryGetRectDelta(_attachedHwnd, out int dl, out int dt, out int dr, out int db))
                {
                    _anchorX += (dl + dr) * 0.5;
                    _anchorY += dt;
                }
            }
            return;
        }

        // Handle moving / closing / shaking of the window beneath her feet
        if (wasAttachedToWindow)
        {
            // 1. Window closed / minimized / hidden -> FUNNY FALL!
            // In ForegroundWindowAndScreen mode, distinguish true window close/minimize from mere focus switch.
            if (!_motionTracker.IsWindowPresent(prevHwnd))
            {
                bool fgOnly = _settings.BoundaryMode == CrawlBoundaryMode.ForegroundWindowAndScreen;
                bool genuinelyGone = !fgOnly || !_scanner.IsWindowStillOpenAndVisible(prevHwnd);
                if (genuinelyGone)
                {
                    TriggerFall(initialVx: _direction * -40.0, initialVy: -90.0);
                    return;
                }
            }

            // 2. Vigorous window shaking easter egg -> POP OFF AND FALL!
            // Ignore window-boundary landing for 450ms AND ignore the shaken window itself for the whole fall
            if (_settings.ShakeDropEnabled &&
                State != PetState.DrinkingToast &&
                State != PetState.DrinkingResult &&
                _motionTracker.TryConsumeShakeEvent(prevHwnd, _elapsedSec, out double throwVx))
            {
                TriggerFall(
                    initialVx: throwVx,
                    initialVy: -260.0,
                    ignoreWindowFloorsSec: 0.45,
                    ignoreHwnd: prevHwnd);
                return;
            }

            // 3. Window moved/resized -> carry the pet along the exact edge she's standing on
            if (_motionTracker.TryGetRectDelta(prevHwnd, out int dl, out int dtop, out int dr, out int db))
            {
                switch (prevEdgeKind)
                {
                    case EdgeKind.Floor:
                        _anchorX += (dl + dr) * 0.5;
                        _anchorY += dtop;
                        break;
                    case EdgeKind.Ceiling:
                        _anchorX += (dl + dr) * 0.5;
                        _anchorY += db;
                        break;
                    case EdgeKind.RightWall:
                        _anchorX += dr;
                        _anchorY += (dtop + db) * 0.5;
                        break;
                    case EdgeKind.LeftWall:
                        _anchorX += dl;
                        _anchorY += (dtop + db) * 0.5;
                        break;
                }
            }
        }

        // Re-project onto refreshed contour loops
        var closest = ContourBuilder.FindClosest(_contour, _anchorX, _anchorY, prevHwnd, prevEdgeKind);
        if (!closest.HasValue)
            return;

        if (wasAttachedToWindow &&
            _motionTracker.IsWindowPresent(prevHwnd) &&
            closest.Value.Distance > Math.Max(85.0, CrawlHeight * 1.25))
        {
            TriggerFall(initialVx: 0, initialVy: -60.0);
            return;
        }

        AttachTo(closest.Value.Loop, closest.Value.Segment, closest.Value.LoopDist, closest.Value.X, closest.Value.Y);
        if (State != PetState.Crawling && State != PetState.MusicDancing)
        {
            _targetRotationDeg = 0;
        }
    }

    private void TickCrawling(double dt)
    {
        if (_currentLoop == null || _currentLoop.TotalLength <= 1e-3)
            return;

        if (_settings.RandomTurnaround && _elapsedSec >= _nextRandomTurnSec)
        {
            ScheduleNextRandomTurn();
            double chance = Math.Clamp(_settings.RandomTurnaroundChancePercent, 0.0, 100.0);
            if (chance > 0.0 && _rng.NextDouble() * 100.0 < chance)
            {
                _direction = -_direction;
            }
        }

        // Random crawl speed mode (20 ~ 600 px/s with smooth acceleration transitions)
        double baseSpeed;
        if (_settings.RandomCrawlSpeedEnabled)
        {
            if (_elapsedSec >= _nextRandomSpeedSec)
            {
                ScheduleNextRandomSpeed(immediate: false);
            }
            _currentRandomSpeed += (_targetRandomSpeed - _currentRandomSpeed) * Math.Min(1.0, dt * 2.4);
            baseSpeed = _currentRandomSpeed;
        }
        else
        {
            baseSpeed = _settings.CrawlSpeedPxPerSec;
            _currentRandomSpeed = baseSpeed;
            _targetRandomSpeed = baseSpeed;
        }

        // Inchworm / wriggle crawl deformation (frequency decoupled from crawl speed)
        double speedMultiplier = 1.0;
        if (_settings.WriggleCrawlEnabled)
        {
            double amp = Math.Clamp(_settings.WriggleAmplitudePercent / 100.0, 0.10, 1.0);
            double wriggleHz = Math.Clamp(_settings.WriggleFrequencyHz, 0.5, 5.0);
            _wrigglePhaseRad = (_wrigglePhaseRad + dt * wriggleHz * Math.PI * 2.0) % (Math.PI * 2.0);

            // sin(phase): -1 = wide flat squash, +1 = tall narrow stretch
            double s = Math.Sin(_wrigglePhaseRad);
            _squashY = Math.Pow(1.0 + 0.42 * amp, s);
            _squashX = Math.Pow(1.0 + 0.34 * amp, -s);

            // Surge forward as she extends from flat to tall (mean over cycle = 1.0x)
            speedMultiplier = 1.0 + (0.42 * amp) * Math.Cos(_wrigglePhaseRad);
        }

        double step = baseSpeed * _visualDpiRatio * speedMultiplier * dt * _direction;
        double nextDist = _currentLoop.WrapDistance(_loopDistance + step);

        // Concave corner smooth early-turn check so she doesn't bury her face inside an inner corner wall
        var (_, segIdx, localDist, _, _) = _currentLoop.SampleAt(nextDist);
        var seg = _currentLoop.Segments[segIdx];
        int nSegs = _currentLoop.Segments.Count;

        if (nSegs >= 2)
        {
            int nextSegIdx = _direction > 0 ? (segIdx + 1) % nSegs : (segIdx - 1 + nSegs) % nSegs;
            var nextSeg = _currentLoop.Segments[nextSegIdx];

            if (nextSeg.Kind != seg.Kind)
            {
                var (tx, ty) = seg.ForwardTangent;
                double ux = tx * _direction;
                double uy = ty * _direction;
                var (nnx, nny) = nextSeg.InwardNormal;

                bool isConcave = (ux * nnx + uy * nny) < -0.5;
                if (isConcave)
                {
                    double distToCorner = _direction > 0 ? (seg.Length - localDist) : localDist;
                    double cornerMargin = Math.Min(VisibleCrawlHeight * 0.44, Math.Min(seg.Length, nextSeg.Length) * 0.38);

                    if (distToCorner <= cornerMargin)
                    {
                        nextDist = _direction > 0
                            ? _currentLoop.WrapDistance(nextSeg.LoopStartDist + cornerMargin)
                            : _currentLoop.WrapDistance(nextSeg.LoopStartDist + nextSeg.Length - cornerMargin);
                    }
                }
            }
        }

        var (newSeg, newSegIdx, newLocalDist, x, y) = _currentLoop.SampleAt(nextDist);
        _loopDistance = nextDist;
        _currentSegment = newSeg;
        _attachedHwnd = newSeg.OwnerHwnd;
        _attachedEdgeKind = newSeg.Kind;
        _anchorX = x;
        _anchorY = y;
        _targetRotationDeg = newSeg.RotationDegrees;
        if (_settings.MultiMonitorCrawlEnabled)
        {
            UpdateActiveMonitorForPosition(x, y);
        }

        // Protruding convex corner tuck-in (optional):
        // Hide the flat bottom edge smoothly inside the window corner while her head hugs the outside!
        if (_settings.CornerTuckEnabled &&
            TryComputeConvexCornerPose(newSeg, newSegIdx, newLocalDist, out double rx, out double ry, out double cornerRot, out var mask))
        {
            _renderAnchorX = rx;
            _renderAnchorY = ry;
            _visualRotationDeg = cornerRot;
            _activeCornerMask = mask;
        }
        else
        {
            _renderAnchorX = x;
            _renderAnchorY = y;
            _activeCornerMask = null;
            _visualRotationDeg = SlewAngle(_visualRotationDeg, _targetRotationDeg, 720.0 * dt);
        }
    }

    private bool TryComputeConvexCornerPose(
        BoundarySegment seg,
        int segIdx,
        double localDist,
        out double renderX,
        out double renderY,
        out double rotationDeg,
        out ConvexCornerMask mask)
    {
        renderX = _anchorX;
        renderY = _anchorY;
        rotationDeg = seg.RotationDegrees;
        mask = default;

        if (_currentLoop == null || _currentLoop.Segments.Count < 2)
            return false;

        var segs = _currentLoop.Segments;
        int n = segs.Count;
        double baseHalfW = CrawlWidth * 0.44 * Math.Max(0.85, _squashX);

        // 1. Check approaching EXIT convex corner (t in 0 .. 0.5)
        int exitSegIdx = _direction > 0 ? (segIdx + 1) % n : (segIdx - 1 + n) % n;
        var exitSeg = segs[exitSegIdx];
        if (exitSeg.Kind != seg.Kind)
        {
            var (tx, ty) = seg.ForwardTangent;
            double ux = tx * _direction;
            double uy = ty * _direction;
            var (nxB, nyB) = exitSeg.InwardNormal;

            if (ux * nxB + uy * nyB > 0.5) // Convex!
            {
                double distToExit = _direction > 0 ? (seg.Length - localDist) : localDist;
                double r = Math.Min(baseHalfW, Math.Min(seg.Length, exitSeg.Length) * 0.45);
                if (r > 4.0 && distToExit < r)
                {
                    double t = (r - distToExit) / (2.0 * r); // [0, 0.5]
                    double vx = _direction > 0 ? seg.X2 : seg.X1;
                    double vy = _direction > 0 ? seg.Y2 : seg.Y1;
                    ComputeConvexArc(vx, vy, r, t, seg, exitSeg, out renderX, out renderY, out rotationDeg, out mask);
                    return true;
                }
            }
        }

        // 2. Check leaving ENTRY convex corner (t in 0.5 .. 1.0)
        int entrySegIdx = _direction > 0 ? (segIdx - 1 + n) % n : (segIdx + 1) % n;
        var entrySeg = segs[entrySegIdx];
        if (entrySeg.Kind != seg.Kind)
        {
            var (ptx, pty) = entrySeg.ForwardTangent;
            double pux = ptx * _direction;
            double puy = pty * _direction;
            var (nxB, nyB) = seg.InwardNormal;

            if (pux * nxB + puy * nyB > 0.5) // Convex!
            {
                double distFromEntry = _direction > 0 ? localDist : (seg.Length - localDist);
                double r = Math.Min(baseHalfW, Math.Min(entrySeg.Length, seg.Length) * 0.45);
                if (r > 4.0 && distFromEntry < r)
                {
                    double t = (r + distFromEntry) / (2.0 * r); // [0.5, 1.0]
                    double vx = _direction > 0 ? seg.X1 : seg.X2;
                    double vy = _direction > 0 ? seg.Y1 : seg.Y2;
                    ComputeConvexArc(vx, vy, r, t, entrySeg, seg, out renderX, out renderY, out rotationDeg, out mask);
                    return true;
                }
            }
        }

        return false;
    }

    private static void ComputeConvexArc(
        double vx,
        double vy,
        double r,
        double t,
        BoundarySegment segA,
        BoundarySegment segB,
        out double renderX,
        out double renderY,
        out double rotationDeg,
        out ConvexCornerMask mask)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        double phi = t * (Math.PI * 0.5);
        var (nxA, nyA) = segA.InwardNormal;
        var (nxB, nyB) = segB.InwardNormal;

        // Trammel / sliding-chord path:
        // At phi=0 -> V - r*nB (on segA); at phi=pi/2 -> V - r*nA (on segB);
        // Throughout phi in (0, pi/2), both endpoints of the flat base slide strictly along segA & segB
        // while the flat base itself stays tucked inside the solid corner!
        renderX = vx - r * Math.Cos(phi) * nxB - r * Math.Sin(phi) * nxA;
        renderY = vy - r * Math.Cos(phi) * nyB - r * Math.Sin(phi) * nyA;

        double rotA = segA.RotationDegrees;
        double rotB = segB.RotationDegrees;
        double delta = ((rotB - rotA + 540.0) % 360.0) - 180.0;
        rotationDeg = NormalizeAngle(rotA + delta * t);

        mask = new ConvexCornerMask(vx, vy, -(nxA + nxB), -(nyA + nyB));
    }

    private void TriggerFall(
        double initialVx,
        double initialVy,
        double ignoreWindowFloorsSec = 0.0,
        IntPtr ignoreHwnd = default)
    {
        // Preserve visual sprite center when switching from Dragging's top pivot to Falling's center pivot
        if (State == PetState.Dragging && Math.Abs(_visualRotationDeg) > 0.1)
        {
            double rad = _visualRotationDeg * Math.PI / 180.0;
            double d = (DragPivotHeightRatio - 0.5) * CrawlHeight;
            _anchorX -= d * Math.Sin(rad);
            _anchorY -= d * (1.0 - Math.Cos(rad));
        }

        ExitClipStateTo(PetState.Falling);
        _attachedHwnd = IntPtr.Zero;
        _floorBounceCount = 0;
        _velX = initialVx;
        _velY = initialVy;
        double spinSign = Math.Abs(initialVx) > 60 ? Math.Sign(initialVx) : (_direction >= 0 ? -1 : 1);
        double throwMag = Math.Sqrt(initialVx * initialVx + initialVy * initialVy);
        double spinMag = Math.Clamp(200.0 + throwMag * 0.36, 200.0, 980.0);
        _angularVelDeg = spinSign * spinMag;
        _squashX = 0.92;
        _squashY = 1.12;
        _fallIgnoreWindowFloorsUntilSec = _elapsedSec + ignoreWindowFloorsSec;
        _fallIgnoreHwnd = ignoreHwnd;
    }

    private void TickFalling(double dt)
    {
        double prevX = _anchorX;
        double prevY = _anchorY;

        _velY += FallGravity * _visualDpiRatio * dt;
        // Natural light air drag for a crisp parabolic throw
        _velX *= Math.Pow(0.70, dt);
        double nextX = _anchorX + _velX * dt;
        double nextY = _anchorY + _velY * dt;
        _visualRotationDeg = NormalizeAngle(_visualRotationDeg + _angularVelDeg * dt);

        double halfW = CrawlWidth * 0.5;

        // Multi-monitor aware horizontal wall rebound: allows seamless throws across monitor seams,
        // bouncing only when hitting a true outer screen edge!
        if (_contour.WorkAreas.Count > 1)
        {
            var curWa = _contour.GetMonitorWorkAreaForPoint(prevX, prevY);
            double probeY = Math.Clamp(nextY - CrawlHeight * 0.3, curWa.Top + 2, curWa.Bottom - 2);
            double edgeProbeX = nextX + Math.Sign(_velX) * halfW;

            if (_velX != 0 && !_contour.ContainsPointInAnyScreen(edgeProbeX, probeY))
            {
                nextX = _velX < 0
                    ? Math.Max(curWa.Left + halfW, prevX)
                    : Math.Min(curWa.Right - halfW, prevX);
                _velX = -_velX * 0.68;
                _angularVelDeg = -_angularVelDeg * 0.85;
                _squashX = 0.78;
                _squashY = 1.24;
            }
        }
        else
        {
            var wa = _contour.WorkArea;
            if (nextX < wa.Left + halfW)
            {
                nextX = wa.Left + halfW;
                _velX = Math.Abs(_velX) * 0.68;
                _angularVelDeg = -_angularVelDeg * 0.85;
                _squashX = 0.78;
                _squashY = 1.24;
            }
            else if (nextX > wa.Right - halfW)
            {
                nextX = wa.Right - halfW;
                _velX = -Math.Abs(_velX) * 0.68;
                _angularVelDeg = -_angularVelDeg * 0.85;
                _squashX = 0.78;
                _squashY = 1.24;
            }
        }

        // Ceiling rebound respecting the top edge of whichever monitor column she is in (unless another monitor sits above)
        var colWa = _contour.GetMonitorWorkAreaForPoint(nextX, prevY);
        if (nextY < colWa.Top + CrawlHeight &&
            !_contour.ContainsPointInAnyScreen(nextX, colWa.Top - 8))
        {
            nextY = colWa.Top + CrawlHeight;
            if (_velY < 0)
            {
                _velY = Math.Abs(_velY) * 0.40;
                _squashX = 1.22;
                _squashY = 0.80;
            }
        }

        _anchorX = nextX;
        _anchorY = nextY;

        if (_settings.MultiMonitorCrawlEnabled)
        {
            UpdateActiveMonitorForPosition(_anchorX, _anchorY);
        }

        if (_velY > 0)
        {
            bool ignoreWindowFloors = _elapsedSec < _fallIgnoreWindowFloorsUntilSec;
            var (floorY, loop, seg, loopDist) = ContourBuilder.FindLandingFloorBelow(
                _contour,
                _anchorX,
                prevY,
                ignoreWindowFloors: ignoreWindowFloors,
                ignoreHwnd: _fallIgnoreHwnd);
            if (_anchorY >= floorY)
            {
                double impactVy = _velY;
                double restitution = _floorBounceCount < FloorBounceRestitution.Length
                    ? FloorBounceRestitution[_floorBounceCount]
                    : 0.0;
                double reboundVy = impactVy * restitution;
                double minBounceVy = 85.0 * _visualDpiRatio;

                if (_floorBounceCount < FloorBounceRestitution.Length && reboundVy >= minBounceVy)
                {
                    _floorBounceCount++;
                    _anchorY = floorY - 0.5;
                    _velY = -reboundVy;
                    _velX *= 0.72;

                    double spinSign = Math.Abs(_velX) > 40 ? Math.Sign(_velX) : Math.Sign(_angularVelDeg == 0 ? 1 : _angularVelDeg);
                    _angularVelDeg = spinSign * Math.Max(140.0, Math.Abs(_angularVelDeg) * 0.68);

                    double impactNorm = Math.Clamp(impactVy / (1600.0 * _visualDpiRatio), 0.18, 1.0);
                    _squashX = 1.0 + 0.36 * impactNorm;
                    _squashY = 1.0 - 0.34 * impactNorm;
                    return;
                }

                // Final settle after progressive diminishing bounces (soft jelly wobble in Dizzy)
                _anchorY = floorY;
                _velX = 0;
                _velY = 0;
                _visualRotationDeg = 0;
                _targetRotationDeg = 0;
                _dizzyTimerSec = 0;
                _dizzyImpactScale = _floorBounceCount >= 2 ? 0.45 : (_floorBounceCount == 1 ? 0.70 : 1.0);
                _floorBounceCount = 0;
                _fallIgnoreHwnd = IntPtr.Zero;
                _fallIgnoreWindowFloorsUntilSec = 0;
                State = PetState.Dizzy;

                if (loop != null && seg != null)
                {
                    _currentLoop = loop;
                    _currentSegment = seg;
                    _loopDistance = loopDist;
                    _attachedHwnd = seg.OwnerHwnd;
                    _attachedEdgeKind = seg.Kind;
                    _landingAttachedToFloor = true;
                }
                else
                {
                    _attachedHwnd = IntPtr.Zero;
                    _landingAttachedToFloor = false;
                }
            }
        }
    }

    private void TickDizzy(double dt)
    {
        _dizzyTimerSec += dt;
        double t = _dizzyTimerSec;

        if (t < 0.35)
        {
            double decay = Math.Exp(-t * 10.5) * _dizzyImpactScale;
            double wave = Math.Cos(t * 26.0);
            _squashX = 1.0 + 0.38 * decay * wave;
            _squashY = 1.0 - 0.42 * decay * wave;
        }
        else if (t > DizzyDurationSec - 0.18)
        {
            double wake = (t - (DizzyDurationSec - 0.18)) / 0.18;
            double pop = Math.Sin(wake * Math.PI);
            _squashX = 1.0 - 0.10 * pop;
            _squashY = 1.0 + 0.14 * pop;
        }
        else
        {
            _squashX = 1.0;
            _squashY = 1.0;
        }

        double swayFade = Math.Clamp(1.0 - Math.Max(0, t - 1.15) / 0.5, 0.0, 1.0);
        _visualRotationDeg = Math.Sin(t * 9.5) * 11.0 * swayFade;

        if (_dizzyTimerSec >= DizzyDurationSec)
        {
            _squashX = 1.0;
            _squashY = 1.0;
            _visualRotationDeg = 0;
            State = PetState.Crawling;

            var closest = ContourBuilder.FindClosest(_contour, _anchorX, _anchorY, _attachedHwnd, EdgeKind.Floor);
            if (closest.HasValue)
            {
                AttachTo(closest.Value.Loop, closest.Value.Segment, closest.Value.LoopDist, closest.Value.X, closest.Value.Y);
            }
            else if (!_landingAttachedToFloor)
            {
                SpawnAtRandomEdge();
            }

            ScheduleNextRandomTurn();
        }
    }

    private void EnsureOnFloorForEvent()
    {
        if (_attachedEdgeKind == EdgeKind.Floor && State != PetState.Falling && State != PetState.Dragging)
        {
            _visualRotationDeg = 0;
            _targetRotationDeg = 0;
            return;
        }

        _contour = ScanCurrentMonitorSync();
        var (floorY, loop, seg, loopDist) = ContourBuilder.FindLandingFloorBelow(_contour, _anchorX, _anchorY);
        if (loop != null && seg != null)
        {
            AttachTo(loop, seg, loopDist, Math.Clamp(_anchorX, Math.Min(seg.X1, seg.X2), Math.Max(seg.X1, seg.X2)), floorY);
        }
        else
        {
            SpawnAtRandomFloorEdge();
        }
        _visualRotationDeg = 0;
        _targetRotationDeg = 0;
    }

    private void SpawnAtRandomFloorEdge()
    {
        var floorSegs = new List<(BoundaryLoop Loop, BoundarySegment Seg)>();
        foreach (var loop in _contour.Loops)
        {
            foreach (var seg in loop.Segments)
            {
                if (seg.Kind == EdgeKind.Floor && seg.Length >= CrawlWidth)
                    floorSegs.Add((loop, seg));
            }
        }

        if (floorSegs.Count == 0)
        {
            SpawnAtRandomEdge();
            return;
        }

        double totalLen = floorSegs.Sum(x => x.Seg.Length);
        double pick = _rng.NextDouble() * totalLen;
        var chosen = floorSegs[0];
        foreach (var item in floorSegs)
        {
            if (pick <= item.Seg.Length)
            {
                chosen = item;
                break;
            }
            pick -= item.Seg.Length;
        }

        double margin = Math.Min(chosen.Seg.Length * 0.25, EventStandingHeight * 0.6);
        double local = margin + _rng.NextDouble() * Math.Max(1.0, chosen.Seg.Length - margin * 2);
        double loopDist = chosen.Seg.LoopStartDist + local;
        var (x, y) = chosen.Seg.PointAt(chosen.Seg.Length > 1e-6 ? local / chosen.Seg.Length : 0.5);
        _direction = _rng.Next(2) == 0 ? 1 : -1;
        AttachTo(chosen.Loop, chosen.Seg, loopDist, x, y);
        _visualRotationDeg = 0;
    }

    private void SpawnAtRandomEdge()
    {
        if (_contour.Loops.Count == 0)
            return;

        double totalPerimeter = _contour.Loops.Sum(l => l.TotalLength);
        double pick = _rng.NextDouble() * totalPerimeter;
        BoundaryLoop chosen = _contour.Loops[0];
        foreach (var loop in _contour.Loops)
        {
            if (pick <= loop.TotalLength)
            {
                chosen = loop;
                break;
            }
            pick -= loop.TotalLength;
        }

        double dist = _rng.NextDouble() * chosen.TotalLength;
        var (seg, _, _, x, y) = chosen.SampleAt(dist);
        _direction = _rng.Next(2) == 0 ? 1 : -1;
        AttachTo(chosen, seg, dist, x, y);
        _visualRotationDeg = seg.RotationDegrees;
    }

    private void AttachTo(BoundaryLoop loop, BoundarySegment seg, double loopDist, double x, double y)
    {
        _currentLoop = loop;
        _currentSegment = seg;
        _loopDistance = loopDist;
        _attachedHwnd = seg.OwnerHwnd;
        _attachedEdgeKind = seg.Kind;
        bool moved = Math.Abs(_anchorX - x) > 1.0 || Math.Abs(_anchorY - y) > 1.0;
        _anchorX = x;
        _anchorY = y;
        if (moved || !_activeCornerMask.HasValue)
        {
            _renderAnchorX = x;
            _renderAnchorY = y;
            _activeCornerMask = null;
        }
        _targetRotationDeg = seg.RotationDegrees;
    }

    private void ScheduleNextRandomTurn()
    {
        // Periodic probability check every 6~10s (mean 8s); at default 35% chance, mean interval is ~22.8s.
        _nextRandomTurnSec = _elapsedSec + 6.0 + _rng.NextDouble() * 4.0;
    }

    private void ScheduleNextRandomSpeed(bool immediate)
    {
        _targetRandomSpeed = 20.0 + _rng.NextDouble() * 580.0;
        if (immediate)
            _currentRandomSpeed = _targetRandomSpeed;
        _nextRandomSpeedSec = _elapsedSec + 3.5 + _rng.NextDouble() * 6.5;
    }

    public void ScheduleNextThirsty()
    {
        double minSec = _settings.ThirstyMinMinutes * 60.0;
        double maxSec = _settings.ThirstyMaxMinutes * 60.0;
        _nextThirstySec = _elapsedSec + minSec + _rng.NextDouble() * Math.Max(0, maxSec - minSec);
    }

    private static double NormalizeAngle(double deg)
    {
        double m = deg % 360.0;
        return m < 0 ? m + 360.0 : m;
    }

    private static double NormalizeSignedAngle(double deg)
    {
        return ((deg + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
    }

    private static double SlewAngle(double currentDeg, double targetDeg, double maxStepDeg)
    {
        double diff = ((targetDeg - currentDeg + 540.0) % 360.0) - 180.0;
        if (Math.Abs(diff) <= maxStepDeg)
            return NormalizeAngle(targetDeg);
        return NormalizeAngle(currentDeg + Math.Sign(diff) * maxStepDeg);
    }
}
