using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>材料坐标系选项（UI 展示；模型暂无字段，不可编辑/落库）。</summary>
public sealed record FaceCoordSysChoice(string Id, string Label);

/// <summary>
/// MIDAS 式二维属性对话框。仅平面应变：顶栏号/名称/颜色；材料为已建土材料（排除 Notes=struct）；
/// 材料坐标系/角度 UI 有、灰显（模型与 DB 尚无字段）；底栏确定/取消/适用。其它 2D 类型未做。
/// </summary>
public partial class FacePropEditorViewModel : ObservableObject
{
    public bool IsNew { get; private set; }
    public long PropId { get; private set; }
    public string Title { get; }
    public IReadOnlyList<MaterialModel> Materials { get; }
    public IReadOnlyList<FaceCoordSysChoice> CoordSysChoices { get; }

    /// <summary>顶栏号。新建为空，编辑或适用后显示模型 Id。</summary>
    public string NumberText => IsNew || PropId <= 0 ? "" : PropId.ToString(CultureInfo.InvariantCulture);

    /// <summary>顶栏颜色：按列表色板预览（与 SceneBuilder 一致），写入 <see cref="FaceProp.ColorHex"/>。</summary>
    public SolidColorBrush ColorBrush { get; private set; } = new(Colors.Gray);
    public string ColorHex { get; private set; } = "";
    private int _colorIndex;

    /// <summary>新建和编辑都可以改色；颜色写入二维属性表，树和视口共用。</summary>
    public bool CanEditColor => true;

    /// <summary>材料坐标系/角度暂无模型字段， UI 灰显。</summary>
    public bool CanEditCoordSys => false;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private MaterialModel? _material;
    [ObservableProperty] private string _coordSysId = "global";
    [ObservableProperty] private double _angleDeg;
    [ObservableProperty] private string _error = "";
    public bool Accepted { get; private set; }
    public event Action<bool>? CloseRequested;
    /// <summary>适用：校验通过后写回，不关窗。</summary>
    public event Action? ApplyRequested;

    private FacePropEditorViewModel(bool isNew, string title, IReadOnlyList<MaterialModel> materials, long propId = 0, int colorIndex = 0)
    {
        IsNew = isNew;
        Title = title;
        Materials = materials;
        PropId = propId;
        CoordSysChoices =
        [
            new("global", Loc.Get("FaceProp.Coord.Global")),
            new("angle", Loc.Get("FaceProp.Coord.Angle"))
        ];
        _colorIndex = colorIndex;
        ApplyColorIndex(colorIndex);
    }

    /// <summary>空白二维（平面应变）属性。</summary>
    public static FacePropEditorViewModel Create(IReadOnlyList<MaterialModel> materials, int ordinal, int colorIndex = 0)
    {
        return new FacePropEditorViewModel(true, Loc.Get("FaceProp.TitleNew"), materials, colorIndex: colorIndex)
        {
            Name = Loc.Get("Prop.Subtype.PlaneStrain") + ordinal,
            Material = materials.FirstOrDefault()
        };
    }

    /// <summary>编辑已有二维属性。</summary>
    public static FacePropEditorViewModel Edit(FaceProp prop, IReadOnlyList<MaterialModel> materials, int colorIndex = 0)
    {
        var vm = new FacePropEditorViewModel(false, Loc.Get("FaceProp.TitleEdit"), materials, prop.Id, colorIndex)
        {
            Name = prop.Name,
            Material = prop.MaterialId is long id ? materials.FirstOrDefault(m => m.Id == id) : null
        };
        vm.ApplyColorHexOrIndex(prop.ColorHex, colorIndex);
        return vm;
    }

    /// <summary>适用首次写入后刷新号与色板。</summary>
    public void NotifyAssignedId(long id, int colorIndex)
    {
        IsNew = false;
        PropId = id;
        _colorIndex = colorIndex;
        OnPropertyChanged(nameof(NumberText));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(CanEditColor));
    }

    [RelayCommand]
    private void CycleColor()
    {
        if (!CanEditColor) return;
        _colorIndex = (_colorIndex + 1) % Math.Max(1, ColorAssign.Palette.Length);
        ApplyColorIndex(_colorIndex);
    }

    private void ApplyColorIndex(int colorIndex)
    {
        var c = ColorAssign.ByIndex(colorIndex);
        ColorHex = ColorAssign.ToHex(c);
        ColorBrush = ColorAssign.BrushOf(c);
        OnPropertyChanged(nameof(ColorBrush));
        OnPropertyChanged(nameof(ColorHex));
    }

    /// <summary>编辑时优先用已有 FaceProp.ColorHex；缺省则回落到调色板索引。</summary>
    private void ApplyColorHexOrIndex(string? hex, int colorIndex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            ApplyColorIndex(colorIndex);
            return;
        }
        var c = ColorAssign.ParseHex(hex, ColorAssign.ByIndex(colorIndex));
        ColorHex = ColorAssign.ToHex(c);
        ColorBrush = ColorAssign.BrushOf(c);
        OnPropertyChanged(nameof(ColorBrush));
        OnPropertyChanged(nameof(ColorHex));
    }

    public static bool ShouldCommit(bool? dialogResult, FacePropEditorViewModel editor) =>
        dialogResult == true && editor.Accepted;

    /// <summary>校验名称和材料。坐标系/角度仅 UI，不导出。不分配 Id。</summary>
    public bool TryExport(out string name, out long materialId, out string error)
    {
        name = Name.Trim();
        materialId = 0;
        if (string.IsNullOrWhiteSpace(name)) { error = Loc.Get("Sec.NeedName"); return false; }
        if (Material == null) { error = Loc.Get("FaceProp.NeedMat"); return false; }
        materialId = Material.Id;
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

    private static Color PaletteColor(int index)
    {
        var p = SceneBuilder.Palette;
        if (p.Length == 0) return Colors.Gray;
        if (index < 0) index = 0;
        return p[index % p.Length];
    }
}
