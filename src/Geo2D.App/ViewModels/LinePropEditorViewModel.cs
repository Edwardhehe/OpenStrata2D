using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>截面形状选项。</summary>
public sealed record SectionShapeChoice(string Id, string Label);

/// <summary>
/// MIDAS 式一维属性对话框。顶栏号/名称/颜色；页签仅桁架与梁；材料下拉为已建材料；
/// 截面按矩形/圆形规格映射 A/I（间距、E 写入模板）。桩/土工栅格/植入式等未做。
/// 确定前只改草稿；适用可写回而不关窗。
/// </summary>
public partial class LinePropEditorViewModel : ObservableObject
{
    public bool IsNew { get; private set; }
    public long PropId { get; private set; }
    public string Title { get; }
    public IReadOnlyList<MaterialModel> Materials { get; }
    public IReadOnlyList<SectionShapeChoice> Shapes { get; }

    /// <summary>顶栏号。新建为空，编辑或适用后显示模板 Id。</summary>
    public string NumberText => IsNew || PropId <= 0 ? "" : PropId.ToString(CultureInfo.InvariantCulture);

    /// <summary>顶栏颜色。写入模板 ColorHex，与模型树、构件线相同。</summary>
    public SolidColorBrush ColorBrush { get; private set; } = new(Colors.Gray);

    /// <summary>颜色写入一维属性表，模型树色点和构件线共用。</summary>
    public bool CanEditColor => true;
    public string ColorHex { get; private set; } = "";
    private int _colorIndex;

    /// <summary>0 桁架；1 梁。</summary>
    [ObservableProperty] private int _kindIndex;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _error = "";
    public bool Accepted { get; private set; }
    public event Action<bool>? CloseRequested;
    /// <summary>适用：校验通过后写回，不关窗。</summary>
    public event Action? ApplyRequested;

    [ObservableProperty] private MaterialModel? _trussMaterial;
    [ObservableProperty] private string _trussShape = "rect";
    // TextBox 用 string，避免 PropertyChanged 绑 double 时 "0." 被回写成 "0"
    [ObservableProperty] private string _trussB = "0.3";
    [ObservableProperty] private string _trussH = "0.5";
    [ObservableProperty] private string _trussD = "0.4";
    [ObservableProperty] private string _trussSpacing = "1";
    /// <summary>截面草图双向绑定（米）；文本可解析或草图拖拽时更新。</summary>
    [ObservableProperty] private double _trussBValue = 0.3;
    [ObservableProperty] private double _trussHValue = 0.5;
    [ObservableProperty] private double _trussDValue = 0.4;
    [ObservableProperty] private string _trussPreview = "";

    [ObservableProperty] private MaterialModel? _beamMaterial;
    [ObservableProperty] private string _beamShape = "rect";
    [ObservableProperty] private string _beamB = "0.3";
    [ObservableProperty] private string _beamH = "0.6";
    [ObservableProperty] private string _beamD = "0.5";
    [ObservableProperty] private string _beamSpacing = "1";
    [ObservableProperty] private double _beamBValue = 0.3;
    [ObservableProperty] private double _beamHValue = 0.6;
    [ObservableProperty] private double _beamDValue = 0.5;
    [ObservableProperty] private string _beamPreview = "";

    /// <summary>梁页桩土界面：bonded / spring / contact。桁架页不使用。</summary>
    [ObservableProperty] private string _interfaceKind = "bonded";
    [ObservableProperty] private string _springK = "1e7";
    [ObservableProperty] private string _contactMu = "0.4";
    /// <summary>界面 kN/m³，不是应力。</summary>
    [ObservableProperty] private string _contactKn = "1000000";
    [ObservableProperty] private string _contactKt = "100000";
    [ObservableProperty] private bool _contactIgnoreFriction = true;

    public IReadOnlyList<SectionShapeChoice> Interfaces { get; }
    public bool ShowSpring => KindIndex == 1 && string.Equals(InterfaceKind, "spring", StringComparison.OrdinalIgnoreCase);
    public bool ShowContact => KindIndex == 1 && string.Equals(InterfaceKind, "contact", StringComparison.OrdinalIgnoreCase);
    /// <summary>编辑桩或墙时留在梁页，确定后仍写回 pile/wall，不改成一般梁。</summary>
    private string _beamType = "beam";

