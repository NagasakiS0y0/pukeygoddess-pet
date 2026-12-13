using FxePet.Core;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace FxePet.UI;

/// <summary>
/// Hardware-accelerated WPF visual rendering Fan Xun'er's crawling frames, all normalized event clips,
/// and procedural cartoon dizzy stars. Transparent pixels remain 100% OS click-through.
/// </summary>
public sealed class PetCanvas : FrameworkElement
{
    private readonly BitmapSource[] _crawlFrames;
    private ClipLibrary? _clipLibrary;
    private PetRenderSnapshot? _snapshot;

    private static readonly SolidColorBrush StarFillBrush = CreateFrozenBrush(Color.FromRgb(255, 224, 92));
    private static readonly SolidColorBrush StarAltBrush = CreateFrozenBrush(Color.FromRgb(255, 168, 196));
    private static readonly Pen InkOutlinePen = CreateFrozenPen(Color.FromRgb(26, 18, 22), 1.6);
    private static readonly Pen OrbitPen = CreateFrozenPen(Color.FromArgb(150, 255, 232, 130), 1.4, dashed: true);

    public PetCanvas()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);

        _crawlFrames = new BitmapSource[3];
        for (int i = 0; i < 3; i++)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri($"pack://application:,,,/Assets/frame_{i}.png", UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            _crawlFrames[i] = bmp;
        }
    }

    public void SetClipLibrary(ClipLibrary clipLibrary)
    {
        _clipLibrary = clipLibrary;
    }

    public void UpdateSnapshot(PetRenderSnapshot snapshot)
    {
        _snapshot = snapshot;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_snapshot == null || !_snapshot.Visible)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double dpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double dpiY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double w = _snapshot.RenderWidth / dpiX;
        double h = _snapshot.RenderHeight / dpiY;
        double cx = ActualWidth * 0.5;
        double cy = ActualHeight * 0.5;

        BitmapSource? frame = ResolveFrame(_snapshot);
        if (frame == null)
            return;

        // 1. Draw Fan Xun'er sprite anchored at bottom-center (cx, cy)
        dc.PushTransform(new TranslateTransform(cx, cy));

        if (_snapshot.State == PetState.Falling)
        {
            dc.PushTransform(new RotateTransform(_snapshot.RotationDeg, 0, -h * 0.5));
        }
        else
        {
            dc.PushTransform(new RotateTransform(_snapshot.RotationDeg, 0, 0));
        }

        double sx = (_snapshot.FlipHorizontal ? -1.0 : 1.0) * _snapshot.SquashX;
        double sy = _snapshot.SquashY;
        dc.PushTransform(new ScaleTransform(sx, sy, 0, 0));

        double cropRatio = Math.Clamp(_snapshot.BottomCropRatio, 0.0, 0.60);
        if (cropRatio > 0.001 && _snapshot.ActiveClipId == null)
        {
            // Clip off the bottom portion while preserving full head scale and keeping the cut edge flush at y = 0
            double visH = h * (1.0 - cropRatio);
            dc.PushClip(new RectangleGeometry(new Rect(-w * 0.5, -visH, w, visH)));
            dc.DrawImage(frame, new Rect(-w * 0.5, -visH, w, h));
            dc.Pop(); // Clip
        }
        else
        {
            dc.DrawImage(frame, new Rect(-w * 0.5, -h, w, h));
        }

        dc.Pop(); // Scale
        dc.Pop(); // Rotate
        dc.Pop(); // Translate

        // 2. Draw hand-drawn spinning dizzy halo & stars when dazed after landing
        if (_snapshot.DizzyIntensity > 0.01)
        {
            DrawDizzyStars(dc, cx, cy - h * 1.12, w, h, _snapshot.DizzyPhaseRad, _snapshot.DizzyIntensity);
        }
    }

    private BitmapSource? ResolveFrame(PetRenderSnapshot snap)
    {
        if (snap.ActiveClipId != null && _clipLibrary != null)
        {
            var clip = _clipLibrary.GetClip(snap.ActiveClipId);
            if (clip != null && clip.Frames.Length > 0)
            {
                return clip.Frames[Math.Clamp(snap.FrameIndex, 0, clip.Frames.Length - 1)];
            }
        }

        return _crawlFrames[Math.Clamp(snap.FrameIndex, 0, _crawlFrames.Length - 1)];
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
            double outerR = Math.Max(4.5, petH * 0.11) * depthScale;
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
