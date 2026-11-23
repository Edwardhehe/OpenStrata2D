using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>
/// MIDAS 式材料参数对话框。顶栏号/名称/颜色/模型类型；页签仅「一般」「渗透性」；
/// 确定前只改草稿；<see cref="TryWrite"/> 成功才写回 <see cref="MaterialModel"/>。
/// 热学/阻尼/MC 安全结果等无本构支撑的项灰显。
/// </summary>
public partial class MaterialEditorViewModel : ObservableObject
{
    public const string ElasticType = "ElasticIsotropic";
    /// <summary>界面与库 Type=MohrCoulomb；求解走真 MohrCoulomb.dll。</summary>
    public const string MohrType = "MohrCoulomb";
    /// <summary>Hardening Soil（numgeo HS-MN-Bricks 插件）。</summary>
    public const string HardeningType = "HardeningSoil";

    public bool IsNew { get; private set; }
    public long MaterialId { get; private set; }

    public string Title { get; private set; }

    /// <summary>顶栏「号」：新建留空，编辑显示 Id。</summary>
    public string NumberText => IsNew || MaterialId <= 0 ? "" : MaterialId.ToString(CultureInfo.InvariantCulture);

    /// <summary>顶栏颜色：按调色板示意（与 SceneBuilder 一致），写入 <see cref="MaterialModel.ColorHex"/>。</summary>
    public SolidColorBrush ColorBrush { get; private set; } = new(Colors.Gray);
    public string ColorHex { get; private set; } = "";
    private int _colorIndex;

    /// <summary>新建和编辑都可以改色；颜色写入材料表，树和视口共用。</summary>
    public bool CanEditColor => true;
    /// <summary>热学参数本构未接，灰显。</summary>
    public bool CanEditThermal => false;
    /// <summary>阻尼参数本构未接，灰显。</summary>
    public bool CanEditDamping => false;
    /// <summary>MC 安全结果本构未接，灰显。</summary>
    public bool CanEditMcSafety => false;
    /// <summary>各向异性渗透未接，仅各向同性 k。</summary>
    public bool CanEditAnisoPerm => false;

    public IReadOnlyList<ModelTypeItem> ModelTypes { get; }

    [ObservableProperty] private ModelTypeItem _selectedModelType = null!;

    public bool IsPlastic { get; private set; }
    public bool IsHs { get; private set; }
    /// <summary>Type=MohrCoulomb（c、φ、ψ）。</summary>
    public bool IsMc { get; private set; }
    /// <summary>摩尔-库仑或硬化土显示 c、φ、ψ。</summary>
    public bool ShowMcStrength => IsMc || IsHs;

    /// <summary>HS 且勾选小应变时才显示 G0、γ0.7。</summary>
    public bool ShowHsSmallStrain => IsHs && UseSmallStrain;

    public string TypeLabel => SelectedModelType?.Label ?? "";

    private string _writeType;

    public IReadOnlyList<string> Families { get; } = new[] { "quad", "tri" };

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _modulus = "";
    [ObservableProperty] private string _poisson = "";
    [ObservableProperty] private string _unitWeight = "";
    [ObservableProperty] private string _cohesion = "";
    [ObservableProperty] private string _friction = "";
    [ObservableProperty] private string _dilation = "";
    [ObservableProperty] private string _k0 = "";
    [ObservableProperty] private string _permeability = "";
    [ObservableProperty] private string _elementFamily = "quad";
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private string _e50 = "";
    [ObservableProperty] private string _eoed = "";
    [ObservableProperty] private string _eur = "";
    [ObservableProperty] private string _mExp = "";
    [ObservableProperty] private string _pref = "";
    [ObservableProperty] private string _rf = "";
    [ObservableProperty] private string _ei = "";
    [ObservableProperty] private string _alpha = "";
    [ObservableProperty] private string _hpp = "";
    [ObservableProperty] private string _gamma07 = "";
    [ObservableProperty] private string _g0 = "";
    /// <summary>勾选才按小应变（才用 G0、γ0.7）。默认 false = 普通 HS。</summary>
    [ObservableProperty] private bool _useSmallStrain;
    [ObservableProperty] private string _error = "";

