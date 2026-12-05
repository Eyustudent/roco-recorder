using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace RocoRecorder.Compendium;

/// <summary>把数据包里的图标相对路径转成按显示尺寸解码的 BitmapImage（延迟到列表行实现时加载）。</summary>
public sealed class IconPathConverter : IValueConverter
{
    private static readonly Dictionary<string, BitmapImage?> SmallCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, BitmapImage?> LargeCache = new(StringComparer.OrdinalIgnoreCase);

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Load(value as string, 96);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    public static void ClearCache()
    {
        SmallCache.Clear();
        LargeCache.Clear();
    }

    public static BitmapImage? Load(string? path, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        var cache = decodeWidth <= 96 ? SmallCache : LargeCache;
        var key = decodeWidth + "|" + path;
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.DecodePixelWidth = decodeWidth;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            if (decodeWidth > 96 && cache.Count > 24)
            {
                cache.Clear();
            }

            cache[key] = bitmap;
            return bitmap;
        }
        catch (Exception)
        {
            cache[key] = null;
            return null;
        }
    }
}
