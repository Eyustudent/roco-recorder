using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RocoRecorder.Studio;

/// <summary>E4 裁剪器：缩放/平移/去透明边，输出 256×256 PNG。</summary>
public partial class ImageCropWindow : Window
{
    private const int OutputSize = 256;

    private BitmapSource? _original;
    private BitmapSource? _source;
    private double _baseScale;
    private double _zoom = 1;
    private double _panX;
    private double _panY;
    private Point _dragStart;
    private bool _dragging;

    public ImageCropWindow(BitmapSource source, string title)
    {
        InitializeComponent();
        TitleText.Text = title;
        SourceText.Text = $"{source.PixelWidth}×{source.PixelHeight} · 输出 {OutputSize}×{OutputSize} PNG（保留透明通道）";
        _original = source;
        SetSource(source, resetView: true);
        MouseWheel += OnMouseWheel;
    }

    public BitmapSource? Result { get; private set; }

    private void SetSource(BitmapSource source, bool resetView)
    {
        _source = source;
        _baseScale = Math.Min((double)OutputSize / source.PixelWidth, (double)OutputSize / source.PixelHeight);
        CropImage.Source = source;
        CropImage.Width = source.PixelWidth * _baseScale;
        CropImage.Height = source.PixelHeight * _baseScale;
        Canvas.SetLeft(CropImage, (OutputSize - CropImage.Width) / 2);
        Canvas.SetTop(CropImage, (OutputSize - CropImage.Height) / 2);

        if (resetView)
        {
            _zoom = 1;
            _panX = 0;
            _panY = 0;
            ZoomSlider.Value = 1;
        }

        ClampPan();
        ApplyTransform();
        RenderCrop();
    }

    private void ApplyTransform()
    {
        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(_zoom, _zoom));
        group.Children.Add(new TranslateTransform(_panX, _panY));
        CropImage.RenderTransform = group;
    }

    private void ClampPan()
    {
        if (CropImage.Width <= 0 || CropImage.Height <= 0)
        {
            return;
        }

        var left = Canvas.GetLeft(CropImage);
        var top = Canvas.GetTop(CropImage);
        var width = CropImage.Width * _zoom;
        var height = CropImage.Height * _zoom;

        if (width <= OutputSize)
        {
            _panX = (OutputSize - width) / 2 - left;
        }
        else
        {
            _panX = Math.Clamp(_panX, OutputSize - width - left, -left);
        }

        if (height <= OutputSize)
        {
            _panY = (OutputSize - height) / 2 - top;
        }
        else
        {
            _panY = Math.Clamp(_panY, OutputSize - height - top, -top);
        }
    }

    private (int X, int Y, int Width, int Height) GetSourceRect()
    {
        var left = Canvas.GetLeft(CropImage) + _panX;
        var top = Canvas.GetTop(CropImage) + _panY;
        var scale = _baseScale * _zoom;

        var x = (int)Math.Round(-left / scale);
        var y = (int)Math.Round(-top / scale);
        var width = (int)Math.Round(OutputSize / scale);
        var height = (int)Math.Round(OutputSize / scale);

        var sourceWidth = _source?.PixelWidth ?? 1;
        var sourceHeight = _source?.PixelHeight ?? 1;
        x = Math.Clamp(x, 0, Math.Max(0, sourceWidth - 1));
        y = Math.Clamp(y, 0, Math.Max(0, sourceHeight - 1));
        width = Math.Clamp(width, 1, sourceWidth - x);
        height = Math.Clamp(height, 1, sourceHeight - y);
        return (x, y, width, height);
    }

    private void RenderCrop()
    {
        if (_source is null)
        {
            Result = null;
            PreviewImage.Source = null;
            return;
        }

        var rect = GetSourceRect();
        var cropped = new CroppedBitmap(_source, new Int32Rect(rect.X, rect.Y, rect.Width, rect.Height));
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(cropped, new Rect(0, 0, OutputSize, OutputSize));
        }

        var bitmap = new RenderTargetBitmap(OutputSize, OutputSize, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        Result = bitmap;
        PreviewImage.Source = bitmap;
        StatusText.Text = $"裁剪区域 {rect.Width}×{rect.Height}（源像素） · 输出 256×256";
    }

    private void OnZoomChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_source is null || CropImage is null)
        {
            return;
        }

        var newZoom = Math.Clamp(e.NewValue, 1, 4);
        if (Math.Abs(newZoom - _zoom) < 0.001)
        {
            return;
        }

        var left = Canvas.GetLeft(CropImage);
        var top = Canvas.GetTop(CropImage);
        var center = OutputSize / 2.0;
        var ratio = newZoom / _zoom;

        // 以视口中心为锚点缩放。
        _panX = center - (center - (left + _panX)) * ratio - left;
        _panY = center - (center - (top + _panY)) * ratio - top;
        _zoom = newZoom;
        ClampPan();
        ApplyTransform();
        RenderCrop();
    }

    private void OnFit(object sender, RoutedEventArgs e)
    {
        if (_source is null)
        {
            return;
        }

        _zoom = 1;
        _panX = 0;
        _panY = 0;
        ZoomSlider.Value = 1;
        ClampPan();
        ApplyTransform();
        RenderCrop();
    }

    private void OnTrimTransparent(object sender, RoutedEventArgs e)
    {
        if (_source is null)
        {
            return;
        }

        var bounds = GetAlphaBounds(_source);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            StatusText.Text = "没有检测到不透明像素，保持原图。";
            return;
        }

        if (bounds.X == 0 && bounds.Y == 0 && bounds.Width == _source.PixelWidth && bounds.Height == _source.PixelHeight)
        {
            StatusText.Text = "图片没有可裁掉的透明边。";
            return;
        }

        var trimmed = new CroppedBitmap(_source, bounds);
        trimmed.Freeze();
        SetSource(trimmed, resetView: true);
        StatusText.Text = $"已裁掉透明边：{bounds.Width}×{bounds.Height}";
    }

    private void OnViewportMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_source is null)
        {
            return;
        }

        _dragging = true;
        _dragStart = e.GetPosition(this);
        ((UIElement)sender).CaptureMouse();
    }

    private void OnViewportMouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = false;
        ((UIElement)sender).ReleaseMouseCapture();
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var point = e.GetPosition(this);
        _panX += point.X - _dragStart.X;
        _panY += point.Y - _dragStart.Y;
        _dragStart = point;
        ClampPan();
        ApplyTransform();
        RenderCrop();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_source is null)
        {
            return;
        }

        var next = Math.Clamp(ZoomSlider.Value + e.Delta / 600.0, 1, 4);
        ZoomSlider.Value = next;
        e.Handled = true;
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        RenderCrop();
        if (Result is null)
        {
            StatusText.Text = "当前裁剪区域无效。";
            return;
        }

        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private static Int32Rect GetAlphaBounds(BitmapSource source)
    {
        var converted = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);

        var minX = converted.PixelWidth;
        var minY = converted.PixelHeight;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < converted.PixelHeight; y++)
        {
            for (var x = 0; x < converted.PixelWidth; x++)
            {
                var alpha = pixels[y * stride + x * 4 + 3];
                if (alpha <= 8)
                {
                    continue;
                }

                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }

        if (maxX < minX || maxY < minY)
        {
            return new Int32Rect(0, 0, 1, 1);
        }

        return new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }
}
