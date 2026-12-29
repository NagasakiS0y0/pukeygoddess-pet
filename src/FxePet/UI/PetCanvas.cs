using FxePet.Core;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace FxePet.UI;

/// <summary>
/// Shared frozen sprite loader and renderer used by both the desktop overlay PetCanvas
/// and the optional LiveCaptureWindow so textures are never duplicated in memory.
/// </summary>
public static class PetSpriteRenderer
{
    private static readonly BitmapSource[] CrawlFrames = LoadCrawlFrames();
    private static readonly SolidColorBrush StarFillBrush = CreateFrozenBrush(Color.FromRgb(255, 224, 92));
    private static readonly SolidColorBrush StarAltBrush = CreateFrozenBrush(Color.FromRgb(255, 168, 196));
    private static readonly SolidColorBrush DimBlackBrush = CreateFrozenBrush(Color.FromRgb(0, 0, 0));
    private static readonly SolidColorBrush LiftWhiteBrush = CreateFrozenBrush(Color.FromRgb(255, 255, 255));
    private static readonly SolidColorBrush HitboxBrush = CreateFrozenBrush(Color.FromArgb(2, 0, 0, 0));
    private static readonly Pen InkOutlinePen = CreateFrozenPen(Color.FromRgb(26, 18, 22), 1.6);
    private static readonly Pen OrbitPen = CreateFrozenPen(Color.FromArgb(150, 255, 232, 130), 1.4, dashed: true);

    private static BitmapSource[] LoadCrawlFrames()
    {
        var frames = new BitmapSource[3];
        for (int i = 0; i < 3; i++)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri($"pack://application:,,,/Assets/frame_{i}.png", UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            frames[i] = bmp;
        }
        return frames;
    }

    public static BitmapSource? ResolveFrame(PetRenderSnapshot snap, ClipLibrary? clipLibrary)
    {
        if (snap.ActiveClipId != null && clipLibrary != null)
        {
            var clip = clipLibrary.GetClip(snap.ActiveClipId);
            if (clip != null && clip.Frames.Length > 0)
            {
                return clip.Frames[Math.Clamp(snap.FrameIndex, 0, clip.Frames.Length - 1)];
            }
        }

        return CrawlFrames[Math.Clamp(snap.FrameIndex, 0, CrawlFrames.Length - 1)];
    }

