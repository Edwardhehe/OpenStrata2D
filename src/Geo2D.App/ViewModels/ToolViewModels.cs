using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;
using System.Collections.ObjectModel;

namespace Geo2D.App.ViewModels;

/// <summary>工具窗口 ViewModel 基类：持有主 VM 与共享的 DrawingController（选择集与主视口同一实例）。</summary>
public abstract class ToolViewModel : ObservableObject
{
    protected ToolViewModel(MainViewModel main) => Main = main;
    public MainViewModel Main { get; }
    public DrawingController Drawing => Main.Drawing;
}

/// <summary>
/// 网格划分窗口（GTS 式）：材料 → 属性 → 网格。先选 1D/2D，再选几何并赋属性/参数后划分。
/// 复用 FaceProp、1D 属性模板、DrawingController 赋材/网格组、AssignTemplate 与主 VM 剖分。
/// </summary>
public sealed partial class MeshToolViewModel : ToolViewModel
{
    public MeshToolViewModel(MainViewModel main) : base(main)
    {
        ElemTypeChoices =
        [
            new MeshElemTypeChoice("quad", Loc.Get("Mesh.Elem.Quad")),
            new MeshElemTypeChoice("tri", Loc.Get("Mesh.Elem.Tri")),
            new MeshElemTypeChoice("mix", Loc.Get("Mesh.Elem.Mix")),
        ];
        SelectedElemType = "quad";
        RefreshGapHint();
    }

    /// <summary>2d = divide 2D / 1d = divide 1D extract.</summary>
    [ObservableProperty] private string _mode = "2d";
    [ObservableProperty] private FaceProp? _selectedFaceProp;
    [ObservableProperty] private PropListItem? _selectedLineProp;
    [ObservableProperty] private string _hint = "";
    [ObservableProperty] private string _gapHint = "";
    [ObservableProperty] private bool _showAdvanced;
    /// <summary>1D seed: size or count.</summary>
    [ObservableProperty] private string _seedMethod = "size";
    /// <summary>2D element type id: quad / tri / mix.</summary>
    [ObservableProperty] private string _selectedElemType = "quad";
    /// <summary>1D mesh group name written to StructMember.Group on extract (create if new).</summary>
    [ObservableProperty] private string _meshGroup1DText = "";
    /// <summary>True when opened from ribbon 1D/2D button — hide mode picker &amp; advanced list.</summary>
    [ObservableProperty] private bool _modeLocked;
    Action? _targetWatchHandler;
    bool _targetWatchAttached;

    public bool Is2D => Mode == "2d";
    public bool Is1D => Mode == "1d";
    public bool SeedBySize => SeedMethod == "size";
    public bool SeedByCount => SeedMethod == "count";
    /// <summary>Show 1D/2D combo only when not locked to a ribbon button.</summary>
    public bool ShowModePicker => !ModeLocked;
    public string WindowTitle => Mode == "1d"
        ? Loc.Get("Win.Mesh.1D")
        : (ModeLocked ? Loc.Get("Win.Mesh.2D") : Loc.Get("Win.Mesh"));

    public ObservableCollection<FaceProp> FaceProps => Main.FaceProps;
    /// <summary>FaceProp combo with a leading "(none)" so 2D property stays optional.</summary>
    public ObservableCollection<FacePropChoice> FacePropChoices { get; } = new();
    /// <summary>LineProp combo with a leading "(none)" so 1D property/extract stays optional.</summary>
    public ObservableCollection<LinePropChoice> LinePropChoices { get; } = new();
    public ObservableCollection<PropListItem> LineProps { get; } = new();
    public IReadOnlyList<MeshElemTypeChoice> ElemTypeChoices { get; }

    public string TargetText
    {
        get
        {
            if (Is1D)
            {
                var n = Drawing.Selection.Count;
                return n == 0
                    ? Loc.Get("Mesh.Gts.NoTarget")
                    : Loc.Get("Mesh.Gts.TargetLines", n, string.Join(",", Drawing.Selection.Select(id => "E" + id)));
            }
            var nf = Drawing.SelectedRegions.Count;
            return nf == 0
                ? Loc.Get("Mesh.Gts.NoTarget")
                : Loc.Get("Mesh.Gts.TargetFaces", nf, string.Join(",", Drawing.SelectedRegions.Select(id => "R" + id)));
        }
    }

