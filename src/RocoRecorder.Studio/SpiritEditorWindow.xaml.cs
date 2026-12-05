using System.Windows;

namespace RocoRecorder.Studio;

public partial class SpiritEditorWindow : Window
{
    private readonly DraftSpirit _spirit;

    public SpiritEditorWindow(DraftPackage package, DraftSpirit spirit)
    {
        InitializeComponent();
        _spirit = spirit;
        IdText.Text = $"id：{spirit.Id} · 物种：{spirit.SpeciesId ?? spirit.Id} · 组内 {package.FormsOf(spirit).Count} 个形态";
        DexBox.Text = spirit.DexNo.ToString();
        NameBox.Text = spirit.Name;
        NameEnBox.Text = spirit.NameEn ?? "";
        BaseNameBox.Text = spirit.BaseName ?? "";
        FormNameBox.Text = spirit.FormName ?? "";
        SpeciesIdBox.Text = spirit.SpeciesId ?? "";
        TypesBox.Text = spirit.TypesText;
        AliasesBox.Text = spirit.AliasesText;
        HpBox.Text = spirit.Hp.ToString();
        AtkBox.Text = spirit.Atk.ToString();
        SpaBox.Text = spirit.Spa.ToString();
        DefBox.Text = spirit.Def.ToString();
        SpdBox.Text = spirit.Spd.ToString();
        SpeBox.Text = spirit.Spe.ToString();
        EvoFromBox.Text = spirit.EvolutionFrom ?? "";
        EvoToBox.Text = spirit.EvolutionTo ?? "";
        DescriptionBox.Text = spirit.Description ?? "";
        IconText.Text = string.IsNullOrWhiteSpace(spirit.Icon) ? "（无图标）" : spirit.Icon;
        TotalText.Text = $"总和：{spirit.Total}";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(DexBox.Text.Trim(), out var dexNo) || dexNo <= 0)
        {
            ErrorText.Text = "dexNo 必须是大于 0 的整数。";
            return;
        }

        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            ErrorText.Text = "名称不能为空。";
            return;
        }

        var types = DraftSpirit.SplitList(TypesBox.Text);
        if (types.Count is < 1 or > 2)
        {
            ErrorText.Text = "属性需要 1–2 个，用 / 分隔。";
            return;
        }

        if (!TryStat(HpBox, "HP", out var hp) ||
            !TryStat(AtkBox, "攻击", out var atk) ||
            !TryStat(SpaBox, "魔攻", out var spa) ||
            !TryStat(DefBox, "防御", out var def) ||
            !TryStat(SpdBox, "魔防", out var spd) ||
            !TryStat(SpeBox, "速度", out var spe))
        {
            return;
        }

        _spirit.DexNo = dexNo;
        _spirit.Name = NameBox.Text;
        _spirit.NameEn = NameEnBox.Text;
        _spirit.BaseName = BaseNameBox.Text;
        _spirit.FormName = FormNameBox.Text;
        _spirit.TypesText = TypesBox.Text;
        _spirit.AliasesText = AliasesBox.Text;
        _spirit.Hp = hp;
        _spirit.Atk = atk;
        _spirit.Spa = spa;
        _spirit.Def = def;
        _spirit.Spd = spd;
        _spirit.Spe = spe;
        _spirit.EvolutionFrom = EvoFromBox.Text;
        _spirit.EvolutionTo = EvoToBox.Text;
        _spirit.Description = DescriptionBox.Text;

        DialogResult = true;
    }

    private bool TryStat(System.Windows.Controls.TextBox box, string label, out int value)
    {
        if (!int.TryParse(box.Text.Trim(), out value) || value is < 0 or > 255)
        {
            ErrorText.Text = $"{label} 必须是 0–255 的整数。";
            return false;
        }

        return true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