    // 灰显占位（不写回）
    [ObservableProperty] private string _thermalAlpha = "";
    [ObservableProperty] private string _dampingAlpha = "";
    [ObservableProperty] private string _dampingBeta = "";
    [ObservableProperty] private string _mcSafetyC = "";
    [ObservableProperty] private string _mcSafetyPhi = "";
    [ObservableProperty] private string _permKx = "";
    [ObservableProperty] private string _permKy = "";

    /// <summary>校验通过并请求关闭后为 true。取消保持 false，调用方不得写入。</summary>
    public bool Accepted { get; private set; }

    /// <summary>K0/K0nc 是否跟随 φ（HS/MC）或 ν（弹性）自动刷新；手改后为 false，清空则恢复。</summary>
    private bool _k0FollowAuto = true;
    private bool _k0Syncing;

    /// <summary>HS 显示 K0nc，其余显示 K0。</summary>
    public string K0Label => IsHs ? "K0nc" : "K0";

    /// <summary>公式提示：HS/MC 用 Jaky；弹性用 ν/(1−ν)。</summary>
    public string K0ToolTip =>
        IsHs ? Loc.Get("Mat.K0nc.Tip")
        : (IsMc || IsHs) ? Loc.Get("Mat.K0.Tip.Mc")
        : Loc.Get("Mat.K0.Tip.Elastic");

    /// <summary>面板可见的 K0/K0nc 公式提示（灰色 hint，不仅 tooltip）。</summary>
    public string K0FormulaHint
    {
        get
        {
            var formula = IsHs ? Loc.Get("Mat.K0.Formula.Hs")
                : (IsMc || IsHs) ? Loc.Get("Mat.K0.Formula.Mc")
                : Loc.Get("Mat.K0.Formula.Elastic");
            return _k0FollowAuto
                ? Loc.Get("Mat.K0.Hint.Auto", formula)
                : Loc.Get("Mat.K0.Hint.Manual", formula);
        }
    }


    public event Action<bool>? CloseRequested;
    /// <summary>适用：校验通过后请求写回但不关窗。</summary>
    public event Action? ApplyRequested;

    private MaterialEditorViewModel(bool isNew, string title, string writeType, long materialId = 0, int colorIndex = 0)
    {
        IsNew = isNew;
        Title = title;
        _writeType = writeType;
        MaterialId = materialId;
        ModelTypes = BuildModelTypes(writeType);
        SelectedModelType = ModelTypes.FirstOrDefault(t =>
            string.Equals(t.TypeKey, NormalizeTypeKey(writeType), StringComparison.OrdinalIgnoreCase))
            ?? ModelTypes[0];
        ApplyModelTypeFlags(SelectedModelType);
        _colorIndex = colorIndex;
        ApplyColorIndex(colorIndex);
    }

    public static bool IsHsType(string? type) => HardeningSoilProps.IsHs(type);

    public static MaterialEditorViewModel CreateHs(int ordinal)
    {
        return new MaterialEditorViewModel(true, Loc.Get("Mat.AddHs"), HardeningType, colorIndex: Math.Max(0, ordinal - 1))
        {
            Name = $"hs_{ordinal}",
            Modulus = SiUnit.ToKpa(90e6),
            Poisson = Fmt(0.2),
            UnitWeight = Fmt(1800),
            Cohesion = SiUnit.ToKpa(5e3),
            Friction = Fmt(25),
            Dilation = Fmt(0),
            K0 = Fmt(HardeningSoilProps.JakyK0nc(25)),
            ElementFamily = "quad",
            E50 = SiUnit.ToKpa(30e6),
            Eoed = SiUnit.ToKpa(30e6),
            Eur = SiUnit.ToKpa(90e6),
            MExp = Fmt(0.5),
            Pref = SiUnit.ToKpa(100e3),
            Rf = Fmt(0.9),
            Ei = SiUnit.ToKpa(90e6),
            Alpha = Fmt(0),
            Hpp = Fmt(0),
            Gamma07 = Fmt(1e-4),
            G0 = SiUnit.ToKpa(90e6 / (2.0 * 1.2)),
            UseSmallStrain = false
        };
    }

    public static bool IsMohr(string? type) =>
        string.Equals(type, MohrType, StringComparison.OrdinalIgnoreCase);

    /// <summary>新建弹性或塑性材料。plastic=true 时默认 MohrCoulomb。</summary>
    public static MaterialEditorViewModel Create(bool plastic, int ordinal) =>
        Create(plastic ? MohrType : ElasticType, ordinal);