    partial void OnModeChanged(string value)
    {
        OnPropertyChanged(nameof(Is2D));
        OnPropertyChanged(nameof(Is1D));
        OnPropertyChanged(nameof(TargetText));
        OnPropertyChanged(nameof(WindowTitle));
        Refresh();
        Hint = value == "1d" ? Loc.Get("Mesh.Gts.Hint1D") : Loc.Get("Mesh.Gts.Hint2D");
        RefreshGapHint();
    }

    partial void OnModeLockedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowModePicker));
        OnPropertyChanged(nameof(WindowTitle));
    }

    /// <summary>Open for ribbon/menu: lock mode for 1d/2d buttons; unlock for legacy menu mesh window.</summary>
    public void PrepareOpen(string mode, bool locked)
    {
        ModeLocked = locked;
        Mode = mode is "1d" or "2d" ? mode : "2d";
        Refresh();
        Hint = Mode == "1d" ? Loc.Get("Mesh.Gts.Hint1D") : Loc.Get("Mesh.Gts.Hint2D");
        RefreshGapHint();
        AttachTargetWatch();
    }

    partial void OnSeedMethodChanged(string value)
    {
        OnPropertyChanged(nameof(SeedBySize));
        OnPropertyChanged(nameof(SeedByCount));
        if (value == "size")
            Drawing.SeedCountText = "";
        else
            Drawing.SeedSizeText = "";
    }

    partial void OnSelectedElemTypeChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        Drawing.MeshElement = value;
        RefreshGapHint();
    }

    public void Refresh()
    {
        Drawing.RefreshMeshGroups();
        Main.RefreshPropItems();
        FacePropChoices.Clear();
        FacePropChoices.Add(new FacePropChoice(null, Loc.Get("Mesh.Gts.FacePropNone")));
        foreach (var f in FaceProps)
            FacePropChoices.Add(new FacePropChoice(f, f.Name));
        LineProps.Clear();
        foreach (var p in Main.PropItems.Where(x => x.Dim == "1d"))
            LineProps.Add(p);
        LinePropChoices.Clear();
        LinePropChoices.Add(new LinePropChoice(null, Loc.Get("Mesh.Gts.LinePropNone")));
        foreach (var p in LineProps)
            LinePropChoices.Add(new LinePropChoice(p, p.Name));
        if (SelectedFaceProp != null && FaceProps.All(f => f.Id != SelectedFaceProp.Id))
            SelectedFaceProp = null;
        // FaceProp is optional for generate-face-mesh; leave null until user picks one.
        if (SelectedLineProp != null && LineProps.All(x => x.Id != SelectedLineProp.Id))
            SelectedLineProp = null;
        // LineProp is optional for generate-line-mesh; leave null until user picks one.
        if (!string.IsNullOrWhiteSpace(SelectedElemType) &&
            !DrawingController.IsMeshGlobal(Drawing.MeshElement) &&
            ElemTypeChoices.Any(c => c.Id == Drawing.MeshElement))
            SelectedElemType = Drawing.MeshElement!;
        else if (!string.IsNullOrWhiteSpace(SelectedElemType))
            Drawing.MeshElement = SelectedElemType;
        if (string.IsNullOrEmpty(Hint))
            Hint = Is1D ? Loc.Get("Mesh.Gts.Hint1D") : Loc.Get("Mesh.Gts.Hint2D");
        FillDefaultGroup(is1d: false);
        FillDefaultGroup(is1d: true);
        OnPropertyChanged(nameof(TargetText));
        RefreshGapHint();
    }

    /// <summary>
    /// 组框为空时填入下一个默认网格组名（网格组-1 / Mesh group-1 起），并放进下拉，使界面能看到该名称。
    /// 已有名称则保留，只保证它出现在下拉里。
    /// </summary>
    void FillDefaultGroup(bool is1d)
    {
        if (Main.Project == null) return;
        var current = is1d ? MeshGroup1DText : Drawing.MeshGroupText;
        if (string.IsNullOrWhiteSpace(current))
        {
            var name = MeshControlService.NextDefaultGroupName(Main.Project);
            if (is1d) MeshGroup1DText = name;
            else Drawing.MeshGroupText = name;
            current = name;
        }
        Drawing.EnsureMeshGroupChoice(current);
    }

    public void NotifyTargetChanged() => OnPropertyChanged(nameof(TargetText));

    void RefreshGapHint()
    {
        var parts = new List<string>();
        if (Is2D && string.Equals(SelectedElemType, "mix", StringComparison.OrdinalIgnoreCase))
            parts.Add(Loc.Get("Mesh.Gts.Gap.Mix"));
        GapHint = string.Join(" ", parts);
    }


    /// <summary>网格窗打开时挂接：视口点选/框选后刷新 TargetText（Selection 为 HashSet 无通知）。</summary>
    public void AttachTargetWatch()
    {
        if (_targetWatchAttached) return;
        _targetWatchHandler = NotifyTargetChanged;
        Drawing.GeomPicked += _targetWatchHandler;
        _targetWatchAttached = true;
        NotifyTargetChanged();
    }

    public void DetachTargetWatch()
    {
        if (!_targetWatchAttached) return;
        if (_targetWatchHandler != null)
            Drawing.GeomPicked -= _targetWatchHandler;
        _targetWatchHandler = null;
        _targetWatchAttached = false;
    }

    [RelayCommand]
    private void PrepareSelect()
    {
        Drawing.SetTool("Select");
        Drawing.SelectionFilter = Is1D ? SelectionFilterKind.Line : SelectionFilterKind.Face;
        Hint = Is1D ? Loc.Get("Mesh.Gts.Hint1D") : Loc.Get("Mesh.Gts.Hint2D");
        OnPropertyChanged(nameof(TargetText));
    }

    [RelayCommand]
    private void Apply2DProps() => _ = TryApply2DProps();

    /// <summary>把当前选中面的尺寸/单元/组写入工程；失败时写 Hint 并返回 false。</summary>
    private bool TryApply2DProps()
    {
        if (Main.Project == null)
        {
            Hint = Loc.Get("Dlg.NeedProject");
            return false;
        }
        if (Drawing.SelectedRegions.Count == 0)
        {
            Hint = Loc.Get("Draw.NeedFace");
            return false;
        }
        // GTS：网格组 ↔ 二维属性 ↔ 材料；FaceProp 可选，选了才把属性/材料挂到所选面。
        if (SelectedFaceProp != null)
        {
            if (SelectedFaceProp.MaterialId is not long mid)
            {
                Hint = Loc.Get("FaceProp.NeedMat");
                return false;
            }
            var propId = SelectedFaceProp.Id;
            foreach (var rid in Drawing.SelectedRegions.ToList())
            {
                var r = Main.Project.Regions.FirstOrDefault(x => x.Id == rid);
                if (r != null) r.FacePropId = propId;
            }
            Drawing.AssignSoilToSelection(mid);
        }
        Drawing.MeshElement = SelectedElemType;
        // 组框留空则先填入网格组-1（或下一个未占用名），再写入所选面，组框与模型树都能看到该名称。
        FillDefaultGroup(is1d: false);
        Drawing.ApplyFaceMesh();
        Drawing.RefreshMeshGroups();
        Main.NotifyMeshGroupsChanged();
        Hint = Drawing.LastMessage;
        OnPropertyChanged(nameof(TargetText));
        RefreshGapHint();
        return true;
    }

    [RelayCommand]
    private async Task Run2DMeshAsync()
    {
        if (Main.Project == null)
        {
            Hint = Loc.Get("Dlg.NeedProject");
            return;
        }
        if (Main.IsBusy || !Main.IsModelEditable) return;
        var sel = Drawing.SelectedRegions.ToList();
        // GTS：有选中 → MeshRegionFilter=选中面（土材料门控只查这些）；脚本写出时再 ∪ 已剖分面。无选中 → 全部一次。
        if (sel.Count > 0)
        {
            if (!TryApply2DProps()) return;
            Main.Project.MeshRegionFilter = sel.ToList();
            var batch = MeshControlService.ResolveMeshRegionIds(Main.Project, sel) ?? sel;
            Main.AppendLog($"[mesh] GTS分批：选中 {sel.Count} 面 [{string.Join(",", sel)}] → 脚本目标（含已剖分）[{string.Join(",", batch)}]");
        }
        else
        {
            Main.Project.MeshRegionFilter = null;
            FillDefaultGroup(is1d: false);
            var name = (Drawing.MeshGroupText ?? "").Trim();
            var stamped = name.Length == 0 ? 0 : Drawing.AssignGroupWhereMissing(Main.Project.Regions.Select(r => r.Id), name);
            if (stamped > 0)
            {
                Drawing.RefreshMeshGroups();
                FillDefaultGroup(is1d: false);
                Main.NotifyMeshGroupsChanged();
            }
            Main.AppendLog(stamped > 0
                ? $"[mesh] 无选中面：全部一次剖分；{stamped} 个未分组面归入「{name}」"
                : "[mesh] 无选中面：全部一次剖分");
        }
        var logMark = Main.Log.Length;
        bool completed;
        try
        {
            completed = await Main.MeshProjectAsync();
        }
        finally
        {
            if (Main.Project != null) Main.Project.MeshRegionFilter = null;
        }
        var newLog = Main.Log.Length > logMark ? Main.Log[logMark..] : "";
        if (!completed)
        {
            var errLine = newLog.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .LastOrDefault(l => l.Contains("[error]", StringComparison.OrdinalIgnoreCase));
            Hint = errLine ?? Loc.Get("Err.MeshFailed");
        }
        else
            Hint = Loc.Get("Mesh.Gts.MeshDone");
    }

    [RelayCommand]
    private void Run1DExtract()
    {
        if (Main.Project == null)
        {
            Hint = Loc.Get("Dlg.NeedProject");
            return;
        }
        if (Drawing.Selection.Count == 0)
        {
            Hint = Loc.Get("Draw.NeedLine");
            return;
        }
        if (SeedBySize)
            Drawing.SeedCountText = "";
        else
            Drawing.SeedSizeText = "";
        var hasSeed = SeedBySize
            ? !string.IsNullOrWhiteSpace(Drawing.SeedSizeText)
            : !string.IsNullOrWhiteSpace(Drawing.SeedCountText);
        // Seed size is auxiliary: edges with existing size control (HasSeed) are kept.
        if (hasSeed)
            Drawing.ApplySeedAuxiliary();
        // LineProp optional: extract only when a 1D property is chosen.
        if (SelectedLineProp != null)
        {
            FillDefaultGroup(is1d: true);
            var ok = Drawing.AssignTemplate(SelectedLineProp.Id, MeshGroup1DText);
            Drawing.RefreshMeshGroups();
            Main.NotifyMeshGroupsChanged();
            Hint = string.IsNullOrEmpty(Drawing.LastMessage)
                ? (ok ? Loc.Get("Mesh.Gts.ExtractDone") : Loc.Get("Prop1D.NeedLine"))
                : Drawing.LastMessage;
        }
        else if (hasSeed)
        {
            Hint = string.IsNullOrEmpty(Drawing.LastMessage)
                ? Loc.Get("Mesh.Gts.SeedOnlyDone")
                : Drawing.LastMessage;
            // ApplySeedAuxiliary skips edges that already have size control.
            if (Drawing.Selection.Count > 0 && Drawing.LastSeedWriteCount == 0)
                Hint = Loc.Get("Mesh.Gts.SeedSkippedExisting", Drawing.Selection.Count) + " — " + Hint;
        }
        else
        {
            Hint = Loc.Get("Mesh.Gts.NeedSeedOrProp");
        }
        OnPropertyChanged(nameof(TargetText));
        RefreshGapHint();
    }

    [RelayCommand]
    private void OpenPropertyWindow() => Main.OpenPropertyWindowCommand.Execute(null);

    [RelayCommand]
    private void OpenMaterialWindow() => Main.OpenMaterialWindowCommand.Execute(null);

    [RelayCommand]
    private void OpenSizeControl() => Main.OpenSizeControlCommand.Execute(null);
}