    /// <summary>
    /// Renders Fan Xun'er at target local position (anchorLocalX, anchorLocalY) using the given scale (DIPs per physical px).
    /// </summary>
    public static void DrawPet(
        DrawingContext dc,
        PetRenderSnapshot snapshot,
        ClipLibrary? clipLibrary,
        double anchorLocalX,
        double anchorLocalY,
        double scaleX,
        double scaleY,
        double canvasWidth,
        double canvasHeight,
        bool expandThirstyHitbox = false)
    {
        if (!snapshot.Visible)
            return;

        BitmapSource? frame = ResolveFrame(snapshot, clipLibrary);
        if (frame == null)
            return;

        double w = snapshot.RenderWidth * scaleX;
        double h = snapshot.RenderHeight * scaleY;

        // Exclude solid window corner quadrant when rounding a protruding convex corner
        bool pushedCornerClip = false;
        if (snapshot.CornerMask is ConvexCornerMask cm && snapshot.ActiveClipId == null)
        {
            double vx = anchorLocalX + (cm.VertexX - snapshot.AnchorX) * scaleX;
            double vy = anchorLocalY + (cm.VertexY - snapshot.AnchorY) * scaleY;

            double rx0 = cm.SolidDirX < 0 ? 0.0 : vx;
            double rx1 = cm.SolidDirX < 0 ? vx : canvasWidth;
            double ry0 = cm.SolidDirY < 0 ? 0.0 : vy;
            double ry1 = cm.SolidDirY < 0 ? vy : canvasHeight;

            if (rx1 > rx0 + 0.5 && ry1 > ry0 + 0.5)
            {
                double cornerRad = Math.Max(2.0, 6.0 * Math.Min(scaleX, scaleY));
                var fullGeo = new RectangleGeometry(new Rect(0, 0, canvasWidth, canvasHeight));
                var solidGeo = new RectangleGeometry(new Rect(rx0, ry0, rx1 - rx0, ry1 - ry0), cornerRad, cornerRad);
                var excludeClip = new CombinedGeometry(GeometryCombineMode.Exclude, fullGeo, solidGeo);
                dc.PushClip(excludeClip);
                pushedCornerClip = true;
            }
        }

        dc.PushTransform(new TranslateTransform(anchorLocalX, anchorLocalY));

        if (snapshot.State == PetState.Falling)
        {
            dc.PushTransform(new RotateTransform(snapshot.RotationDeg, 0, -h * 0.5));
        }
        else if (snapshot.State == PetState.Dragging)
        {
            dc.PushTransform(new RotateTransform(snapshot.RotationDeg, 0, -h * PetController.DragPivotHeightRatio));
        }
        else
        {
            dc.PushTransform(new RotateTransform(snapshot.RotationDeg, 0, 0));
        }

        double sx = (snapshot.FlipHorizontal ? -1.0 : 1.0) * snapshot.SquashX;
        double sy = snapshot.SquashY;
        dc.PushTransform(new ScaleTransform(sx, sy, 0, 0));

        // Stable invisible clickable envelope while waiting to drink (drawn OUTSIDE PushOpacity so low opacity
        // never drops alpha=2 below hit-test threshold; disabled on LiveCaptureWindow to keep OBS capture pure).
        if (expandThirstyHitbox && snapshot.State == PetState.Thirsty)
        {
            var hitRect = new Rect(-w * 0.54, -h * 1.04, w * 1.08, h * 1.08);
            double hitRadius = Math.Min(w, h) * 0.18;
            dc.DrawRoundedRectangle(HitboxBrush, null, hitRect, hitRadius, hitRadius);
        }

        double petOpacity = Math.Clamp(snapshot.Opacity, 0.15, 1.0);
        bool pushedOpacity = petOpacity < 0.995;
        if (pushedOpacity)
        {
            dc.PushOpacity(petOpacity);
        }

        double cropRatio = Math.Clamp(snapshot.BottomCropRatio, 0.0, 0.60);
        bool isEdgeSeated = snapshot.State != PetState.Falling && snapshot.State != PetState.Dragging;
        double seatPx = isEdgeSeated ? 1.0 * scaleY : 0.0;

        if (snapshot.ActiveClipId == null && snapshot.State == PetState.Crawling)
        {
            // Keep at least a 1% bottom trim so bilinear scaling never fades the cut edge into a bright seam
            double effectiveCrop = Math.Max(cropRatio, 0.01);
            double visH = Math.Max(1.0, h * (1.0 - effectiveCrop));
            double topY = -visH + seatPx;
            var drawRect = new Rect(-w * 0.5, topY, w, h);
            dc.PushClip(new RectangleGeometry(new Rect(-w * 0.5, topY, w, visH)));
            DrawImageWithBrightness(dc, frame, drawRect, snapshot.Brightness);
            dc.Pop();
        }
        else if (snapshot.ActiveClipId != null && snapshot.State == PetState.MusicDancing)
        {
            // Trim ~2px / 1.8% off the flat bottom edge of music clips + seat 1px snug onto DWM borders
            double trimH = Math.Max(2.0 * scaleY, h * 0.018);
            double visH = Math.Max(1.0, h - trimH);
            double topY = -visH + seatPx;
            var drawRect = new Rect(-w * 0.5, topY, w, h);
            dc.PushClip(new RectangleGeometry(new Rect(-w * 0.5, topY, w, visH)));
            DrawImageWithBrightness(dc, frame, drawRect, snapshot.Brightness);
            dc.Pop();
        }
        else
        {
            var drawRect = new Rect(-w * 0.5, -h + seatPx, w, h);
            DrawImageWithBrightness(dc, frame, drawRect, snapshot.Brightness);
        }

        if (pushedOpacity)
        {
            dc.Pop(); // Opacity
        }

        dc.Pop(); // Scale
        dc.Pop(); // Rotate
        dc.Pop(); // Translate

        if (pushedCornerClip)
        {
            dc.Pop();
        }

        if (snapshot.DizzyIntensity > 0.01)
        {
            DrawDizzyStars(dc, anchorLocalX, anchorLocalY - h * 1.12, w, h, snapshot.DizzyPhaseRad, snapshot.DizzyIntensity * petOpacity);
        }
    }