    /// <summary>
    /// 按指定 Type 新建材料。MohrCoulomb、ElasticIsotropic、HardeningSoil。
    /// DruckerPrager 已移除，调用即拒绝，不改成其它本构。
    /// </summary>
    public static MaterialEditorViewModel Create(string writeType, int ordinal)
    {
        if (RemovedDruckerPrager.IsType(writeType))
            RemovedDruckerPrager.ThrowIfPresent(new[] { new MaterialModel { Name = "new", Type = RemovedDruckerPrager.TypeName } });
        var key = NormalizeTypeKey(writeType);
        var isMc = string.Equals(key, MohrType, StringComparison.OrdinalIgnoreCase);
        var title = string.Equals(key, ElasticType, StringComparison.OrdinalIgnoreCase) ? Loc.Get("Mat.AddElastic")
            : isMc ? Loc.Get("Mat.AddMc")
            : Loc.Get("Mat.AddElastic");
        var namePrefix = string.Equals(key, ElasticType, StringComparison.OrdinalIgnoreCase) ? "elastic"
            : isMc ? "mc"
            : "mat";
        var vm = new MaterialEditorViewModel(true, title, key, colorIndex: Math.Max(0, ordinal - 1))
        {
            Name = $"{namePrefix}_{ordinal}",
            Modulus = SiUnit.ToKpa(30e6),
            Poisson = Fmt(0.3),
            UnitWeight = Fmt(1800),
            ElementFamily = "quad"
        };
        if (string.Equals(key, MohrType, StringComparison.OrdinalIgnoreCase))
        {
            vm.Cohesion = SiUnit.ToKpa(20e3);
            vm.Friction = Fmt(30);
            vm.Dilation = Fmt(0);
        }
        vm._k0FollowAuto = true;
        vm.RefreshAutoK0();
        return vm;
    }

    public static MaterialEditorViewModel Edit(MaterialModel m, int colorIndex = 0)
    {
        if (IsHsType(m.Type))
        {
            var o = HardeningSoilProps.Parse(m);
            var hsVm = new MaterialEditorViewModel(false, Loc.Get("Mat.EditHs"), HardeningType, m.Id, colorIndex)
            {
                Name = m.Name,
                Modulus = SiUnit.ToKpa(m.E),
                Poisson = Fmt(m.Nu),
                UnitWeight = Fmt(m.Rho),
                Cohesion = SiUnit.ToKpa(m.C),
                Friction = Fmt(m.Phi),
                Dilation = Fmt(m.Psi),
                K0 = Fmt(m.K0),
                Permeability = Fmt(m.Permeability),
                ElementFamily = string.IsNullOrWhiteSpace(m.ElementFamily) ? "quad" : m.ElementFamily,
                Notes = m.Notes ?? "",
                E50 = SiUnit.ToKpa(HsNum(o, "E50")),
                Eoed = SiUnit.ToKpa(HsNum(o, "Eoed")),
                Eur = SiUnit.ToKpa(HsNum(o, "Eur")),
                MExp = Fmt(HsNum(o, "m")),
                Pref = SiUnit.ToKpa(HsNum(o, "pref")),
                Rf = Fmt(HsNum(o, "Rf")),
                Ei = SiUnit.ToKpa(HsNum(o, "Ei")),
                Alpha = Fmt(HsNum(o, "alpha")),
                Hpp = Fmt(HsNum(o, "Hpp")),
                Gamma07 = Fmt(HsNum(o, "gamma07")),
                G0 = SiUnit.ToKpa(HsNum(o, "G0")),
                UseSmallStrain = HardeningSoilProps.IsUseSmallStrain(o)
            };
            hsVm._k0FollowAuto = IsK0MatchingAuto(hsVm.K0, hsVm.ComputeAutoK0());
            if (hsVm._k0FollowAuto)
                hsVm.RefreshAutoK0();
            hsVm.ApplyColorHexOrIndex(m.ColorHex, colorIndex);
            return hsVm;
        }
        if (RemovedDruckerPrager.IsType(m.Type))
            RemovedDruckerPrager.ThrowIfPresent(new[] { m });
        var plastic = IsMohr(m.Type);
        var write = plastic ? MohrType : ElasticType;
        var title = !plastic ? Loc.Get("Mat.EditElastic") : Loc.Get("Mat.EditMc");
        var vm = new MaterialEditorViewModel(false, title, write, m.Id, colorIndex)
        {
            Name = m.Name,
            Modulus = SiUnit.ToKpa(m.E),
            Poisson = Fmt(m.Nu),
            UnitWeight = Fmt(m.Rho),
            K0 = Fmt(m.K0),
            Permeability = Fmt(m.Permeability),
            ElementFamily = string.IsNullOrWhiteSpace(m.ElementFamily) ? "quad" : m.ElementFamily,
            Notes = m.Notes ?? ""
        };
        if (string.Equals(write, MohrType, StringComparison.OrdinalIgnoreCase))
        {
            vm.Cohesion = SiUnit.ToKpa(m.C);
            vm.Friction = Fmt(m.Phi);
            vm.Dilation = Fmt(m.Psi);
        }
        vm._k0FollowAuto = string.IsNullOrWhiteSpace(vm.K0) || IsK0MatchingAuto(vm.K0, vm.ComputeAutoK0());
        if (vm._k0FollowAuto)
            vm.RefreshAutoK0();
        vm.ApplyColorHexOrIndex(m.ColorHex, colorIndex);
        return vm;
    }