/// <summary>2D element type combo item (Id persisted/Gmsh; Label displayed).</summary>
public sealed record MeshElemTypeChoice(string Id, string Label);

/// <summary>FaceProp combo row; Prop=null means do not assign 2D property.</summary>
public sealed record FacePropChoice(FaceProp? Prop, string Label);

/// <summary>LineProp combo row; Prop=null means do not extract 1D / assign template.</summary>
public sealed record LinePropChoice(PropListItem? Prop, string Label);

public sealed class StructToolViewModel : ToolViewModel
{
    public StructToolViewModel(MainViewModel main) : base(main) { }
}

/// <summary>求解窗口里的一行分析工况。</summary>
public sealed partial class SolveCaseRow : ObservableObject
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string TypeLabel { get; init; } = "";
    public string Notes { get; init; } = "";
    public Action? Changed { get; init; }
    [ObservableProperty] private bool _isChecked = true;
    partial void OnIsCheckedChanged(bool value) => Changed?.Invoke();
}

/// <summary>分析求解：列出已建好的分析工况，按勾选顺序求解。</summary>
public sealed partial class AnalysisToolViewModel : ToolViewModel
{
    public AnalysisToolViewModel(MainViewModel main) : base(main) { }

    public ObservableCollection<SolveCaseRow> Cases { get; } = new();