    /// <summary>
    /// Hardware-composited brightness adjustment using the sprite's own alpha as an OpacityMask.
    /// Zero extra bitmap allocations, preserves 100% click-through transparent pixels, zero cost at 1.0.
    /// </summary>
    private static void DrawImageWithBrightness(DrawingContext dc, BitmapSource frame, Rect rect, double brightness)
    {
        dc.DrawImage(frame, rect);

        if (Math.Abs(brightness - 1.0) <= 0.005)
            return;

        var mask = new ImageBrush(frame) { Stretch = Stretch.Fill };
        mask.Freeze();

        if (brightness < 1.0)
        {
            double dimAlpha = Math.Clamp(1.0 - brightness, 0.0, 0.75);
            dc.PushOpacityMask(mask);
            dc.PushOpacity(dimAlpha);
            dc.DrawRectangle(DimBlackBrush, null, rect);
            dc.Pop();
            dc.Pop();
        }
        else
        {
            double liftAlpha = Math.Clamp((brightness - 1.0) * 0.65, 0.0, 0.45);
            dc.PushOpacityMask(mask);
            dc.PushOpacity(liftAlpha);
            dc.DrawRectangle(LiftWhiteBrush, null, rect);
            dc.Pop();
            dc.Pop();
        }
    }

    private static void DrawDizzyStars(
        DrawingContext dc,
        double centerX,
        double centerY,
        double petW,
        double petH,
        double phaseRad,
        double opacity)
    {
        dc.PushOpacity(opacity);

        double rx = petW * 0.38;
        double ry = petH * 0.13;

        dc.DrawEllipse(null, OrbitPen, new Point(centerX, centerY), rx, ry);

        const int starCount = 3;
        for (int i = 0; i < starCount; i++)
        {
            double angle = phaseRad + i * (Math.PI * 2.0 / starCount);
            double sx = centerX + Math.Cos(angle) * rx;
            double sy = centerY + Math.Sin(angle) * ry;

            double depthScale = 0.80 + 0.30 * ((Math.Sin(angle) + 1.0) * 0.5);
            double outerR = Math.Max(3.0, petH * 0.11) * depthScale;
            double innerR = outerR * 0.42;

            var geo = CreateStarGeometry(sx, sy, outerR, innerR, points: 4, spinRad: angle * 0.7);
            var fill = (i % 2 == 0) ? StarFillBrush : StarAltBrush;
            dc.DrawGeometry(fill, InkOutlinePen, geo);
        }

        dc.Pop();
    }

    private static StreamGeometry CreateStarGeometry(
        double cx,
        double cy,
        double outerR,
        double innerR,
        int points,
        double spinRad)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            int total = points * 2;
            for (int i = 0; i < total; i++)
            {
                double r = (i % 2 == 0) ? outerR : innerR;
                double a = spinRad + i * Math.PI / points;
                var pt = new Point(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r);
                if (i == 0)
                    ctx.BeginFigure(pt, isFilled: true, isClosed: true);
                else
                    ctx.LineTo(pt, isStroked: true, isSmoothJoin: true);
            }
        }
        geo.Freeze();
        return geo;
    }

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen CreateFrozenPen(Color c, double thickness, bool dashed = false)
    {
        var b = CreateFrozenBrush(c);
        var p = new Pen(b, thickness)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        if (dashed)
        {
            p.DashStyle = new DashStyle(new double[] { 3, 3 }, 0);
        }
        p.Freeze();
        return p;
    }
}

/// <summary>
/// Hardware-accelerated WPF visual for the desktop overlay PetWindow.
/// Transparent pixels remain 100% OS click-through.
/// </summary>
public sealed class PetCanvas : FrameworkElement
{
    // Alpha = 1/255 is visually imperceptible yet non-zero so Win32 layered-window
    // hit-testing reliably catches clicks around the fast-spinning top mid-air.
    private static readonly SolidColorBrush CatchHitBrush = CreateCatchHitBrush();

    private ClipLibrary? _clipLibrary;
    private PetRenderSnapshot? _snapshot;
    private PetRenderSnapshot? _lastRendered;
    private double _lastDpiX = -1.0;
    private double _lastDpiY = -1.0;

    private static SolidColorBrush CreateCatchHitBrush()
    {
        var b = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        b.Freeze();
        return b;
    }

