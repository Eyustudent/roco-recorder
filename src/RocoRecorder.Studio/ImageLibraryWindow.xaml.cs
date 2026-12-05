using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace RocoRecorder.Studio;

/// <summary>E4 图片库：三尺寸预览、替换、批量导入、备份恢复。</summary>
public partial class ImageLibraryWindow : Window
{
    private readonly StudioImageLibrary _library;
    private readonly Action? _imagesChanged;
    private BatchImportReport? _lastReport;

    public ImageLibraryWindow(StudioImageLibrary library, Action? imagesChanged)
    {
        InitializeComponent();
        _library = library;
        _imagesChanged = imagesChanged;
        RefreshList();
        if (_library.Entries.Count > 0)
        {
            ImageList.SelectedIndex = 0;
        }

        UpdateCount();
    }

    private void OnFilterChanged(object sender, EventArgs e)
    {
        if (ImageList is null || SearchBox is null || StatusCombo is null)
        {
            return;
        }

        RefreshList();
    }

    private void RefreshList()
    {
        var query = SearchBox.Text.Trim();
        IEnumerable<StudioImageEntry> items = _library.Entries;

        if (StatusCombo.SelectedIndex == 1)
        {
            items = items.Where(entry => entry.IsMissing);
        }
        else if (StatusCombo.SelectedIndex == 2)
        {
            items = items.Where(entry => entry.IsLowRes);
        }

        if (query.Length > 0)
        {
            items = items.Where(entry =>
                entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                entry.DexNo.ToString("000").Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        var selectedId = (ImageList.SelectedItem as StudioImageEntry)?.Id;
        var list = items.ToList();
        ImageList.ItemsSource = list;
        CountText.Text = $"{list.Count} / {_library.Entries.Count}";

        if (selectedId is not null)
        {
            var restore = list.FirstOrDefault(entry => entry.Id == selectedId);
            if (restore is not null)
            {
                ImageList.SelectedItem = restore;
            }
        }

        UpdateCount();
    }

    private void UpdateCount()
    {
        var missing = _library.Entries.Count(entry => entry.IsMissing);
        var lowRes = _library.Entries.Count(entry => entry.IsLowRes);
        CountText.Text = $"{_library.Entries.Count} 张 · 缺失 {missing} · 低清 {lowRes}";
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ImageList.SelectedItem is not StudioImageEntry entry)
        {
            DetailTitle.Text = "选择一张图标";
            DetailMeta.Text = "";
            Preview190.Source = Preview96.Source = Preview44.Source = null;
            return;
        }

        DetailTitle.Text = entry.FormLabel.Length > 0 ? $"{entry.Name}  ·  {entry.FormLabel}" : entry.Name;
        DetailMeta.Text = $"{entry.DexLabel} · {entry.Id}\n{entry.Detail}";
        UpdatePreview(entry);
    }

    private void UpdatePreview(StudioImageEntry entry)
    {
        Preview190.Source = LoadPreview(entry.FullPath, 190);
        Preview96.Source = LoadPreview(entry.FullPath, 96);
        Preview44.Source = LoadPreview(entry.FullPath, 44);
    }

    private static BitmapImage? LoadPreview(string path, int width)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.DecodePixelWidth = width;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async void OnBatchImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择包含精灵图片的文件夹",
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var confirm = MessageBox.Show(this,
            $"将用「{dialog.FolderName}」中的图片批量替换全部 {_library.Entries.Count} 个形态。\n" +
            "替换前会备份旧图；匹配不到或同名重复的会写入失败清单。是否继续？",
            "批量导入", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        BatchProgress.Visibility = Visibility.Visible;
        BatchProgress.Maximum = _library.Entries.Count;
        BatchProgress.Value = 0;
        StatusText.Text = "正在批量导入…";
        try
        {
            var progress = new Progress<(int Done, int Total, string Name)>(value =>
            {
                BatchProgress.Value = value.Done;
                BatchText.Text = $"{value.Done}/{value.Total} · {value.Name}";
            });
            var report = await Task.Run(() => _library.BatchImport(dialog.FolderName, progress));
            _lastReport = report;
            BatchText.Text = $"完成：成功 {report.Succeeded}，失败 {report.Failures.Count}";
            StatusText.Text = $"批量导入完成：扫描 {report.Scanned} 张，成功 {report.Succeeded} 张，失败 {report.Failures.Count} 项。";
            MessageBox.Show(this,
                $"批量导入完成。\n成功 {report.Succeeded} 张，失败 {report.Failures.Count} 项。\n" +
                (report.Failures.Count > 0 ? "可点“导出失败清单”查看原因。" : ""),
                "批量导入", MessageBoxButton.OK, MessageBoxImage.Information);
            RefreshList();
            _imagesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            StatusText.Text = "批量导入失败：" + ex.Message;
            MessageBox.Show(this, ex.Message, "批量导入失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BatchProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void OnReplace(object sender, RoutedEventArgs e)
    {
        if (ImageList.SelectedItem is not StudioImageEntry entry)
        {
            MessageBox.Show(this, "请先选择一张图标。", "替换图片", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = $"替换 {entry.Name} 的图标",
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.webp;*.bmp|所有文件|*.*"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var source = StudioImageLibrary.LoadBitmap(dialog.FileName);
            var crop = new ImageCropWindow(source, $"{entry.Name} · {entry.DexLabel}") { Owner = this };
            if (crop.ShowDialog() != true || crop.Result is null)
            {
                return;
            }

            var target = _library.Replace(entry, crop.Result);
            entry.Refresh();
            UpdatePreview(entry);
            StatusText.Text = $"已替换：{entry.RelativePath}（旧图已备份）";
            _imagesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "替换失败：" + ex.Message, "替换图片", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        if (ImageList.SelectedItem is not StudioImageEntry entry)
        {
            return;
        }

        if (!_library.RestoreLatest(entry))
        {
            MessageBox.Show(this, "没有找到这张图标的备份。", "恢复图片", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        entry.Refresh();
        UpdatePreview(entry);
        StatusText.Text = $"已恢复：{entry.RelativePath}";
        _imagesChanged?.Invoke();
    }

    private void OnRestoreAll(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(this, "将用最近一次备份恢复全部图标，是否继续？", "恢复全部",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        var count = _library.RestoreAllLatest();
        RefreshList();
        StatusText.Text = count > 0 ? $"已从最近备份恢复 {count} 张图片。" : "没有可用的备份。";
        _imagesChanged?.Invoke();
    }

    private void OnExportFailures(object sender, RoutedEventArgs e)
    {
        if (_lastReport is null)
        {
            MessageBox.Show(this, "还没有批量导入记录。", "导出失败清单", MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "导出失败清单",
            Filter = "文本文件|*.txt",
            FileName = $"图片导入失败清单-{DateTime.Now:yyyyMMdd-HHmmss}.txt"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        _library.ExportFailures(dialog.FileName, _lastReport);
        StatusText.Text = "已导出：" + dialog.FileName;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    public void RenderTo(string path)
    {
        var root = (FrameworkElement)Content;
        root.UpdateLayout();
        var width = Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