    public bool HasCases => Cases.Count > 0;

    /// <summary>全部勾选。部分勾选时为 null。</summary>
    public bool? AllChecked
    {
        get
        {
            if (Cases.Count == 0) return false;
            if (Cases.All(c => c.IsChecked)) return true;
            if (Cases.All(c => !c.IsChecked)) return false;
            return null;
        }
        set
        {
            if (value is not bool on) return;
            foreach (var c in Cases) c.IsChecked = on;
            OnPropertyChanged();
        }
    }

    /// <summary>按当前工程重建工况列表，默认全部勾选。</summary>
    public void RefreshCases()
    {
        Cases.Clear();
        if (Main.Project == null) { NotifyList(); return; }
        foreach (var ac in Main.Project.AnalysisCases.OrderBy(c => c.Id))
        {
            var label = Main.SolutionTypeChoices.FirstOrDefault(c => c.Key == ac.SolutionType)?.Label ?? ac.SolutionType;
            Cases.Add(new SolveCaseRow
            {
                Id = ac.Id,
                Name = ac.Name,
                TypeLabel = label,
                Notes = ac.Notes ?? "",
                Changed = () => OnPropertyChanged(nameof(AllChecked))
            });
        }
        NotifyList();
    }

    void NotifyList()
    {
        OnPropertyChanged(nameof(HasCases));
        OnPropertyChanged(nameof(AllChecked));
    }