    public PetCanvas()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);
    }

    public void SetClipLibrary(ClipLibrary clipLibrary)
    {
        _clipLibrary = clipLibrary;
    }

    public void ForceRedraw()
    {
        _lastRendered = null;
        _lastDpiX = -1.0;
        _lastDpiY = -1.0;
        InvalidateVisual();
    }

    public void UpdateSnapshot(PetRenderSnapshot snapshot)
    {
        _snapshot = snapshot;
        var dpi = VisualTreeHelper.GetDpi(this);
        bool dpiChanged = Math.Abs(dpi.DpiScaleX - _lastDpiX) > 0.001 ||
                          Math.Abs(dpi.DpiScaleY - _lastDpiY) > 0.001;
        if (dpiChanged || NeedsVisualRedraw(snapshot, _lastRendered))
        {
            _lastDpiX = dpi.DpiScaleX;
            _lastDpiY = dpi.DpiScaleY;
            _lastRendered = snapshot;
            InvalidateVisual();
        }
    }

    private static bool NeedsVisualRedraw(PetRenderSnapshot a, PetRenderSnapshot? b)
    {
        if (b == null) return true;
        if (a.Visible != b.Visible ||
            a.FrameIndex != b.FrameIndex ||
            a.ActiveClipId != b.ActiveClipId ||
            a.FlipHorizontal != b.FlipHorizontal ||
            a.State != b.State)
            return true;

        if (Math.Abs(a.RenderWidth - b.RenderWidth) > 0.05 ||
            Math.Abs(a.RenderHeight - b.RenderHeight) > 0.05 ||
            Math.Abs(a.BottomCropRatio - b.BottomCropRatio) > 0.001 ||
            Math.Abs(a.Brightness - b.Brightness) > 0.005 ||
            Math.Abs(a.Opacity - b.Opacity) > 0.005 ||
            Math.Abs(a.RotationDeg - b.RotationDeg) > 0.05 ||
            Math.Abs(a.SquashX - b.SquashX) > 0.002 ||
            Math.Abs(a.SquashY - b.SquashY) > 0.002 ||
            Math.Abs(a.DizzyIntensity - b.DizzyIntensity) > 0.005 ||
            (a.DizzyIntensity > 0.01 && Math.Abs(a.DizzyPhaseRad - b.DizzyPhaseRad) > 0.02))
            return true;

        if (a.CornerMask.HasValue != b.CornerMask.HasValue)
            return true;
        if (a.CornerMask.HasValue && b.CornerMask.HasValue)
        {
            var ca = a.CornerMask.Value;
            var cb = b.CornerMask.Value;
            if (Math.Abs((ca.VertexX - a.AnchorX) - (cb.VertexX - b.AnchorX)) > 0.25 ||
                Math.Abs((ca.VertexY - a.AnchorY) - (cb.VertexY - b.AnchorY)) > 0.25 ||
                ca.SolidDirX != cb.SolidDirX ||
                ca.SolidDirY != cb.SolidDirY)
                return true;
        }

        return false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_snapshot == null || !_snapshot.Visible)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double invDpiX = dpi.DpiScaleX > 0 ? 1.0 / dpi.DpiScaleX : 1.0;
        double invDpiY = dpi.DpiScaleY > 0 ? 1.0 / dpi.DpiScaleY : 1.0;
        double anchorLocalX = ActualWidth * 0.5;
        double anchorLocalY = ActualHeight * 0.5;

        if (_snapshot.State == PetState.Falling)
        {
            double w = _snapshot.RenderWidth * invDpiX;
            double h = _snapshot.RenderHeight * invDpiY;
            double maxFit = Math.Max(0.0, Math.Min(anchorLocalX, anchorLocalY - h * 0.5) - 2.0);
            double desiredRadius = Math.Max(Math.Max(w, h) * 0.88, 56.0 * Math.Min(invDpiX, invDpiY));
            double catchRadius = Math.Min(desiredRadius, maxFit);
            if (catchRadius > 1.0)
            {
                dc.DrawEllipse(
                    CatchHitBrush,
                    null,
                    new Point(anchorLocalX, anchorLocalY - h * 0.5),
                    catchRadius,
                    catchRadius);
            }
        }

        PetSpriteRenderer.DrawPet(
            dc,
            _snapshot,
            _clipLibrary,
            anchorLocalX: anchorLocalX,
            anchorLocalY: anchorLocalY,
            scaleX: invDpiX,
            scaleY: invDpiY,
            canvasWidth: ActualWidth,
            canvasHeight: ActualHeight,
            expandThirstyHitbox: true);
    }
}