    public bool TrussIsRect => TrussShape != "circle";
    public bool TrussIsCircle => TrussShape == "circle";
    public bool BeamIsRect => BeamShape != "circle";
    public bool BeamIsCircle => BeamShape == "circle";

    private LinePropEditorViewModel(bool isNew, string title, IReadOnlyList<MaterialModel> materials, long propId = 0, int colorIndex = 0)
    {
        IsNew = isNew;
        Title = title;
        Materials = materials;
        PropId = propId;
        Shapes =
        [
            new("rect", Loc.Get("LineProp.Rect")),
            new("circle", Loc.Get("LineProp.Circle"))
        ];
        Interfaces =
        [
            new("bonded", Loc.Get("LineProp.Iface.Bonded")),
            new("spring", Loc.Get("LineProp.Iface.Spring")),
            new("contact", Loc.Get("LineProp.Iface.Contact"))
        ];
        ApplyColorIndex(colorIndex);
    }

    /// <summary>空白一维属性，默认停在桁架页。</summary>
    public static LinePropEditorViewModel Create(IReadOnlyList<MaterialModel> materials, int colorIndex = 0)
    {
        var vm = new LinePropEditorViewModel(true, Loc.Get("LineProp.TitleNew"), materials, colorIndex: colorIndex)
        {
            Name = Loc.Get("LineProp.Truss")
        };
        vm.RefreshPreview();
        return vm;
    }

    /// <summary>按已有模板和截面填入对应页签。</summary>
    public static LinePropEditorViewModel Edit(StructTemplate template, StructSection? section, IReadOnlyList<MaterialModel> materials, int colorIndex = 0)
    {
        var vm = new LinePropEditorViewModel(false, Loc.Get("LineProp.TitleEdit"), materials, template.Id, colorIndex);
        var beam = template.Type is "beam" or "pile" or "wall";
        vm._beamType = beam ? template.Type : "beam";
        vm.KindIndex = beam ? 1 : 0;
        vm.Name = template.Name;
        var isPile = string.Equals(section?.Type, SectionLibrary.Pile, StringComparison.OrdinalIgnoreCase)
                     || (section == null && string.Equals(template.Type, "pile", StringComparison.OrdinalIgnoreCase));
        var isWall = string.Equals(section?.Type, SectionLibrary.Wall, StringComparison.OrdinalIgnoreCase)
                     || (section == null && string.Equals(template.Type, "wall", StringComparison.OrdinalIgnoreCase));
        var shape = (section?.Type == SectionLibrary.Circle || isPile) ? "circle" : "rect";
        var mat = template.MaterialId is long id ? materials.FirstOrDefault(m => m.Id == id) : null;
        if (beam)
        {
            var effSpacing = isWall
                ? 1.0
                : (section?.PerMeter == true && section.Spacing > 0
                    ? section.Spacing
                    : (template.Spacing > 0 ? template.Spacing : 1.0));
            var effB = isWall ? 1.0 : (section?.B ?? 0.3);
            var effH = isWall ? (section?.T ?? template.T ?? 0.6) : (section?.H ?? 0.6);
            var effD = isPile ? (section?.D ?? template.D ?? 0.5) : (section?.D ?? 0.5);
            vm.BeamMaterial = mat;
            vm.BeamShape = shape;
            vm.BeamSpacing = NumericText.Fmt(effSpacing);
            vm.BeamB = NumericText.Fmt(effB); vm.BeamBValue = effB;
            vm.BeamH = NumericText.Fmt(effH); vm.BeamHValue = effH;
            vm.BeamD = NumericText.Fmt(effD); vm.BeamDValue = effD;
            vm.InterfaceKind = string.IsNullOrWhiteSpace(template.Interface) ? "bonded" : template.Interface.Trim();
            if (vm.InterfaceKind.Equals("py", StringComparison.OrdinalIgnoreCase)) vm.InterfaceKind = "spring";
            vm.SpringK = NumericText.Fmt(template.K ?? 1e7);
            vm.ContactMu = NumericText.Fmt(template.ContactMu ?? ContactIds.MuDefault);
            vm.ContactKn = SiUnit.ToKnPerM3(template.ContactKn ?? ContactIds.KnDefault);
            vm.ContactKt = SiUnit.ToKnPerM3(template.ContactKt ?? ContactIds.KtDefault);
            vm.ContactIgnoreFriction = template.ContactIgnoreFrictionInit ?? true;
        }
        else
        {
            vm.TrussMaterial = mat;
            vm.TrussShape = shape;
            vm.TrussSpacing = NumericText.Fmt(template.Spacing > 0 ? template.Spacing : 1);
            vm.TrussB = NumericText.Fmt(section?.B ?? 0.3); vm.TrussBValue = section?.B ?? 0.3;
            vm.TrussH = NumericText.Fmt(section?.H ?? 0.5); vm.TrussHValue = section?.H ?? 0.5;
            vm.TrussD = NumericText.Fmt(section?.D ?? 0.4); vm.TrussDValue = section?.D ?? 0.4;
        }
        vm.ApplyColorHexOrIndex(template.ColorHex, colorIndex);
        vm.RefreshPreview();
        return vm;
    }