    /// <summary>对勾选的分析工况依次套用其已保存设置并求解。</summary>
    [RelayCommand]
    private async Task SolveCheckedAsync()
    {
        if (Main.Project == null || Main.IsBusy) return;
        var ids = Cases.Where(c => c.IsChecked).Select(c => c.Id).ToList();
        if (ids.Count == 0)
        {
            Main.StatusText = Loc.Get(Cases.Count == 0 ? "Solve.NeedCase" : "Solve.NeedCheck");
            return;
        }
        // 勾选求解是逐工况，不沿用命令行 --all / SolveAllCases。结束后还原。
        var restoreAll = Main.SolveAllCases;
        Main.SolveAllCases = false;
        var baseline = Main.CaptureCaseNumericsBaseline();
        try
        {
            foreach (var id in ids)
            {
                var ac = Main.Project.AnalysisCases.FirstOrDefault(c => c.Id == id);
                if (ac == null) continue;
                Main.ApplyAnalysisCase(ac, baseline);
                if (!await Main.SolveProjectAsync())
                    break;
            }
        }
        finally
        {
            Main.SolveAllCases = restoreAll;
        }
    }
}

public partial class MainViewModel
{
    private MeshToolViewModel? _meshTool;
    private StructToolViewModel? _structTool;
    private StageToolViewModel? _stageTool;
    private AnalysisToolViewModel? _analysisTool;
    public StageToolViewModel StageTool => _stageTool ??= new StageToolViewModel(this);
    public MeshToolViewModel MeshTool => _meshTool ??= new MeshToolViewModel(this);
    public StructToolViewModel StructTool => _structTool ??= new StructToolViewModel(this);
    public AnalysisToolViewModel AnalysisTool => _analysisTool ??= new AnalysisToolViewModel(this);

    bool RequireProject()
    {
        if (Project != null) return true;
        if (!Headless) System.Windows.MessageBox.Show(Loc.Get("Dlg.NeedProject"), Loc.Get("App.Name"));
        return false;
    }

    /// <summary>边界/荷载依赖 FE 目标：无网格时禁用入口并拦下（避免漂在几何上的边界）。</summary>
    bool RequireMesh()
    {
        if (HasValidFeMesh) return true;
        if (!Headless) System.Windows.MessageBox.Show(Loc.Get("Dlg.NeedMesh"), Loc.Get("App.Name"));
        return false;
    }

