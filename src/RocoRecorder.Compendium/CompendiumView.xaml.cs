using System.Windows.Controls;
using RocoRecorder.Data;

namespace RocoRecorder.Compendium;

/// <summary>T11 占位页：只显示“图鉴建设中”和当前数据包版本/状态，不实现列表。</summary>
public partial class CompendiumView : UserControl
{
    public CompendiumView()
    {
        InitializeComponent();
        Refresh();
    }

    /// <summary>当前数据版本（未加载到数据包时为“无数据（compendium@1）”）。</summary>
    public string DataVersion { get; private set; } = $"无数据（{CompendiumSchema.Version}）";

    public void Refresh()
    {
        var snapshot = CompendiumStore.Load();
        DataVersion = snapshot.DisplayVersion;
        DataVersionText.Text = "数据版本：" + snapshot.DisplayVersion;
        DataSummaryText.Text = snapshot.Summary;
        DataSourceText.Text = snapshot.SourcePath is null
            ? "状态：" + snapshot.Status
            : "状态：" + snapshot.Status + "\n来源：" + snapshot.SourcePath;
    }
}
