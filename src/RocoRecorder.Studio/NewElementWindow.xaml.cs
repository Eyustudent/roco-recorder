using System.IO;
using System.Windows;
using Microsoft.Win32;
using RocoRecorder.Compendium;

namespace RocoRecorder.Studio;

public partial class NewElementWindow : Window
{
    public LayoutItem? Result { get; private set; }

    public NewElementWindow()
    {
        InitializeComponent();
        TypeCombo.SelectedIndex = 0;
    }

    private void OnBrowseImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择图片",
            Filter = "图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp|所有文件|*.*",
        };
        if (dialog.ShowDialog(this) == true)
        {
            ImagePathBox.Text = dialog.FileName;
        }
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        var type = (TypeCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string ?? "text";
        if (!double.TryParse(WidthBox.Text, out var width) || width < 16 || width > 1200)
        {
            MessageBox.Show(this, "宽度需在 16–1200 之间。", "新建元素", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!double.TryParse(HeightBox.Text, out var height) || height < 16 || height > 2000)
        {
            MessageBox.Show(this, "高度需在 16–2000 之间。", "新建元素", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!double.TryParse(FontSizeBox.Text, out var fontSize) || fontSize < 6 || fontSize > 80)
        {
            fontSize = 14;
        }

        Result = new LayoutItem
        {
            Kind = type,
            Text = ContentBox.Text,
            X = 40,
            Y = 40,
            W = width,
            H = height,
            Z = 20,
            Background = BackgroundBox.Text,
            Foreground = ForegroundBox.Text,
            FontSize = fontSize,
            ImagePath = ImagePathBox.Text.Trim(),
            DataBinding = ContentBox.Text,
        };
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    public void RenderTo(string outputPath)
    {
        var root = (FrameworkElement)Content;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(root.ActualWidth) + 32),
            Math.Max(1, (int)Math.Ceiling(root.ActualHeight) + 32),
            96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        using var stream = File.Create(outputPath);
        encoder.Save(stream);
    }
}