    bool CanOpenFeTargetDialog() => HasValidFeMesh;

    [RelayCommand]
    public void OpenMeshWindow()
    {
        if (!RequireProject()) return;
        MeshTool.PrepareOpen("2d", locked: false);
        ShowWindow?.Invoke("mesh");
    }

    /// <summary>
    /// Mesh tab direct buttons: 1d / 2d → locked compact dialog → apply refreshes mesh-group tree.
    /// </summary>
    [RelayCommand]
    public void OpenMeshDialog(string? mode)
    {
        if (!RequireProject()) return;
        mode = string.IsNullOrWhiteSpace(mode) ? "2d" : mode.Trim().ToLowerInvariant();
        if (mode is not ("1d" or "2d")) mode = "2d";
        MeshTool.PrepareOpen(mode, locked: true);
        ShowWindow?.Invoke("mesh");
    }

    /// <summary>Struct workbench UI entry removed (Analysis ribbon/menu/tree no longer open StructWindow); Sections/Templates backend kept.</summary>
    [RelayCommand]
    public void OpenStructWindow()
    {
        // no-op: do not invoke ShowWindow("struct")
    }

    [RelayCommand]
    public void OpenStageWindow()
    {
        if (!RequireProject()) return;
        // 先进入编辑上下文，再 Refresh，使 ApplyStageViewportPreview 真正写入激活集
        EnterStageEditContext();
        StageTool.Refresh();
        ShowWindow?.Invoke("stage");
    }

    private StageSetToolViewModel? _stageSetTool;
    public StageSetToolViewModel StageSetTool => _stageSetTool ??= new StageSetToolViewModel(this);

    [RelayCommand]
    public void OpenStageSetWindow()
    {
        if (!RequireProject()) return;
        var proj = Project!;
        // VM 集合为准：写回 Project 再补默认组，避免旧 Project.StageSets 把已清空的 UI 填回
        SyncStages(proj); // persist InitMethod/AnalysisMode/stages together (avoid dropping init)
        StageSetService.EnsureDefaultSet(proj);
        if (StageSets.Count == 0 && proj.StageSets.Count > 0)
        {
            foreach (var g in proj.StageSets.OrderBy(x => x.Seq)) StageSets.Add(g);
            SelectedStageSetId = proj.SelectedStageSetId;
        }
        StageSetTool.Refresh();
        ShowWindow?.Invoke("stage-set");
    }

    [RelayCommand]
    public void OpenAnalysisWindow()
    {
        if (!RequireProject()) return;
        AnalysisTool.RefreshCases();
        ShowWindow?.Invoke("analysis");
    }

    private GeometryToolViewModel? _geometryTool;
    public GeometryToolViewModel GeometryTool => _geometryTool ??= new GeometryToolViewModel(this);

    private FaceToolViewModel? _faceTool;
    public FaceToolViewModel FaceTool => _faceTool ??= new FaceToolViewModel(this);

    private SplitFaceToolViewModel? _splitFaceTool;
    public SplitFaceToolViewModel SplitFaceTool => _splitFaceTool ??= new SplitFaceToolViewModel(this);

    [RelayCommand]
    public void OpenFaceWindow()
    {
        if (!RequireProject()) return;
        FaceTool.BeginInteractive();
        ShowWindow?.Invoke("face");
    }

    [RelayCommand]
    public void OpenSplitFaceWindow()
    {
        if (!RequireProject()) return;
        SplitFaceTool.BeginInteractive();
        ShowWindow?.Invoke("split-face");
    }

    [RelayCommand]
    public void OpenMaterialWindow()
    {
        if (!RequireProject()) return;
        ShowWindow?.Invoke("material");
    }

    /// <summary>打开属性列表（一维桁架/梁、二维材料）。</summary>
    [RelayCommand]
    public void OpenPropertyWindow()
    {
        if (Project == null)
        {
            if (!Headless) System.Windows.MessageBox.Show(Loc.Get("Dlg.NeedProject"), Loc.Get("App.Name"));
            return;
        }
        RefreshPropItems();
        ShowWindow?.Invoke("props");
    }