    /// <summary>对话框结果为确定且校验已通过时才允许写回。</summary>
    public static bool ShouldCommit(bool? dialogResult, MaterialEditorViewModel editor) =>
        dialogResult == true && editor.Accepted;

    partial void OnSelectedModelTypeChanged(ModelTypeItem value)
    {
        if (value == null) return;
        ApplyModelTypeFlags(value);
        _writeType = value.TypeKey;
        Title = ResolveEditorTitle(IsNew, IsHs, _writeType);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(TypeLabel));
        OnPropertyChanged(nameof(IsPlastic));
        OnPropertyChanged(nameof(IsHs));
        OnPropertyChanged(nameof(IsMc));
        OnPropertyChanged(nameof(ShowMcStrength));
        OnPropertyChanged(nameof(ShowHsSmallStrain));
        OnPropertyChanged(nameof(K0Label));
        OnPropertyChanged(nameof(K0ToolTip));
        OnPropertyChanged(nameof(K0FormulaHint));
        if (IsMc && string.IsNullOrWhiteSpace(Cohesion))
        {
            Cohesion = SiUnit.ToKpa(20e3);
            Friction = string.IsNullOrWhiteSpace(Friction) ? Fmt(30) : Friction;
            Dilation = string.IsNullOrWhiteSpace(Dilation) ? Fmt(0) : Dilation;
        }
        if (IsHs && string.IsNullOrWhiteSpace(E50))
        {
            E50 = SiUnit.ToKpa(30e6);
            Eoed = SiUnit.ToKpa(30e6);
            Eur = string.IsNullOrWhiteSpace(Eur) ? SiUnit.ToKpa(90e6) : Eur;
            MExp = string.IsNullOrWhiteSpace(MExp) ? Fmt(0.5) : MExp;
            Pref = string.IsNullOrWhiteSpace(Pref) ? SiUnit.ToKpa(100e3) : Pref;
            Rf = string.IsNullOrWhiteSpace(Rf) ? Fmt(0.9) : Rf;
            Ei = string.IsNullOrWhiteSpace(Ei) ? SiUnit.ToKpa(90e6) : Ei;
            Alpha = string.IsNullOrWhiteSpace(Alpha) ? Fmt(0) : Alpha;
            Hpp = string.IsNullOrWhiteSpace(Hpp) ? Fmt(0) : Hpp;
            Gamma07 = string.IsNullOrWhiteSpace(Gamma07) ? Fmt(1e-4) : Gamma07;
            G0 = string.IsNullOrWhiteSpace(G0) ? SiUnit.ToKpa(90e6 / (2.0 * 1.2)) : G0;
            if (string.IsNullOrWhiteSpace(Friction))
                Friction = Fmt(25);
            if (string.IsNullOrWhiteSpace(Cohesion))
                Cohesion = SiUnit.ToKpa(5e3);
            if (string.IsNullOrWhiteSpace(Dilation))
                Dilation = Fmt(0);
        }
        if (_k0FollowAuto)
            RefreshAutoK0();
    }

    /// <summary>适用后若新建已落库，刷新顶栏号与颜色。</summary>
    public void NotifyAssignedId(long id, int colorIndex)
    {
        IsNew = false;
        MaterialId = id;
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

    [RelayCommand]
    private void Accept()
    {
        if (!Validate(out var error))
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
        if (!Validate(out var error))
        {
            Error = error;
            return;
        }
        Error = "";
        ApplyRequested?.Invoke();
    }

    /// <summary>把已通过校验的草稿写入材料。失败时不改 <paramref name="target"/>。</summary>
    public bool TryWrite(MaterialModel target)
    {
        if (!Validate(out var error))
        {
            Error = error;
            return false;
        }
        if (!TryNum(Poisson, out var nu) || !TryNum(UnitWeight, out var rho))
            return false;
        double e = 0;
        if (!IsHs)
        {
            if (!SiUnit.TryKpaRequired(Modulus, out e))
                return false;
        }
        else if (!SiUnit.TryKpaRequired(string.IsNullOrWhiteSpace(Eur) ? Modulus : Eur, out e))
            return false;
        TryOpt(K0, out var k0);
        TryOpt(Permeability, out var ksat);
        target.Name = Name.Trim();
        if (!string.IsNullOrWhiteSpace(ColorHex)) target.ColorHex = ColorHex;
        target.Rho = rho;
        target.Permeability = ksat;
        target.ElementFamily = string.IsNullOrWhiteSpace(ElementFamily) ? "quad" : ElementFamily.Trim();
        target.Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
        if (IsHs)
        {
            if (!SiUnit.TryKpaRequired(E50, out var e50) || !SiUnit.TryKpaRequired(Eoed, out var eoed)
                || !SiUnit.TryKpaRequired(Eur, out var eur) || !TryNum(MExp, out var mExp)
                || !SiUnit.TryKpaRequired(Cohesion, out var cHs) || !TryNum(Friction, out var phiHs)
                || !TryNum(Dilation, out var psiHs) || !SiUnit.TryKpaRequired(Pref, out var pref)
                || !TryNum(Rf, out var rf) || !SiUnit.TryKpaRequired(Ei, out var ei)
                || !TryNum(Alpha, out var alpha) || !TryNum(Hpp, out var hpp))
                return false;
            // 未勾选小应变：不要求用户 G0/γ0.7；Apply 时按官方 G0=Gur_ref
            double g07 = 1.0e-4;
            double g0hs = HardeningSoilProps.GurRef(eur, nu);
            if (UseSmallStrain)
            {
                if (!TryNum(Gamma07, out g07) || !SiUnit.TryKpaRequired(G0, out g0hs))
                    return false;
            }
            TryOpt(K0, out var k0nc);
            var o = HardeningSoilProps.Defaults();
            o["E50"] = e50; o["Eoed"] = eoed; o["Eur"] = eur; o["m"] = mExp;
            o["c"] = cHs; o["phi"] = phiHs; o["psi"] = psiHs; o["nu"] = nu;
            o["pref"] = pref; o["K0nc"] = k0nc ?? HardeningSoilProps.JakyK0nc(phiHs); o["Rf"] = rf; o["Ei"] = ei;
            o["alpha"] = alpha; o["Hpp"] = hpp;
            o[HardeningSoilProps.UseSmallStrainKey] = UseSmallStrain;
            o["gamma07"] = g07; o["G0"] = g0hs;
            HardeningSoilProps.ApplyToMaterial(target, o);
            target.Rho = rho;
            target.Permeability = ksat;
            target.ElementFamily = string.IsNullOrWhiteSpace(ElementFamily) ? "quad" : ElementFamily.Trim();
            target.Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
            return true;
        }
        target.Type = IsPlastic ? _writeType : ElasticType;
        target.E = e;
        target.Nu = nu;
        // 自动模式：落库留空，求解时 k0_of；手改则写入显式值
        target.K0 = _k0FollowAuto ? null : k0;
        target.PropsJson = null;
        if (IsMc && SiUnit.TryKpaRequired(Cohesion, out var c) && TryNum(Friction, out var phi) && TryNum(Dilation, out var psi))
        {
            target.C = c;
            target.Phi = phi;
            target.Psi = psi;
        }
        return true;
    }

    public bool Validate(out string error)
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            error = Loc.Get("Mat.Err.Name");
            return false;
        }
        if (IsHs)
        {
            if (!SiUnit.TryKpaRequired(string.IsNullOrWhiteSpace(Eur) ? Modulus : Eur, out var eHs) || eHs <= 0)
            {
                error = Loc.Get("Mat.Err.E");
                return false;
            }
        }
        else if (!SiUnit.TryKpaRequired(Modulus, out var e) || e <= 0)
        {
            error = Loc.Get("Mat.Err.E");
            return false;
        }
        if (!TryNum(Poisson, out var nu) || nu <= -1 || nu >= 0.5)
        {
            error = Loc.Get("Mat.Err.Nu");
            return false;
        }
        if (!TryNum(UnitWeight, out var rho) || rho <= 0)
        {
            error = Loc.Get("Mat.Err.Rho");
            return false;
        }
        if (!TryOpt(K0, out var k0))
        {
            error = Loc.Get("Mat.Err.K0");
            return false;
        }
        if (k0 is < 0)
        {
            error = Loc.Get("Mat.Err.K0Neg");
            return false;
        }
        if (!TryOpt(Permeability, out var ksat) || ksat is < 0)
        {
            error = Loc.Get("Mat.Err.K");
            return false;
        }
        if (IsMc || IsHs)
        {
            if (!SiUnit.TryKpaRequired(Cohesion, out var c) || c < 0)
            {
                error = Loc.Get("Mat.Err.C");
                return false;
            }
            if (!TryNum(Friction, out var phi) || phi < 0 || phi >= 90)
            {
                error = Loc.Get("Mat.Err.Phi");
                return false;
            }
            if (!TryNum(Dilation, out var psi) || psi < 0 || psi > phi)
            {
                error = Loc.Get("Mat.Err.Psi");
                return false;
            }
        }
        var family = string.IsNullOrWhiteSpace(ElementFamily) ? "quad" : ElementFamily.Trim();
        if (family is not ("quad" or "tri"))
        {
            error = Loc.Get("Mat.Err.Family");
            return false;
        }
        error = "";
        return true;
    }

    private void ApplyModelTypeFlags(ModelTypeItem item)
    {
        IsHs = string.Equals(item.TypeKey, HardeningType, StringComparison.OrdinalIgnoreCase);
        IsMc = string.Equals(item.TypeKey, MohrType, StringComparison.OrdinalIgnoreCase);
        IsPlastic = IsHs || IsMc;
    }

    /// <summary>模型类型下拉：弹性 / 摩尔库伦 / HardeningSoil。</summary>
    private static IReadOnlyList<ModelTypeItem> BuildModelTypes(string writeType) => new[]
    {
        new ModelTypeItem(ElasticType, Loc.Get("Mat.Type.Elastic")),
        new ModelTypeItem(MohrType, Loc.Get("Mat.Type.Mc")),
        new ModelTypeItem(HardeningType, Loc.Get("Mat.Type.Hs")),
    };

    /// <summary>按新建/编辑与 Type 解析对话框标题。</summary>
    private static string ResolveEditorTitle(bool isNew, bool isHs, string writeType)
    {
        if (isHs) return isNew ? Loc.Get("Mat.AddHs") : Loc.Get("Mat.EditHs");
        if (string.Equals(writeType, MohrType, StringComparison.OrdinalIgnoreCase))
            return isNew ? Loc.Get("Mat.AddMc") : Loc.Get("Mat.EditMc");
        return isNew ? Loc.Get("Mat.AddElastic") : Loc.Get("Mat.EditElastic");
    }

    private static string NormalizeTypeKey(string writeType)
    {
        if (RemovedDruckerPrager.IsType(writeType))
            RemovedDruckerPrager.ThrowIfPresent(new[] { new MaterialModel { Name = writeType, Type = RemovedDruckerPrager.TypeName } });
        if (string.Equals(writeType, HardeningType, StringComparison.OrdinalIgnoreCase)) return HardeningType;
        if (string.Equals(writeType, MohrType, StringComparison.OrdinalIgnoreCase)) return MohrType;
        return ElasticType;
    }

    /// <summary>按调色板索引刷新顶栏色块与 <see cref="ColorHex"/>。</summary>
    private void ApplyColorIndex(int colorIndex)
    {
        var c = ColorAssign.ByIndex(colorIndex);
        ColorHex = ColorAssign.ToHex(c);
        ColorBrush = ColorAssign.BrushOf(c);
        OnPropertyChanged(nameof(ColorBrush));
        OnPropertyChanged(nameof(ColorHex));
    }

    /// <summary>编辑时优先用已有 Material.ColorHex；缺省则回落到调色板索引。</summary>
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

    private static Color PaletteColor(int index)
    {
        var p = SceneBuilder.Palette;
        if (p.Length == 0) return Colors.Gray;
        if (index < 0) index = 0;
        return p[index % p.Length];
    }


    partial void OnUseSmallStrainChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowHsSmallStrain));
        if (value && IsHs)
        {
            if (string.IsNullOrWhiteSpace(Gamma07)) Gamma07 = Fmt(1e-4);
            if (string.IsNullOrWhiteSpace(G0))
            {
                // 草稿默认略高于 Gur，便于用户看到小应变生效；校验仍要求可解析
                if (SiUnit.TryKpaRequired(string.IsNullOrWhiteSpace(Eur) ? Modulus : Eur, out var eur)
                    && TryNum(Poisson, out var nu))
                    G0 = SiUnit.ToKpa(HardeningSoilProps.GurRef(eur, nu) * 2.5);
                else
                    G0 = SiUnit.ToKpa(90e6 / (2.0 * 1.2) * 2.5);
            }
        }
    }

    partial void OnFrictionChanged(string value)
    {
        if (_k0Syncing) return;
        if (_k0FollowAuto && (IsHs || IsMc))
            RefreshAutoK0();
    }

    partial void OnPoissonChanged(string value)
    {
        if (_k0Syncing) return;
        if (_k0FollowAuto && !IsHs && !IsMc)
            RefreshAutoK0();
    }

    partial void OnK0Changed(string value)
    {
        if (_k0Syncing) return;
        if (string.IsNullOrWhiteSpace(value))
        {
            _k0FollowAuto = true;
            RefreshAutoK0();
            OnPropertyChanged(nameof(K0FormulaHint));
            return;
        }
        var auto = ComputeAutoK0();
        if (auto is double a && IsK0MatchingAuto(value, a))
            _k0FollowAuto = true;
        else
            _k0FollowAuto = false;
        OnPropertyChanged(nameof(K0FormulaHint));
    }

    /// <summary>按当前模型计算自动 K0/K0nc；无法计算时返回 null。</summary>
    public double? ComputeAutoK0()
    {
        if (IsHs || IsMc)
        {
            if (!TryNum(Friction, out var phi)) return null;
            return HardeningSoilProps.JakyK0nc(phi);
        }
        if (!TryNum(Poisson, out var nu)) return null;
        if (nu >= 1.0 || nu <= -1.0) return null;
        var den = 1.0 - nu;
        if (Math.Abs(den) < 1e-15) return null;
        var k = nu / den;
        if (k <= 0) return 1e-12;
        if (k >= 1) return 1.0 - 1e-12;
        return k;
    }

    private void RefreshAutoK0()
    {
        var auto = ComputeAutoK0();
        _k0Syncing = true;
        try
        {
            K0 = auto is double a ? Fmt(a) : "";
        }
        finally
        {
            _k0Syncing = false;
        }
        _k0FollowAuto = true;
        OnPropertyChanged(nameof(K0FormulaHint));
    }

    private static bool IsK0MatchingAuto(string text, double? auto)
    {
        if (auto is not double a) return string.IsNullOrWhiteSpace(text);
        if (!TryNum(text, out var v)) return false;
        return Math.Abs(v - a) <= 1e-6 * Math.Max(1.0, Math.Abs(a));
    }

    private static double? HsNum(System.Text.Json.Nodes.JsonObject o, string key)
    {
        var n = o[key];
        if (n is null) return null;
        if (n is System.Text.Json.Nodes.JsonValue jv && jv.TryGetValue<double>(out var d)) return d;
        return double.TryParse(n.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : null;
    }

    private static string Fmt(double? v) =>
        v is double x ? x.ToString("0.########", CultureInfo.InvariantCulture) : "";

    private static bool TryNum(string text, out double value) =>
        NumericText.TryParse(text, out value);

    private static bool TryOpt(string text, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TryNum(text, out var x)) return false;
        value = x;
        return true;
    }

    public sealed class ModelTypeItem
    {
        public ModelTypeItem(string typeKey, string label)
        {
            TypeKey = typeKey;
            Label = label;
        }
        public string TypeKey { get; }
        public string Label { get; }
        public override string ToString() => Label;
    }
}