    /// <summary>点色块切换下一种调色板颜色。</summary>
    [RelayCommand]
    private void CycleColor()
    {
        _colorIndex = (_colorIndex + 1) % Math.Max(1, ColorAssign.Palette.Length);
        ApplyColorIndex(_colorIndex);
    }

    private void ApplyColorIndex(int colorIndex)
    {
        _colorIndex = colorIndex;
        var c = ColorAssign.ByIndex(colorIndex);
        ColorHex = ColorAssign.ToHex(c);
        ColorBrush = ColorAssign.BrushOf(c);
        OnPropertyChanged(nameof(ColorBrush));
        OnPropertyChanged(nameof(ColorHex));
    }

    private void ApplyColorHexOrIndex(string? hex, int colorIndex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            ApplyColorIndex(colorIndex);
            return;
        }
        _colorIndex = colorIndex;
        var c = ColorAssign.ParseHex(hex, ColorAssign.ByIndex(colorIndex));
        ColorHex = ColorAssign.ToHex(c);
        ColorBrush = ColorAssign.BrushOf(c);
        OnPropertyChanged(nameof(ColorBrush));
        OnPropertyChanged(nameof(ColorHex));
    }

    /// <summary>适用首次写入后刷新号与色板。</summary>
    public void NotifyAssignedId(long id, int colorIndex)
    {
        IsNew = false;
        PropId = id;
        _colorIndex = colorIndex;
        OnPropertyChanged(nameof(NumberText));
        OnPropertyChanged(nameof(IsNew));
    }

    public static bool ShouldCommit(bool? dialogResult, LinePropEditorViewModel editor) =>
        dialogResult == true && editor.Accepted;

    partial void OnTrussShapeChanged(string value)
    {
        OnPropertyChanged(nameof(TrussIsRect));
        OnPropertyChanged(nameof(TrussIsCircle));
        RefreshPreview();
    }
    partial void OnTrussBChanged(string value) { SyncSketchFromText(value, v => TrussBValue = v); RefreshPreview(); }
    partial void OnTrussHChanged(string value) { SyncSketchFromText(value, v => TrussHValue = v); RefreshPreview(); }
    partial void OnTrussDChanged(string value) { SyncSketchFromText(value, v => TrussDValue = v); RefreshPreview(); }
    partial void OnTrussSpacingChanged(string value) => RefreshPreview();
    partial void OnTrussBValueChanged(double value) { SyncTextFromSketch(value, () => TrussB, s => TrussB = s); RefreshPreview(); }
    partial void OnTrussHValueChanged(double value) { SyncTextFromSketch(value, () => TrussH, s => TrussH = s); RefreshPreview(); }
    partial void OnTrussDValueChanged(double value) { SyncTextFromSketch(value, () => TrussD, s => TrussD = s); RefreshPreview(); }
    partial void OnBeamShapeChanged(string value)
    {
        OnPropertyChanged(nameof(BeamIsRect));
        OnPropertyChanged(nameof(BeamIsCircle));
        RefreshPreview();
    }
    partial void OnBeamBChanged(string value) { SyncSketchFromText(value, v => BeamBValue = v); RefreshPreview(); }
    partial void OnBeamHChanged(string value) { SyncSketchFromText(value, v => BeamHValue = v); RefreshPreview(); }
    partial void OnBeamDChanged(string value) { SyncSketchFromText(value, v => BeamDValue = v); RefreshPreview(); }
    partial void OnBeamSpacingChanged(string value) => RefreshPreview();
    partial void OnBeamBValueChanged(double value) { SyncTextFromSketch(value, () => BeamB, s => BeamB = s); RefreshPreview(); }
    partial void OnBeamHValueChanged(double value) { SyncTextFromSketch(value, () => BeamH, s => BeamH = s); RefreshPreview(); }
    partial void OnBeamDValueChanged(double value) { SyncTextFromSketch(value, () => BeamD, s => BeamD = s); RefreshPreview(); }

    partial void OnKindIndexChanged(int value)
    {
        OnPropertyChanged(nameof(ShowSpring));
        OnPropertyChanged(nameof(ShowContact));
    }

    partial void OnInterfaceKindChanged(string value)
    {
        OnPropertyChanged(nameof(ShowSpring));
        OnPropertyChanged(nameof(ShowContact));
    }

    static void SyncSketchFromText(string text, Action<double> setValue)
    {
        if (NumericText.TryParse(text, out var v)) setValue(v);
    }

    static void SyncTextFromSketch(double value, Func<string> getText, Action<string> setText)
    {
        var cur = getText();
        // 键入中间态保留文本；草图拖拽时写回完整数字
        if (NumericText.IsIncomplete(cur)) return;
        if (NumericText.TryParse(cur, out var parsed) && Math.Abs(parsed - value) < 1e-12) return;
        setText(NumericText.Fmt(value));
    }

    /// <summary>由当前页生成截面和模板。Id / SectionId 由调用方填写。</summary>
    public bool TryExport(out StructSection section, out StructTemplate template, out string error)
    {
        var beam = KindIndex == 1;
        if (!TryDims(beam, out var b, out var h, out var d, out var spacing, out error))
        {
            section = new StructSection();
            template = new StructTemplate();
            return false;
        }
        return TryMake(
            beam ? "beam" : "truss",
            beam ? BeamShape : TrussShape,
            b, h, d, spacing,
            Name,
            (beam ? BeamMaterial : TrussMaterial)?.Id,
            (beam ? BeamMaterial : TrussMaterial)?.E ?? 30e9,
            out section, out template, out error)
            && ApplyInterface(beam, template, out error);
    }

    /// <summary>
    /// 把梁页界面写进模板。缺省只出现在文本框里，这里在确定/适用时才写入。
    /// 桁架选了接触则拒绝，并把下拉拨回粘结。
    /// </summary>
    bool ApplyInterface(bool beam, StructTemplate template, out string error)
    {
        if (!beam && string.Equals(InterfaceKind, StructInterface.Contact, StringComparison.OrdinalIgnoreCase))
        {
            InterfaceKind = StructInterface.Bonded;
            error = Loc.Get("Contact.Err.NotBeam");
            return false;
        }
        if (!beam)
        {
            template.Interface = StructInterface.Bonded;
            error = "";
            return true;
        }
        if (!StructInterface.TryCanonical(InterfaceKind, out var canon, out error))
            return false;
        template.Interface = canon;
        if (_beamType is "pile" or "wall")
        {
            template.Type = _beamType;
            template.Element = "beam";
        }
        if (canon == StructInterface.Spring)
        {
            if (!NumericText.TryParse(SpringK, out var k) || k <= 0)
            {
                error = Loc.Get("Contact.Err.KPos");
                return false;
            }
            template.K = k;
        }
        if (canon == StructInterface.Contact)
        {
            if (!NumericText.TryParse(ContactMu, out var mu))
            {
                error = Loc.Get("Contact.Err.MuNum");
                return false;
            }
            if (mu < 0)
            {
                error = Loc.Get("Contact.Err.MuNeg");
                return false;
            }
            if (!SiUnit.TryKnPerM3(ContactKn, out var kn) || kn is null or <= 0
                || !SiUnit.TryKnPerM3(ContactKt, out var kt) || kt is null or <= 0)
            {
                error = Loc.Get("Contact.Err.KPos");
                return false;
            }
            template.ContactMu = mu;
            template.ContactKn = kn;
            template.ContactKt = kt;
            template.ContactIgnoreFrictionInit = ContactIgnoreFriction;
        }
        error = "";
        return true;
    }

    /// <summary>矩形或圆形截面，折成桁架（strut）或梁模板。面积和惯性矩是单根值，间距留在模板上。</summary>
    public static bool TryMake(string kind, string shape, double b, double h, double d, double spacing, string name,
        long? materialId, double e, out StructSection section, out StructTemplate template, out string error)
    {
        section = new StructSection();
        template = new StructTemplate();
        if (string.IsNullOrWhiteSpace(name)) { error = Loc.Get("Sec.NeedName"); return false; }
        if (spacing <= 0) { error = Loc.Get("LineProp.NeedSpacing"); return false; }
        var circle = shape == "circle";
        var type = circle ? SectionLibrary.Circle : SectionLibrary.Rect;
        if (!SectionLibrary.TryCompute(type, circle ? d : null, null, circle ? null : b, circle ? null : h, 1, null, null, out var props, out error))
            return false;
        section.Name = name.Trim();
        section.Type = type;
        section.D = circle ? d : null;
        section.B = circle ? null : b;
        section.H = circle ? null : h;
        section.Spacing = 1;
        SectionLibrary.Apply(section, props);
        var beam = kind == "beam";
        template.Name = name.Trim();
        template.Type = beam ? "beam" : "strut";
        template.Element = beam ? "beam" : "truss";
        template.A = section.A;
        template.I = beam ? section.I : 0;
        template.Spacing = spacing;
        template.MaterialId = materialId;
        template.E = e > 0 ? e : 30e9;
        error = "";
        return true;
    }

    [RelayCommand]
    private void Accept()
    {
        if (!TryExport(out _, out _, out var error))
        {
            Error = error;
            return;
        }
        Error = "";
        Accepted = true;
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Apply()
    {
        if (!TryExport(out _, out _, out var error))
        {
            Error = error;
            return;
        }
        Error = "";
        ApplyRequested?.Invoke();
    }

        private void RefreshPreview()
    {
        var tB = NumericText.ParseOr(TrussB, TrussBValue);
        var tH = NumericText.ParseOr(TrussH, TrussHValue);
        var tD = NumericText.ParseOr(TrussD, TrussDValue);
        var tS = NumericText.ParseOr(TrussSpacing, 1);
        TrussPreview = PreviewText("truss", TrussShape, tB, tH, tD, tS, false);

        var bB = NumericText.ParseOr(BeamB, BeamBValue);
        var bH = NumericText.ParseOr(BeamH, BeamHValue);
        var bD = NumericText.ParseOr(BeamD, BeamDValue);
        var bS = NumericText.ParseOr(BeamSpacing, 1);
        BeamPreview = PreviewText("beam", BeamShape, bB, bH, bD, bS, true);
    }

    bool TryDims(bool beam, out double b, out double h, out double d, out double spacing, out string error)
    {
        // 确认时严格解析；键入中间态由 TextBox 字符串承载，失败交报错
        error = "";
        var shape = beam ? BeamShape : TrussShape;
        var circle = shape == "circle";
        if (!NumericText.TryParse(beam ? BeamSpacing : TrussSpacing, out spacing) || spacing <= 0)
        { b = h = d = 0; error = Loc.Get("LineProp.NeedSpacing"); return false; }
        if (circle)
        {
            b = h = 0;
            if (!NumericText.TryParse(beam ? BeamD : TrussD, out d))
            { error = Loc.Get("Prop1D.NeedD"); return false; }
            return true;
        }
        d = 0;
        // 解析失败时用 0 交给 TryMake/SectionLibrary 给出尺寸错误
        if (!NumericText.TryParse(beam ? BeamB : TrussB, out b)) b = 0;
        if (!NumericText.TryParse(beam ? BeamH : TrussH, out h)) h = 0;
        return true;
    }

    private static string PreviewText(string kind, string shape, double b, double h, double d, double spacing, bool withI)
    {
        if (!TryMake(kind, shape, b, h, d, spacing <= 0 ? 1 : spacing, "x", null, 30e9, out var sec, out var tpl, out _))
            return "—";
        var s = tpl.Spacing > 0 ? tpl.Spacing : 1;
        var a = sec.A / s;
        if (!withI) return $"A = {a:G6} m²/m";
        return $"A = {a:G6} m²/m    I = {sec.I / s:G6} m⁴/m";
    }

private static Color PaletteColor(int index)
    {
        var p = SceneBuilder.Palette;
        if (p.Length == 0) return Colors.Gray;
        if (index < 0) index = 0;
        return p[index % p.Length];
    }
}