    /// <summary>菜单兼容：打开约束小窗。</summary>
    [RelayCommand(CanExecute = nameof(CanOpenFeTargetDialog))]
    public void OpenBoundaryWindow() => OpenBcDialog("constraint");

    /// <summary>按类型打开对应边界小窗。空类型打开约束。</summary>
    [RelayCommand(CanExecute = nameof(CanOpenFeTargetDialog))]
    public void OpenBoundaryPage(string? page) =>
        OpenBcDialog(string.IsNullOrWhiteSpace(page) ? "constraint" : page.Trim());

    /// <summary>菜单兼容：打开集中力参数小窗。</summary>
    [RelayCommand(CanExecute = nameof(CanOpenFeTargetDialog))]
    public void OpenLoadWindow() => OpenLoadDialog("point_force");

    /// <summary>六种边界入口各自的工具窗键。约束、位移、节点弹簧、线弹性、水头、渗流面不共用一页。</summary>
    public static readonly string[] BoundToolKeys =
    [
        "boundary", "bound-disp", "bound-spring", "bound-line-spring", "bound-nodal-head", "bound-seepage-face",
    ];

    /// <summary>是不是边界小窗键。</summary>
    public static bool IsBoundToolKey(string? name) =>
        name != null && BoundToolKeys.Contains(name, StringComparer.Ordinal);

    /// <summary>边界入口 → 独立工具窗键。</summary>
    public static string BoundToolKey(string? mode) => mode switch
    {
        "disp" => "bound-disp",
        "spring" => "bound-spring",
        "line_spring" => "bound-line-spring",
        "nodal_head" => "bound-nodal-head",
        "seepage_face" => "bound-seepage-face",
        _ => "boundary", // constraint / fixed / fix_*
    };

    /// <summary>
    /// 关掉的是不是当前边界模式那一扇窗。后开的窗会先设好新模式再关旧窗，
    /// 只有被关窗自己的键和当前模式一致时才清 <c>BoundDialogMode</c>。
    /// </summary>
    public static bool ClosedBoundToolOwnsMode(string closedTool, string? mode) =>
        IsBoundToolKey(closedTool)
        && string.Equals(closedTool, BoundToolKey(mode), StringComparison.Ordinal);

    [RelayCommand(CanExecute = nameof(CanOpenFeTargetDialog))]
    public void OpenBcDialog(string? mode)
    {
        if (Project == null)
        {
            if (!Headless) System.Windows.MessageBox.Show(Loc.Get("Dlg.NeedProject"), Loc.Get("App.Name"));
            return;
        }
        if (!RequireMesh()) return;
        mode = string.IsNullOrWhiteSpace(mode) ? "constraint" : mode.Trim();
        // 开窗只建游离草稿（不写集合、不提交）；解除上一场拾取、清空选择、过滤器回 All
        BeginBoundDialogSession(mode);
        ShowWindow?.Invoke(BoundToolKey(mode));
    }

    /// <summary>
    /// 边界页签独立入口：point_force / point_moment / edge_pressure / prestress / gravity / body。
    /// 打开时只建游离草稿荷载（gravity 克隆已有那一条），「适用/确定」才进模型树。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenFeTargetDialog))]
    public void OpenLoadDialog(string? type)
    {
        if (Project == null)
        {
            if (!Headless) System.Windows.MessageBox.Show(Loc.Get("Dlg.NeedProject"), Loc.Get("App.Name"));
            return;
        }
        if (!RequireMesh()) return;
        type = string.IsNullOrWhiteSpace(type) ? "point_force" : type.Trim();
        // 开窗只建游离草稿（不写集合、不提交）；预应力无杆件时不开窗、不留会话
        if (!BeginLoadDialogSession(type)) return;
        ShowWindow?.Invoke("load");
    }

    /// <summary>图层窗已取消；保留命令以免旧脚本崩溃，实际改为无操作（请用 ImportDxf / ImportDxfAuto）。</summary>
    [RelayCommand]
    public void OpenDxfWindow()
    {
        AppendLog("[dxf] " + Loc.Get("Dxf.Info.NoLayerWindow"));
    }

    /// <summary>Ribbon draw buttons: pass kind for MIDAS compact draw dialog; null no longer opens Geometry/Regions window.</summary>
    [RelayCommand]
    public void OpenGeometry(string? kind)
    {
        if (!RequireProject()) return;
        if (string.IsNullOrWhiteSpace(kind))
        {
            StatusText = Loc.Get("Geom.Info.NoFullWindow");
            AppendLog("[geom] " + StatusText);
            return;
        }
        GeometryTool.Prepare(kind, null);
        ShowWindow?.Invoke("draw-geom");
    }

    /// <summary>工程树双击：按类别打开对应编辑窗口，并选中该条。几何分支只选定，不弹窗。</summary>
    [RelayCommand]
    private void EditNode(TreeNodeViewModel? node)
    {
        if (node == null || node.SelectOnly) return;
        switch (node.Category)
        {
            case "material":
                if (node.Payload is MaterialModel mat)
                {
                    var live = Materials.FirstOrDefault(m => m.Id == mat.Id) ?? mat;
                    SelectedMaterial = live;
                    BeginMaterialEdit(null, live);
                }
                break;
            case "constraint":
                var constraintMode = "constraint";
                if (node.Payload is ConstraintModel c)
                {
                    var live = Constraints.FirstOrDefault(x => x.Id == c.Id) ?? c;
                    constraintMode = DialogModeOf(live);
                    BeginBoundEditSession(live, constraintMode);
                }
                ShowWindow?.Invoke(BoundToolKey(constraintMode));
                break;
            case "seepage_bc":
                var seepMode = "nodal_head";
                if (node.Payload is SeepageBcModel sb)
                {
                    var live = SeepageBcs.FirstOrDefault(x => x.Id == sb.Id) ?? sb;
                    seepMode = string.Equals(live.Kind, "seepage_face", StringComparison.OrdinalIgnoreCase)
                        ? "seepage_face" : "nodal_head";
                    BeginSeepageEditSession(live, seepMode);
                }
                ShowWindow?.Invoke(BoundToolKey(seepMode));
                break;
            case "load":
                if (node.Payload is LoadModel l)
                {
                    var live = Loads.FirstOrDefault(x => x.Id == l.Id) ?? l;
                    BeginLoadEditSession(live);
                }
                ShowWindow?.Invoke("load");
                break;
            case "acase":
                EditAnalysisCase(node.Payload as AnalysisCaseModel);
                break;
            case "case":
                if (node.Payload is LoadCaseModel cs)
                    SelectedCase = Cases.FirstOrDefault(x => x.Id == cs.Id) ?? cs;
                // 工况/组合页只开荷载窗，不建荷载草稿：丢掉可能残留的荷载会话
                DiscardLoadSession();
                LoadDialogMode = null; // cases tab: allow type edit
                ShowWindow?.Invoke("load");
                break;
            case "combo":
                if (node.Payload is LoadComboModel cb)
                    SelectedCombo = Combos.FirstOrDefault(x => x.Id == cb.Id) ?? cb;
                DiscardLoadSession();
                LoadDialogMode = null;
                ShowWindow?.Invoke("load");
                break;
            case "meshgroup":
            case "meshctl":
            case "refine":
            case "mesh":
            case "quality":
                OpenMeshDialog("2d");
                break;
            case "section":
                if (node.Payload is StructSection sec)
                {
                    var liveSec = Sections.FirstOrDefault(s => s.Id == sec.Id) ?? sec;
                    SelectedSection = liveSec;
                    BeginSectionEdit(liveSec);
                }
                break;
            case "struct":
            case "stemplate":
                // Struct workbench UI entry removed: keep tree data, do not open StructWindow
                break;
            case "region":
            case "loop":
                // Geometry branch: select only; do not open Geometry/Regions window.
                if (node.Payload is RegionModel r)
                    SelectedRegion = Regions.FirstOrDefault(x => x.Id == r.Id) ?? r;
                if (node.Payload is GeoLoop lp)
                    SelectedRegion = Regions.FirstOrDefault(x => x.Id == lp.RegionId);
                break;
            case "gedge":
            case "gpoint":
            case "embed":
                // Same: tree selection only (SelectOnly path returns earlier).
                break;
            case "stage":
                // 施工阶段组叶子：打开该组的施工阶段管理（修改施工阶段）
                if (node.Payload is StageSetModel ss)
                {
                    var live = StageSets.FirstOrDefault(x => x.Id == ss.Id) ?? ss;
                    StageSetTool.Refresh(live);
                    StageSetTool.DefineStagesCommand.Execute(null);
                }
                break;
        }
    }
}
