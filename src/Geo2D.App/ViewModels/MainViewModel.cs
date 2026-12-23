using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Geo2D.App.Views;
using Microsoft.Win32;

namespace Geo2D.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly ProjectDbService _db = new();
    private ProjectSessionLock? _projectLock;
    private string? _projectLockDir;
    /// <summary>上次已提交建模快照；ApplyEdits 与之比较以自动入撤销栈（因 UI 与 Project 共享对象引用）。</summary>
    private string? _historyBaseline;
    private readonly GmshMeshReader _meshReader = new();
    private readonly SceneBuilder _sceneBuilder = new();
    private readonly ScriptGenerator _scriptGen = new();
    private readonly PythonRunner _runner = new();
    private readonly DxfImportService _dxf = new();
    private readonly GeometryService _geo = new();
    private MeshGeometryData? _mesh;
    /// <summary>工程树右键显隐状态（几何/网格组/边界/荷载）。</summary>
    public ViewportVisibility Visibility { get; } = new();

    /// <summary>视口顶栏：显示 XY 栅格（默认开）。</summary>

    private ViewportColorMode _viewportColorMode = ViewportColorMode.Material;
    /// <summary>视口着色：材料 / 属性 / 网格组。</summary>
    public ViewportColorMode ViewportColorMode
    {
        get => _viewportColorMode;
        set
        {
            if (_viewportColorMode == value) return;
            _viewportColorMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ColorByMaterial));
            OnPropertyChanged(nameof(ColorByProperty));
            OnPropertyChanged(nameof(ColorByMeshGroup));
            RefreshScene(fit: false);
        }
    }
    public bool ColorByMaterial
    {
        get => ViewportColorMode == ViewportColorMode.Material;
        set { if (value) ViewportColorMode = ViewportColorMode.Material; }
    }
    public bool ColorByProperty
    {
        get => ViewportColorMode == ViewportColorMode.Property;
        set { if (value) ViewportColorMode = ViewportColorMode.Property; }
    }
    public bool ColorByMeshGroup
    {
        get => ViewportColorMode == ViewportColorMode.MeshGroup;
        set { if (value) ViewportColorMode = ViewportColorMode.MeshGroup; }
    }

    public bool ShowGrid
    {
        get => Visibility.ShowGrid;
        set { if (Visibility.ShowGrid == value) return; Visibility.ShowGrid = value; OnPropertyChanged(); RefreshScene(fit: false); }
    }
    /// <summary>视口顶栏：显示原点零点（X/Y 轴，默认关；可手动开）。</summary>
    public bool ShowOrigin
    {
        get => Visibility.ShowOrigin;
        set { if (Visibility.ShowOrigin == value) return; Visibility.ShowOrigin = value; OnPropertyChanged(); RefreshScene(fit: false); }
    }

    /// <summary>视口顶栏：显示节点编号（绑定 Visibility）。</summary>
    public bool ShowNodeNumbers
    {
        get => Visibility.ShowNodeNumbers;
        set { if (Visibility.ShowNodeNumbers == value) return; Visibility.ShowNodeNumbers = value; OnPropertyChanged(); RefreshScene(fit: false); }
    }
    /// <summary>视口顶栏：显示单元编号（1-based）。</summary>
    public bool ShowElementNumbers
    {
        get => Visibility.ShowElementNumbers;
        set { if (Visibility.ShowElementNumbers == value) return; Visibility.ShowElementNumbers = value; OnPropertyChanged(); RefreshScene(fit: false); }
    }
    [ObservableProperty] private bool _meshSearchOpen;
    [ObservableProperty] private string _meshSearchText = "";

    /// <summary>编译时嵌入的 git 短哈希（来自 AssemblyInformationalVersion）。</summary>
    private static readonly string GitShortHash = ReadGitShortHash();

    /// <summary>面向用户的产品版本号（与 csproj <c>Version</c> 一致，界面显示 0.1）。</summary>
    public static string AppVersion { get; } = ReadAppVersion();

    /// <summary>状态栏右侧版本文案，如 <c>v0.1</c>。</summary>
    public string AppVersionText { get; } = $"v{AppVersion}";

    /// <summary>从程序集 InformationalVersion（形如 0.1+abcdef…）提取 7 位短哈希。</summary>
    private static string ReadGitShortHash()
    {
        var info = AssemblyInformationalVersion();
        if (string.IsNullOrEmpty(info)) return "";
        var plus = info.IndexOf('+');
        if (plus < 0 || plus + 1 >= info.Length) return "";
        var rev = info[(plus + 1)..];
        return rev.Length <= 7 ? rev : rev[..7];
    }

    /// <summary>读取程序集 InformationalVersion 中 <c>+</c> 之前的版本，并规范为 Major.Minor（如 0.1）。</summary>
    private static string ReadAppVersion()
    {
        var info = AssemblyInformationalVersion();
        var ver = info;
        if (!string.IsNullOrEmpty(ver))
        {
            var plus = ver.IndexOf('+');
            if (plus >= 0) ver = ver[..plus];
            ver = ver.Trim();
            if (System.Version.TryParse(ver, out var parsed))
                return parsed.Build is 0 or -1
                    ? $"{parsed.Major}.{parsed.Minor}"
                    : parsed.ToString();
            if (ver.Length > 0) return ver;
        }
        return "0.1";
    }

    /// <summary>当前程序集的 InformationalVersion，可能带 git 修订后缀。</summary>
    private static string? AssemblyInformationalVersion() =>
        typeof(MainViewModel).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

    /// <summary>主窗口标题：产品名 + 版本 0.1，可选工程名与 git 短哈希。</summary>
    private static string MakeWindowTitle(string? projectFolderName)
    {
        var name = string.IsNullOrEmpty(projectFolderName)
            ? $"OpenStrata2D {AppVersion}"
            : $"OpenStrata2D {AppVersion} — {projectFolderName}";
        return string.IsNullOrEmpty(GitShortHash) ? name : $"{name} [{GitShortHash}]";
    }

    // ---- 静态选项（供 XAML ComboBox）
    public static IReadOnlyList<string> MaterialTypes { get; } = new[] { "ElasticIsotropic", "MohrCoulomb", "HardeningSoil" };
    public static IReadOnlyList<string> InterfaceTypes { get; } = new[] { "bonded", "spring", "contact" };
    public static IReadOnlyList<string> Edges { get; } = new[] { "bottom", "top", "left", "right" };
    public static IReadOnlyList<string> GeomTypes { get; } = new[] { "rectangle", "polygon", "loops" };
    public static IReadOnlyList<string> ElementTypes { get; } = new[] { "quad", "tri", "mix" };
    public static IReadOnlyList<string> RefineTargets { get; } = new[] { "edge", "region" };
    public IReadOnlyList<ChoiceItem> LayerRoleChoices => new ChoiceItem[]
    {
        new(DxfImportService.RoleIgnore, Loc.Get("Dxf.Role.Ignore")),
        new(DxfImportService.RoleSoil, Loc.Get("Dxf.Role.Soil")),
        new(DxfImportService.RoleWater, Loc.Get("Dxf.Role.Water")),
        new(DxfImportService.RoleLines, Loc.Get("Dxf.Role.Lines")),
    };

    /// <summary>交互启动的未命名空工程（尚未另存到用户选定文件夹）。</summary>
    private bool _untitled;

    /// <summary>上次保存/加载后的工程快照（UndoService.Capture），用于 IsDirty。</summary>
    private string? _cleanSnapshot;

    /// <summary>关闭流程已确认，避免 Exit→Shutdown 再触发 Closing 二次提示。</summary>
    private bool _closeConfirmed;

    [ObservableProperty] private string _windowTitle = MakeWindowTitle(null);
    [ObservableProperty] private string _statusText = Loc.Get("Status.NeedProject");
    /// <summary>状态栏右下角单位（长度 / 力 / 应力）。</summary>
    [ObservableProperty] private string _unitStatusText = UnitDisplay.Format(null);
    /// <summary>位移窗 ux/uy 旁长度单位（与 meta.units / UnitDisplay 对齐）。</summary>
    [ObservableProperty] private string _boundDispLengthUnit = "m";
    [ObservableProperty] private ProjectData? _project;

    /// <summary>已成功新建或打开工程后为 true。启动未就绪时工具栏/页签/视口交互禁用；新建/打开/关于/帮助仍可用。</summary>
    public bool IsProjectReady => Project != null;

    /// <summary>未就绪时在视口顶栏提示先新建（或打开）工程。</summary>
    public bool ShowNeedProjectBanner => !IsProjectReady;

    /// <summary>有有效 FE 网格（内存节点+单元，或 MeshMap 有节点映射）时，边界/荷载入口可点。</summary>
    public bool HasValidFeMesh
    {
        get
        {
            if (Project == null) return false;
            if (_mesh is { Nodes.Count: > 0, Elements.Count: > 0 }) return true;
            return Project.MeshMap.Any(m => m.NodeCount > 0);
        }
    }

    /// <summary>工程切换或网格生成/加载后刷新边界页签入口 CanExecute。</summary>
    public void NotifyFeTargetCommandsCanExecute()
    {
        OnPropertyChanged(nameof(HasValidFeMesh));
        OpenBcDialogCommand.NotifyCanExecuteChanged();
        OpenLoadDialogCommand.NotifyCanExecuteChanged();
        OpenBoundaryWindowCommand.NotifyCanExecuteChanged();
        OpenBoundaryPageCommand.NotifyCanExecuteChanged();
        OpenLoadWindowCommand.NotifyCanExecuteChanged();
    }

    partial void OnProjectChanged(ProjectData? value)
    {
        // 换工程：未合并的对话框工作副本不能带过去（避免按 Id 合进新工程）
        _boundSession = null;
        _loadSession = null;
        // 换工程时清空结果会话锁（结果由新工程的 LoadPost / 求解再建立）
        HasResultSession = false;
        IsResultsLocked = false;
        OnPropertyChanged(nameof(IsProjectReady));
        OnPropertyChanged(nameof(ShowNeedProjectBanner));
        OnPropertyChanged(nameof(IsModelEditable));
        OnPropertyChanged(nameof(ShowPostUi));
        OnPropertyChanged(nameof(ShowModelLockUi));
        UnlockModelCommand.NotifyCanExecuteChanged();
        LockModelCommand.NotifyCanExecuteChanged();
        MeshCommand.NotifyCanExecuteChanged();
        SolveCommand.NotifyCanExecuteChanged();
        NotifyFeTargetCommandsCanExecute();
        NotifyDrawingEditCommands();
    }

    /// <summary>求解中、结果锁定或未打开工程时，撤销/删除快捷键要跟着变灰。</summary>
    private void NotifyDrawingEditCommands()
    {
        _drawing?.NotifyUndoCanExecute();
    }
    [ObservableProperty] private SceneModel _scene = new();
    [ObservableProperty] private TreeNodeViewModel? _selectedNode;
    [ObservableProperty] private string _log = "";
    [ObservableProperty] private string _resultText = "";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MeshCommand), nameof(SolveCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenProjectCommand), nameof(OpenProjectFolderCommand), nameof(OpenRecentCommand), nameof(OpenExampleCommand))]
    [NotifyCanExecuteChangedFor(nameof(NewProjectCommand), nameof(NewRectGravityProjectCommand), nameof(SaveProjectCommand), nameof(ExitCommand))]
    private bool _isBusy;

    /// <summary>主工具条工作步：0 几何 / 1 网格 / 2 边界 / 3 分析 / 4 结果 / 5 工具。</summary>
    [ObservableProperty] private int _workTabIndex;
    /// <summary>左侧工程树底部页签：0 模型 / 1 分析 / 2 结果。</summary>
    [ObservableProperty] private int _sideTreeTabIndex;
    [ObservableProperty] private bool _showViewportHint = !RecentStore.HintDismissed;
    [ObservableProperty] private string _progressText = "";
    public ObservableCollection<string> RecentPaths { get; } = new();
    public ObservableCollection<ExampleItem> ExampleItems { get; } = new();

    // ---- 可编辑集合（双向绑定 DataGrid）
    public ObservableCollection<MaterialModel> Materials { get; } = new();
    /// <summary>可赋给面的土材料（排除 Notes=struct）。几何表下拉用。</summary>
    public ObservableCollection<MaterialModel> SoilMaterials { get; } = new();
    /// <summary>结构材料（Notes=struct），材料窗单独一页，不赋给面。</summary>
    public ObservableCollection<MaterialModel> StructMaterials { get; } = new();
    /// <summary>几何工作步状态条：线数 / 面数 / 未赋土。</summary>
    [ObservableProperty] private string _geomWorkflowText = "";
    /// <summary>已有网格组名（网格窗列表）。</summary>
    public ObservableCollection<string> MeshGroupNames { get; } = new();
    [ObservableProperty] private string? _selectedMeshGroupName;

    /// <summary>网格窗列表点选组名时，填入当前组输入框。</summary>
    partial void OnSelectedMeshGroupNameChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && _drawing != null)
            Drawing.MeshGroupText = value;
    }
    public ObservableCollection<RegionModel> Regions { get; } = new();
    public ObservableCollection<BoundaryModel> Boundaries { get; } = new();   // 旧包围盒边界（仅迁移用）
    public ObservableCollection<ConstraintModel> Constraints { get; } = new();
    /// <summary>渗流边界（节点水头/渗流面），与力学 Constraints 分开。</summary>
    public ObservableCollection<SeepageBcModel> SeepageBcs { get; } = new();
    /// <summary>渗流边界组名下拉。</summary>
    public ObservableCollection<string> SeepageGroupNames { get; } = new();
    [ObservableProperty] private SeepageBcModel? _selectedSeepageBc;
    public static IReadOnlyList<string> SeepageBcKinds { get; } = BoundaryLoadService.SeepageBcKinds;
    static List<BoundTargetKindChoice>? _seepageHeadTypeChoices;
    public static IReadOnlyList<BoundTargetKindChoice> SeepageHeadTypeChoices =>
        _seepageHeadTypeChoices ??= new List<BoundTargetKindChoice>
        {
            new("total", Loc.Get("Bound.Seepage.HeadTotal")),
            new("pressure", Loc.Get("Bound.Seepage.HeadPressure")),
        };
    public bool IsSeepageBoundMode =>
        BoundDialogMode is "nodal_head" or "seepage_face";
    public ObservableCollection<LoadCaseModel> Cases { get; } = new();
    public ObservableCollection<LoadComboModel> Combos { get; } = new();
    /// <summary>下拉：几何目标 E/P/R/*/BOX、求解目标 all/case:N/combo:N（ApplyEdits 时刷新）。</summary>
    public ObservableCollection<string> GeoTargets { get; } = new();
    /// <summary>边界组名（约束 Group），供边界窗下拉；模型树按组挂载。</summary>
    public ObservableCollection<string> ConstraintGroupNames { get; } = new();
    /// <summary>荷载组名（荷载 Group），供荷载窗下拉；模型树按组挂载。</summary>
    public ObservableCollection<string> LoadGroupNames { get; } = new();
    /// <summary>当前荷载类型过滤后的目标列表。</summary>
    public ObservableCollection<string> LoadTargets { get; } = new();
    /// <summary>当前荷载可选目标类型（随 SelectedLoad.Type 变）。</summary>
    public ObservableCollection<BoundTargetKindChoice> LoadTargetKindChoices { get; } = new();
    /// <summary>当前目标类型过滤后的目标列表（顶点 P / 节点 BOX / 线 E）。</summary>
    public ObservableCollection<string> BoundTargets { get; } = new();
    /// <summary>MIDAS 目标类型：vertex | node | line。</summary>
    ObservableCollection<BoundTargetKindChoice>? _boundTargetKindChoices;
    /// <summary>MIDAS 目标类型：vertex=几何顶点 P# / node=网格节点 BOX / line=几何线 E#。集合稳定，避免下拉 SelectedValue 失效。</summary>
    public ObservableCollection<BoundTargetKindChoice> BoundTargetKindChoices
    {
        get
        {
            if (_boundTargetKindChoices == null)
            {
                _boundTargetKindChoices = new ObservableCollection<BoundTargetKindChoice>
                {
                    new("vertex", Loc.Get("Bound.TargetKind.Vertex")),
                    new("node", Loc.Get("Bound.TargetKind.Node")),
                    new("line", Loc.Get("Bound.TargetKind.Line")),
                };
            }
            return _boundTargetKindChoices;
        }
    }
    bool _syncingBoundTarget;
    public ObservableCollection<string> SolveTargets { get; } = new();
    public ObservableCollection<long> CaseIds { get; } = new();
    public static IReadOnlyList<string> ConstraintTypes { get; } = BoundaryLoadService.ConstraintTypes;
    public static IReadOnlyList<string> LoadTypes { get; } = BoundaryLoadService.LoadTypes;
    public static IReadOnlyList<string> LoadDirections { get; } = BoundaryLoadService.Directions;
    [ObservableProperty] private string _solveTarget = "all";
    [ObservableProperty] private ConstraintModel? _selectedConstraint;
    [ObservableProperty] private string _boundTargetKind = "line";
    public bool ShowBoundBox => string.Equals(BoundTargetKind, "node", StringComparison.OrdinalIgnoreCase);

    /// <summary>边界/渗流窗「选择目标」按钮文案：未武装拾取=选择目标；武装且已有选中=已选择 x 个目标。</summary>
    public string BoundSelectTargetText
    {
        get
        {
            if (!IsTargetPickArmed) return Loc.Get("Bound.SelectTarget");
            var n = CountBoundViewportSelection();
            return n > 0 ? Loc.Get("Bound.SelectTarget.Selected", n) : Loc.Get("Bound.SelectTarget");
        }
    }

    /// <summary>荷载窗「选择目标」按钮文案：未武装拾取=选择目标；武装且已有选中=已选择 x 个目标。</summary>
    public string LoadSelectTargetText
    {
        get
        {
            if (!IsTargetPickArmed) return Loc.Get("Load.SelectTarget");
            var n = CountLoadViewportSelection();
            return n > 0 ? Loc.Get("Load.SelectTarget.Selected", n) : Loc.Get("Load.SelectTarget");
        }
    }

    public bool ShowLoadBox => string.Equals(LoadTargetKind, "node", StringComparison.OrdinalIgnoreCase);
    [ObservableProperty] private LoadModel? _selectedLoad;
    [ObservableProperty] private string _loadTargetKind = "line";
    /// <summary>边界小窗模式：constraint / disp / fixed / …；位移模式锁定类型。</summary>
    [ObservableProperty] private string? _boundDialogMode;

    /// <summary>
    /// 边界对话框会话：游离工作副本（克隆）。点「适用/确定」才合并进集合；
    /// 取消/关窗直接丢弃，绝不删除已入库的行。
    /// </summary>
    private sealed class BoundaryDialogSession
    {
        /// <summary>true = 渗流边界（SeepageBcs）；false = 力学约束（Constraints）。</summary>
        public bool IsSeepage { get; set; }
        /// <summary>发起会话的工具窗键（boundary / bound-line-spring / …）；关窗时按此认领。</summary>
        public string ToolKey { get; init; } = "";
        /// <summary>true = 新建草稿（集合里还没有对应行）；合并后置 false。</summary>
        public bool IsNew { get; set; }
        /// <summary>约束工作副本。</summary>
        public ConstraintModel? Constraint { get; set; }
        /// <summary>渗流边界工作副本。</summary>
        public SeepageBcModel? Seepage { get; set; }
    }

    /// <summary>荷载对话框会话：游离工作副本（克隆），适用才合并进 Loads，取消丢弃。</summary>
    private sealed class LoadDialogSession
    {
        /// <summary>发起会话的工具窗键（固定为 load）；关窗时按此认领。</summary>
        public string ToolKey { get; init; } = "";
        /// <summary>true = 新建草稿；合并后置 false。</summary>
        public bool IsNew { get; set; }
        /// <summary>荷载工作副本。</summary>
        public LoadModel Load { get; init; } = new();
    }

    /// <summary>当前边界对话框会话（约束/渗流共用；null = 无）。</summary>
    private BoundaryDialogSession? _boundSession;
    /// <summary>当前荷载对话框会话（null = 无）。</summary>
    private LoadDialogSession? _loadSession;
    /// <summary>荷载小窗模式：point_force / point_moment / …；非空时锁定类型。</summary>
    [ObservableProperty] private string? _loadDialogMode;
    public bool BoundTypeEditable => !string.Equals(BoundDialogMode, "disp", StringComparison.OrdinalIgnoreCase);
    /// <summary>高级页显示 TX/TY 勾选（fixed/hinge/fix_ux/fix_uy；无转动不显示）。</summary>
    public bool ShowBoundDofs =>
        SelectedConstraint != null
        && SelectedConstraint.Type is "fixed" or "hinge" or "fix_ux" or "fix_uy" or "free";

    /// <summary>约束对话框类型（铰接/无转动；「固定」已移出下拉，TX+TY 仍表示固支，旧 Type=fixed 可读）。</summary>
    ObservableCollection<BoundTargetKindChoice>? _constraintTypeChoices;
    public ObservableCollection<BoundTargetKindChoice> ConstraintTypeChoices
    {
        get
        {
            if (_constraintTypeChoices == null)
            {
                _constraintTypeChoices = new ObservableCollection<BoundTargetKindChoice>
                {
                    new("hinge", Loc.Get("Bound.Type.Hinge")),
                    new("no_rot", Loc.Get("Bound.Type.NoRot")),
                };
            }
            return _constraintTypeChoices;
        }
    }

    /// <summary>当前约束对话框类型；写入 SelectedConstraint.Type 并同步 TX/TY。</summary>
    public string BoundConstraintType
    {
        get
        {
            var t0 = (SelectedConstraint?.Type ?? "").Trim().ToLowerInvariant();
            if (t0 is "hinge" or "no_rot") return t0;
            // 下拉已无「固定」：旧 fixed / fix_ux / fix_uy 归到铰接档显示，数据不改写
            if (t0 is "fixed" or "fix_ux" or "fix_uy") return "hinge";
            // 弹簧、线弹性和位移不是铰接档。类型下拉只在约束页出现，这里也不把它们显示成铰接。
            if (t0 is "spring" or "line_spring" or "disp" or "displacement") return t0;
            return "hinge";
        }
        set
        {
            if (SelectedConstraint == null || string.IsNullOrWhiteSpace(value)) return;
            var v = value.Trim().ToLowerInvariant();
            if (v is not ("hinge" or "no_rot")) return;
            var cur = (SelectedConstraint.Type ?? "").Trim().ToLowerInvariant();
            // ComboBox TwoWay：fixed/fix_* / spring / line_spring / disp 显示时会回写 hinge —— 保持原 Type
            if (v == "hinge" && cur is "fixed" or "fix_ux" or "fix_uy" or "free" or "spring" or "line_spring" or "disp" or "displacement")
            {
                OnPropertyChanged(nameof(BoundConstraintType));
                return;
            }
            if (string.Equals(cur, v, StringComparison.OrdinalIgnoreCase)) return;
            SelectedConstraint.Type = v;
            _syncingBoundDof = true;
            try
            {
                BoundDofTx = v == "hinge";
                BoundDofTy = v == "hinge";
            }
            finally { _syncingBoundDof = false; }
            OnPropertyChanged(nameof(ShowBoundDofs));
            OnPropertyChanged(nameof(BoundConstraintType));
        }
    }

    [ObservableProperty] private bool _boundDofTx = true;
    [ObservableProperty] private bool _boundDofTy = true;
    bool _syncingBoundDof;
    /// <summary>约束窗请求关闭（确定/取消）。</summary>
    public event Action? BoundaryCloseRequested;
    public event Action? LoadCloseRequested;

    public bool LoadTypeEditable => string.IsNullOrWhiteSpace(LoadDialogMode);

    bool _syncingLoadTarget;
    [ObservableProperty] private LoadCaseModel? _selectedCase;
    [ObservableProperty] private LoadComboModel? _selectedCombo;
    /// <summary>求解时另外逐工况/逐组合求解（results/cases.json）。</summary>
    [ObservableProperty] private bool _solveAllCases;
    private readonly BoundaryLoadService _bl = new();
    public ObservableCollection<LoadModel> Loads { get; } = new();
    /// <summary>结构属性模板（“结构”页可编辑，存 SQLite struct_templates）。</summary>
    public ObservableCollection<StructTemplate> StructTemplates { get; } = new();
    public ObservableCollection<StructSection> Sections { get; } = new();
    /// <summary>二维属性：名称 + 土材料，赋给面。</summary>
    public ObservableCollection<FaceProp> FaceProps { get; } = new();
    [ObservableProperty] private StructSection? _selectedSection;
    public ObservableCollection<MeshRefinementModel> Refinements { get; } = new();
    public ObservableCollection<DxfLayerViewModel> DxfLayers { get; } = new();
    [ObservableProperty] private MeshSettingsModel _meshSettings = new();
    [ObservableProperty] private MaterialModel? _selectedMaterial;
    [ObservableProperty] private RegionModel? _selectedRegion;
    [ObservableProperty] private BoundaryModel? _selectedBoundary;
    [ObservableProperty] private MeshRefinementModel? _selectedRefinement;

    // ---- 草绘输入
    [ObservableProperty] private double _sketchX0 = 0;
    [ObservableProperty] private double _sketchY0 = -10;
    [ObservableProperty] private double _sketchW = 20;
    [ObservableProperty] private double _sketchH = 10;
    [ObservableProperty] private string _sketchPolyline = "0,-10; 20,-10; 20,0; 0,0";
    [ObservableProperty] private string _dxfPath = "";
    /// <summary>坐标输入环："x,y; x,y; a cx,cy; x,y"（a cx,cy = 前后两点间为圆弧，圆心 cx,cy）。</summary>
    [ObservableProperty] private string _sketchLoop = "0,-10; 20,-10; 20,-4; 12,-4; 6,0; 0,0";
    [ObservableProperty] private double _sketchCx = 10;
    [ObservableProperty] private double _sketchCy = -5;
    [ObservableProperty] private double _sketchR = 2;

    public ObservableCollection<TreeNodeViewModel> TreeRoots { get; } = new();
    public ObservableCollection<PropertyItemViewModel> Properties { get; } = new();
    /// <summary>属性窗当前编辑的对象。树节点与视口单选各写各的，避免框选后面板仍改树上那一条。</summary>
    private object? _propertyTarget;

    partial void OnSelectedNodeChanged(TreeNodeViewModel? value)
    {
        if (value?.Payload is StageInfo stage && Post.SelectStage(stage.Target))
            RefreshScene(fit: false);
        RebuildProperties(value);
        SelectEdgeFromTree(value);
        // 阶段激活过滤仅在施工阶段编辑窗内生效；树选中阶段/其它节点不再启停 StageActive*。
        // 不在编辑上下文时清掉粘滞过滤，其它界面只受树 Hidden* 勾选控制。
        if (!IsStageEditContext && Visibility.ClearStageFilter() && Project != null)
            RefreshScene(fit: false);
    }

    // ================================================== 文件
    private bool CanManageProject() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanManageProject))]
    private void OpenProject()
    {
        if (!ConfirmClose()) return;
        var dlg = new OpenFileDialog { Title = Loc.Get("Dlg.OpenProject"), Filter = Loc.Get("Dlg.OpenFilter") };
        if (dlg.ShowDialog() == true) Guard(() => LoadFromPath(dlg.FileName));
    }

    [RelayCommand(CanExecute = nameof(CanManageProject))]
    private void OpenRecent(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!ConfirmClose()) return;
        Guard(() => LoadFromPath(path));
    }

    [RelayCommand(CanExecute = nameof(CanManageProject))]
    private void OpenExample(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return;
        var db = Path.Combine(folder, "project.db");
        if (File.Exists(db))
        {
            if (!ConfirmClose()) return;
            Guard(() => LoadFromPath(db));
            return;
        }
        AppendLog("[examples] " + Loc.Get("Menu.File.ExampleScript", folder));
    }

    [RelayCommand]
    private void DismissViewportHint()
    {
        ShowViewportHint = false;
        RecentStore.DismissHint();
    }

    partial void OnWorkTabIndexChanged(int value)
    {
        Visibility.WorkTab = value;
        // 结果页按钮只在结果锁下显示。已有 post.json 时进入结果锁，避免工具条空白。
        if (value == WorkTabLayers.Result && Project != null && !IsBusy && !IsResultsLocked)
        {
            if (Post.Data == null) LoadPostResults();
            if (Post.Data != null)
                EnterResultsLocked(activatePost: true);
        }
        else if (value == WorkTabLayers.Result && Post.Data != null)
            Post.Active = true;
        if (Project != null)
        {
            RebuildTree(Project, _mesh);
            RefreshScene(fit: false);
        }
    }

    partial void OnSideTreeTabIndexChanged(int value)
    {
        if (value == SideTreeLayers.Results && Project != null && Post.Data == null)
            LoadPostResults();
        // 模型页签：清掉分析页施工阶段预览的粘滞过滤，否则 StageActiveStructs 不含构件时勾选「显示截面」不画带宽。
        if (value == SideTreeLayers.Model && Visibility.ClearStageFilter() && Project != null)
            RefreshScene(fit: false);
        if (Project != null)
            RebuildTree(Project, _mesh);
    }

    private void RefreshRecentMenus()
    {
        Reset(RecentPaths, RecentStore.Paths);
        ExampleItems.Clear();
        foreach (var (name, folder) in RecentStore.Examples())
            ExampleItems.Add(new ExampleItem(name, folder));
    }

    [RelayCommand(CanExecute = nameof(CanManageProject))]
    private void OpenProjectFolder()
    {
        if (!ConfirmClose()) return;
        var dlg = new OpenFolderDialog { Title = Loc.Get("Dlg.OpenFolder") };
        if (dlg.ShowDialog() == true) Guard(() => LoadFromPath(dlg.FolderName));
    }

    [RelayCommand(CanExecute = nameof(CanManageProject))]
    private void NewProject()
    {
        if (!ConfirmClose()) return;
        var editor = NewProjectViewModel.Create();
        if (AskNewProject == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NoNewProjDlg"));
            return;
        }
        if (!NewProjectViewModel.ShouldCommit(AskNewProject(editor), editor)) return;
        var folder = AskNewFolder(editor.SuggestedFolderName());
        if (folder == null) return;
        Guard(() =>
        {
            var data = _db.CreateNew(folder);
            editor.ApplyTo(data);
            _db.Save(data);
            ApplyProject(data);
            WorkTabIndex = WorkTabLayers.Geom;
            StatusText = Loc.Get("Status.NewProject", data.ProjectPath);
            AppendLog("[new] " + Loc.Get("Status.NewProject", data.ProjectPath));
        });
    }

    [RelayCommand(CanExecute = nameof(CanManageProject))]
    private void NewRectGravityProject()
    {
        if (!ConfirmClose()) return;
        var folder = AskNewFolder("RectGravity");
        if (folder != null) Guard(() => CreateRectGravityProject(folder));
    }

    [RelayCommand(CanExecute = nameof(CanManageProject))]
    private void SaveProject()
    {
        if (Project == null || IsBusy) return;
        Guard(() =>
        {
            CommitProject();
            StatusText = Loc.Get("Status.Saved", Project.DbPath);
        });
    }

    [RelayCommand(CanExecute = nameof(CanManageProject))]
    private void Exit()
    {
        if (!ConfirmClose()) return;
        _closeConfirmed = true;
        Application.Current.Shutdown();
    }

    /// <summary>相对上次保存/加载是否有未落盘的模型改动（含分析类型等）。</summary>
    public bool IsDirty
    {
        get
        {
            if (Project == null) return false;
            if (_cleanSnapshot == null) return true;
            return !string.Equals(UndoService.Capture(Project), _cleanSnapshot, StringComparison.Ordinal);
        }
    }

    /// <summary>关闭或替换工程前调用：先把界面集合写回，再和上次保存的快照比较。</summary>
    public bool HasUnsavedChanges()
    {
        if (Project == null) return false;
        SyncBack();
        return IsDirty;
    }

    /// <summary>测试/视图：未保存时三选一。null 时 Headless 视为放弃，GUI 弹 YesNoCancel。</summary>
    public Func<string, UnsavedChoice>? AskUnsavedChanges { get; set; }

    /// <summary>保存成功或加载/新建落盘后标记干净。</summary>
    public void MarkProjectClean()
    {
        if (Project == null) { _cleanSnapshot = null; return; }
        SyncBack();
        _cleanSnapshot = UndoService.Capture(Project);
    }

    /// <summary>
    /// 主窗关闭 / 退出 / 打开·新建替换工程前：若有实际未保存操作，提示保存/放弃/取消。
    /// 返回 false 表示用户取消，调用方应中止。
    /// </summary>
    public bool ConfirmClose()
    {
        if (IsBusy) return false;
        if (_closeConfirmed) return true;
        if (Project == null || !HasUnsavedChanges()) return true;
        var msg = Loc.Get("Dlg.UnsavedChanges");
        var choice = AskUnsavedChanges != null
            ? AskUnsavedChanges(msg)
            : Headless
                ? UnsavedChoice.Discard
                : ShowUnsavedDialog(msg);
        switch (choice)
        {
            case UnsavedChoice.Save:
                try
                {
                    SyncBack();
                    _db.Save(Project!);
                    MarkProjectClean();
                    StatusText = Loc.Get("Status.Saved", Project!.DbPath);
                    return true;
                }
                catch (Exception ex)
                {
                    AppendLog("[error] " + ex.Message);
                    if (!Headless) MessageBox.Show(ex.Message, Loc.Get("App.Name"), MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            case UnsavedChoice.Discard:
                return true;
            default:
                return false;
        }
    }

    private static UnsavedChoice ShowUnsavedDialog(string message)
    {
        var r = MessageBox.Show(message, Loc.Get("App.Name"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return r switch
        {
            MessageBoxResult.Yes => UnsavedChoice.Save,
            MessageBoxResult.No => UnsavedChoice.Discard,
            _ => UnsavedChoice.Cancel,
        };
    }

    /// <summary>帮助 → 关于：弹出产品名、版本 0.1 与构建哈希。</summary>
    [RelayCommand]
    private void ShowAbout()
    {
        Window? owner = Application.Current?.MainWindow;
        var dlg = new AboutWindow(AppVersion, string.IsNullOrEmpty(GitShortHash) ? null : GitShortHash)
        {
            Owner = owner
        };
        dlg.ShowDialog();
    }

    /// <summary>帮助 → 用户手册：按当前界面语言打开对应 CHM（中文→中文版，其它→英文版）；找不到时友好提示。</summary>
    [RelayCommand]
    private void ShowUserManual()
    {
        var path = TryFindUserManual();
        if (path == null)
        {
            var expected = string.Join(
                Environment.NewLine,
                CandidateUserManualPaths().Distinct(StringComparer.OrdinalIgnoreCase));
            if (!Headless)
                MessageBox.Show(
                    Loc.Get("Help.Manual.NotFound", expected),
                    Loc.Get("Help.Manual.Title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            return;
        }

        if (Headless) return;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Loc.Get("Help.Manual.OpenFailed", ex.Message),
                Loc.Get("Help.Manual.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// 安装包/发布输出下的 docs\，或仓库 docs\（自 BaseDirectory 向上查找）。
    /// 按界面语言优先：zh* → OpenStrata2D用户说明书.chm（兼容 Geo2D 旧名）；否则 → OpenStrata2D_User_Manual.chm。
    /// </summary>
    /// <param name="culture">可选；null 时用 Loc.Current。单测可传入 zh-CN / en-US。</param>
    public static string? TryFindUserManual(string? culture = null)
    {
        foreach (var cand in CandidateUserManualPaths(culture))
        {
            if (File.Exists(cand))
                return cand;
        }
        return null;
    }

    /// <summary>兼容旧名；等价于 <see cref="TryFindUserManual"/>。</summary>
    public static string? TryFindUserManualPdf(string? culture = null) => TryFindUserManual(culture);

    /// <summary>当前 UI 是否视为中文（zh*）。</summary>
    public static bool IsChineseUi(string? culture = null)
    {
        var c = string.IsNullOrWhiteSpace(culture) ? Loc.Current : culture;
        return c.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>按语言列出候选 CHM 路径（preferred 在前；缺文件时调用方提示，不自动跨语言回退）。</summary>
    public static IEnumerable<string> CandidateUserManualPaths(string? culture = null)
    {
        var names = IsChineseUi(culture)
            ? new[] { "OpenStrata2D用户说明书.chm", "Geo2D用户说明书.chm" }
            : new[] { "OpenStrata2D_User_Manual.chm" };
        foreach (var rootDir in UserManualSearchRoots())
        {
            foreach (var name in names)
            {
                yield return Path.Combine(rootDir, "docs", name);
                yield return Path.Combine(rootDir, name);
            }
        }
    }

    private static IEnumerable<string> UserManualSearchRoots()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var full = dir.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (seen.Add(full))
                yield return full;
        }
    }

    [RelayCommand]
    private void LoadExampleMesh()
    {
        if (Project == null) return;
        _mesh = DisplayMesh(Project);
        Project.LoadedMeshPath = _mesh?.SourcePath;
        NotifyFeTargetCommandsCanExecute();
        RefreshScene();
        RebuildTree(Project, _mesh);
    }

    /// <summary>视图→全图：重新生成场景即触发按包围盒缩放。</summary>
    [RelayCommand]
    private void ZoomExtents() => RefreshScene();

    /// <summary>适用/确定：结束拾取并写回工程。</summary>
    [RelayCommand]
    private void ApplyEdits() => CommitEdits(endPick: true);

    /// <summary>写回工程并刷新视口与树。</summary>
    /// <param name="endPick">适用/确定时结束「选择目标」。拾取成功时保持拾取，以便继续加点。</param>
    private void CommitEdits(bool endPick)
    {
        if (Project == null) return;
        // 适用/确定共用：先合并对话框工作副本，再结束拾取，再写回工程，再刷新视口符号与分析树
        var boundOrLoad = !string.IsNullOrWhiteSpace(BoundDialogMode) || !string.IsNullOrWhiteSpace(LoadDialogMode);
        var sessionActive = _boundSession != null || _loadSession != null;
        // 会话还在时 Selected* 仍绑工作副本；结束后才可指回集合对象，否则对话框会绑到活对象上
        var keepConstraintId = SelectedConstraint?.Id;
        var keepSeepageId = SelectedSeepageBc?.Id;
        var keepLoadId = SelectedLoad?.Id;
        MergeDialogSessions();
        if (boundOrLoad && endPick)
        {
            EndPick();
            // 适用/确定收尾：过滤器回全部并清空视口选择，按钮文案回「选择目标」
            Drawing.SelectionFilter = SelectionFilterKind.All;
            Drawing.ClearSelection();
            Drawing.ClearLastPickBox();
        }
        SyncBack();
        BoundaryLoadService.SyncPrestressToTemplates(Project);
        _geo.EnsureTopology(Project);
        _bl.Migrate(Project);
        // UI 与 Project 常共享同一对象引用，编辑已就地写入；与上次基线比较后入栈
        if (_historyBaseline != null)
            _lines.History.CommitTransition(_historyBaseline, Project);
        RememberHistoryBaseline();
        // 强制 UI 集合与 Project 一致，避免适用后树/符号仍指向旧引用
        if (boundOrLoad)
        {
            Reset(Constraints, Project.Constraints);
            Reset(SeepageBcs, Project.SeepageBcs);
            Reset(Loads, Project.Loads);
            // 会话仍绑定工作副本：此时不得把 Selected* 指回集合对象（会改坏对话框绑定）
            if (!sessionActive)
            {
                if (keepConstraintId is long cid)
                    SelectedConstraint = Constraints.FirstOrDefault(c => c.Id == cid);
                if (keepSeepageId is long sid)
                    SelectedSeepageBc = SeepageBcs.FirstOrDefault(s => s.Id == sid);
                if (keepLoadId is long lid)
                    SelectedLoad = Loads.FirstOrDefault(l => l.Id == lid);
            }
            Visibility.ClearStageFilter();
            // 边界/荷载「适用」时切回分析树（对话框仍打开、mode 非空）。
            // 关窗会清空 mode；模型树删除另 EnsureSideTreeTab，避免粘滞误跳。
            SideTreeTabIndex = SideTreeLayers.Analysis;
        }
        // 适用不关窗：勿 fit，避免视口跳动；符号须立刻重画
        PublishProject(fit: !boundOrLoad);
        if (boundOrLoad)
            RefreshSelectTargetLabels();
    }

    /// <summary>修改已写入内存后的收口：整理进工程、重建模型树、刷新图形并写入 project.db。加载工程期间不写回。</summary>
    private void CommitProject(bool fit = false)
    {
        if (Project == null || _suspendPersist > 0) return;
        SyncBack();
        BoundaryLoadService.SyncPrestressToTemplates(Project);
        _geo.EnsureTopology(Project);
        _bl.Migrate(Project);
        PublishProject(fit);
    }

    /// <summary>按当前工程刷新列表、图形和模型树，并落库。</summary>
    private void PublishProject(bool fit)
    {
        if (Project == null) return;
        RefreshLists();
        RefreshScene(fit);
        RebuildTree(Project, _mesh);
        NotifyUndoCommands();
        PersistProject();
    }

    /// <summary>刷新工具栏撤销/重做可用性（几何与 ApplyEdits 共用 History）。</summary>
    internal void NotifyUndoCommands()
    {
        Drawing.NotifyUndoCanExecute();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    /// <summary>工具栏撤销：转发 Drawing（Ctrl+Z 已绑 Drawing.UndoCommand）。</summary>
    public bool CanUndo => Drawing.CanUndo;
    public bool CanRedo => Drawing.CanRedo;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Drawing.Undo();

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Drawing.Redo();

    /// <summary>记录当前工程为历史基线（打开/撤销/重做/提交后调用）。</summary>
    private void RememberHistoryBaseline()
    {
        _historyBaseline = Project == null ? null : UndoService.Capture(Project);
    }

    // ================================================== 几何内核：坐标输入建环 / 孔
    /// <summary>赋面用土材料：所选为土则用之，否则第一条土材料，没有则建 soil_default。</summary>
    private long? NewRegionMaterial() => SoilMaterial.PreferredId(Materials, SelectedMaterial) ?? (Project == null ? null : EnsureSoilId());

    /// <summary>保证工程与界面列表存在土材料，返回其 Id。</summary>
    private long EnsureSoilId()
    {
        if (Project == null) throw new InvalidOperationException(Loc.Get("Dlg.NeedProject"));
        SyncBack();
        var id = FaceService.EnsureDefaultMaterial(Project);
        if (!Materials.Any(m => m.Id == id)) Reset(Materials, Project.Materials);
        RefreshSoilMaterials();
        return id;
    }

    private void RefreshSoilMaterials()
    {
        Reset(SoilMaterials, Materials.Where(SoilMaterial.IsSoil));
        Reset(StructMaterials, Materials.Where(m => !SoilMaterial.IsSoil(m)));
    }

    /// <summary>按 SketchLoop 坐标串新建区域（任意多边形，可含圆弧段）。</summary>
    [RelayCommand]
    private void AddLoopRegion() => GeoEdit(p =>
    {
        var (v, a) = GeometryService.ParseSketch(SketchLoop);
        var r = _geo.AddLoopRegion(p, $"region_{p.Regions.Count + 1}", null, _geo.BuildLoop(p, v, a));
        AppendLog($"[geo] 新区域 {r.Name}(R{r.Id})：{v.Count} 顶点，圆弧段 {a.Count(x => x != null)}");
    });

    /// <summary>按 SketchLoop 在选中区域内挖多边形孔。</summary>
    [RelayCommand]
    private void AddLoopHole() => GeoEdit(p =>
    {
        var r = SelectedRegion ?? throw new InvalidOperationException(Loc.Get("Err.NeedHoleRegion"));
        var (v, a) = GeometryService.ParseSketch(SketchLoop);
        _geo.AddHole(p, r.Id, _geo.BuildLoop(p, v, a));
        AppendLog($"[geo] 区域 {r.Name} 加孔（{v.Count} 顶点）");
    });

    /// <summary>在选中区域内挖圆孔（4 段圆弧）。</summary>
    [RelayCommand]
    private void AddCircleHole() => GeoEdit(p =>
    {
        var r = SelectedRegion ?? Regions.FirstOrDefault() ?? throw new InvalidOperationException(Loc.Get("Err.NoRegion"));
        if (SketchR <= 0) throw new ArgumentException(Loc.Get("Err.Radius"));
        _geo.AddHole(p, r.Id, _geo.CircleLoop(p, SketchCx, SketchCy, SketchR));
        AppendLog($"[geo] 区域 {r.Name} 加圆孔 c=({SketchCx},{SketchCy}) r={SketchR}");
    });

    /// <summary>删除选中区域的全部孔。</summary>
    [RelayCommand]
    private void ClearHoles() => GeoEdit(p =>
    {
        if (SelectedRegion is not { } r) return;
        p.Loops.RemoveAll(l => l.RegionId == r.Id && l.Role == "hole");
    });

    private void GeoEdit(Action<ProjectData> act)
    {
        if (Project == null) { if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject")); return; }
        Guard(() =>
        {
            SyncBack();
            BoundaryLoadService.SyncPrestressToTemplates(Project);
            act(Project);
            Reset(Regions, Project.Regions);
            CommitProject(fit: true);
            RememberHistoryBaseline();
        });
    }

    // ================================================== 材料
    /// <summary>无界面时补一条默认弹性材料（DXF）。不弹参数窗。</summary>
    private void SeedElasticMaterial() => Materials.Add(new MaterialModel
    {
        Id = NextId(Materials.Select(m => m.Id)),
        Name = $"elastic_{Materials.Count + 1}",
        Type = MaterialEditorViewModel.ElasticType,
        E = 30e6, Nu = 0.3, Rho = 1800
    });

    [RelayCommand]
    private void AddElasticMaterial() => BeginMaterialEdit(MaterialEditorViewModel.ElasticType, existing: null);

    /// <summary>新建 Type=MohrCoulomb（真 MC DLL）。</summary>
    [RelayCommand]
    private void AddMcMaterial() => BeginMaterialEdit(MaterialEditorViewModel.MohrType, existing: null);

    [RelayCommand]
    private void AddHsMaterial() => BeginHsMaterialEdit(null);

    [RelayCommand]
    private void EditSelectedMaterial()
    {
        if (SelectedMaterial == null) return;
        if (MaterialEditorViewModel.IsHsType(SelectedMaterial.Type)) BeginHsMaterialEdit(SelectedMaterial);
        else BeginMaterialEdit(writeTypeForNew: null, existing: SelectedMaterial);
    }

    [RelayCommand]
    private void DeleteMaterial()
    {
        if (SelectedMaterial == null) return;
        Materials.Remove(SelectedMaterial);
        RefreshSoilMaterials();
        ApplyEdits();
    }

    [RelayCommand]
    private void CopyMaterial()
    {
        if (SelectedMaterial == null) return;
        if (Project == null) { if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject")); return; }
        var copy = MaterialListService.Clone(SelectedMaterial);
        copy.Id = NextId(Materials.Select(m => m.Id));
        copy.Name = NameUtil.UniqueName(SelectedMaterial.Name, Materials.Select(m => m.Name));
        Materials.Add(copy);
        SelectedMaterial = copy;
        RefreshSoilMaterials();
        ApplyEdits();
        StatusText = Loc.Get("Mat.Copy.Done", copy.Name);
    }

    [RelayCommand]
    private void ImportMaterial()
    {
        if (Project == null) { if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject")); return; }
        var dlg = new OpenFileDialog
        {
            Title = Loc.Get("Mat.Import"),
            Filter = Loc.Get("Mat.Import.Filter")
        };
        if (dlg.ShowDialog() != true) return;
        Guard(() =>
        {
            var n = MaterialListService.ImportFromProjectDb(Materials, dlg.FileName);
            RefreshSoilMaterials();
            CommitProject();
            StatusText = Loc.Get("Mat.Import.Done", n);
        });
    }

    [RelayCommand]
    private void ImportMaterialExcel()
    {
        if (Project == null) { if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject")); return; }
        var dlg = new OpenFileDialog
        {
            Title = Loc.Get("Mat.ImportExcel"),
            Filter = Loc.Get("Mat.Excel.Filter")
        };
        if (dlg.ShowDialog() != true) return;
        Guard(() =>
        {
            var rows = MaterialListService.ReadExcel(dlg.FileName);
            var n = MaterialListService.Merge(Materials, rows);
            RefreshSoilMaterials();
            CommitProject();
            StatusText = Loc.Get("Mat.ImportExcel.Done", n);
        });
    }

    [RelayCommand]
    private void ExportMaterialExcel()
    {
        if (Project == null) { if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject")); return; }
        var dlg = new SaveFileDialog
        {
            Title = Loc.Get("Mat.ExportExcel"),
            Filter = Loc.Get("Mat.Excel.Filter"),
            FileName = "materials.xlsx",
            AddExtension = true,
            DefaultExt = ".xlsx"
        };
        if (dlg.ShowDialog() != true) return;
        Guard(() =>
        {
            var path = dlg.FileName;
            if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                MaterialListService.ExportCsv(path, Materials);
            else
                MaterialListService.ExportXlsx(path, Materials);
            StatusText = Loc.Get("Mat.ExportExcel.Done", path);
        });
    }

    [RelayCommand]
    private void RenumberMaterials()
    {
        if (Project == null) { if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject")); return; }
        Guard(() =>
        {
            var n = MaterialListService.Renumber(Materials, Regions, FaceProps, StructTemplates);
            RefreshSoilMaterials();
            CommitProject();
            StatusText = Loc.Get("Mat.Renumber.Done", n);
        });
    }

    [RelayCommand]
    private void MaterialDatabase()
    {
        if (Project == null) { if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject")); return; }
        Guard(() =>
        {
            SyncBack();
            _db.Save(Project);
            StatusText = Loc.Get("Mat.Database.Done", Project.DbPath, Materials.Count);
            if (!Headless)
                MessageBox.Show(Loc.Get("Mat.Database.Done", Project.DbPath, Materials.Count), Loc.Get("Mat.Database"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    [RelayCommand]
    private void AddSection() => BeginSectionEdit(null);

    [RelayCommand]
    private void EditSelectedSection()
    {
        if (SelectedSection != null) BeginSectionEdit(SelectedSection);
    }

    /// <summary>弹出截面窗口。确定后写入截面库并重算 A、I；取消不写。</summary>
    private void BeginSectionEdit(StructSection? existing)
    {
        if (Project == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject"));
            return;
        }
        var editor = existing == null ? SectionEditorViewModel.Create(Sections.Count + 1) : SectionEditorViewModel.Edit(existing);
        if (AskSection == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NoSecDlg"));
            return;
        }
        if (!SectionEditorViewModel.ShouldCommit(AskSection(editor), editor)) return;
        var model = existing ?? new StructSection();
        if (!editor.TryWrite(model)) return;
        if (existing == null)
        {
            model.Id = NextId(Sections.Select(s => s.Id));
            Sections.Add(model);
        }
        else
        {
            var i = Sections.IndexOf(existing);
            if (i >= 0)
            {
                Sections.RemoveAt(i);
                Sections.Insert(i, existing);
            }
        }
        SelectedSection = model;
        ApplyEdits();
        AppendLog(existing == null
            ? $"[sec] 新增 {model.Name} ({model.TypeLabel}) A={model.A:G6} I={model.I:G6}"
            : $"[sec] 修改 {model.Name} ({model.TypeLabel}) A={model.A:G6} I={model.I:G6}");
    }

    /// <summary>材料参数窗：确定/适用写回工程并刷新；取消不写回（适用已写入的保留）。</summary>
    private void BeginHsMaterialEdit(MaterialModel? existing)
    {
        if (Project == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject"));
            return;
        }
        var colorIndex = existing == null ? Materials.Count : Math.Max(0, Materials.IndexOf(existing));
        var editor = existing == null
            ? MaterialEditorViewModel.CreateHs(Materials.Count + 1)
            : MaterialEditorViewModel.Edit(existing, colorIndex);
        if (AskMaterial == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NoMatDlg"));
            return;
        }
        var target = existing ?? new MaterialModel();
        var isNew = existing == null;
        void Commit(string verb)
        {
            if (!editor.TryWrite(target)) return;
            if (isNew)
            {
                target.Id = NextId(Materials.Select(m => m.Id));
                target.Name = NameUtil.UniqueName(target.Name, Materials.Select(m => m.Name));
                Materials.Add(target);
                isNew = false;
                editor.NotifyAssignedId(target.Id, Math.Max(0, Materials.IndexOf(target)));
            }
            else
            {
                var i = Materials.IndexOf(target);
                if (i >= 0)
                {
                    Materials.RemoveAt(i);
                    Materials.Insert(i, target);
                }
            }
            SelectedMaterial = target;
            ApplyEdits();
            AppendLog($"[mat] {verb} HardeningSoil {target.Name}");
        }
        editor.ApplyRequested += () => Commit(Loc.Get("Common.Apply"));
        if (!MaterialEditorViewModel.ShouldCommit(AskMaterial(editor), editor)) return;
        Commit(isNew ? Loc.Get("Common.Add") : Loc.Get("Common.Modify"));
    }

    /// <summary>
    /// 打开材料编辑对话框。新建时 <paramref name="writeTypeForNew"/> 决定 Type
    ///（ElasticIsotropic / MohrCoulomb）；编辑时沿用现有 Type。
    /// 已有 Drucker-Prager 只提示，不打开对话框，也不改类型。
    /// </summary>
    private void BeginMaterialEdit(string? writeTypeForNew, MaterialModel? existing)
    {
        if (Project == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject"));
            return;
        }
        if (existing != null && RemovedDruckerPrager.IsType(existing.Type))
        {
            var msg = Loc.Get("Mat.RemovedDp", string.IsNullOrWhiteSpace(existing.Name) ? existing.Id.ToString() : existing.Name);
            AppendLog("[mat] " + msg);
            if (!Headless) MessageBox.Show(msg);
            return;
        }
        var colorIndex = existing == null ? Materials.Count : Math.Max(0, Materials.IndexOf(existing));
        var editor = existing == null
            ? MaterialEditorViewModel.Create(writeTypeForNew ?? MaterialEditorViewModel.ElasticType, Materials.Count + 1)
            : MaterialEditorViewModel.Edit(existing, colorIndex);
        if (AskMaterial == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NoMatDlg"));
            return;
        }
        var target = existing ?? new MaterialModel();
        var isNew = existing == null;
        void Commit(string verb)
        {
            if (!editor.TryWrite(target)) return;
            if (isNew)
            {
                target.Id = NextId(Materials.Select(m => m.Id));
                target.Name = NameUtil.UniqueName(target.Name, Materials.Select(m => m.Name));
                Materials.Add(target);
                isNew = false;
                editor.NotifyAssignedId(target.Id, Math.Max(0, Materials.IndexOf(target)));
            }
            else
            {
                var i = Materials.IndexOf(target);
                if (i >= 0)
                {
                    Materials.RemoveAt(i);
                    Materials.Insert(i, target);
                }
            }
            SelectedMaterial = target;
            ApplyEdits();
            AppendLog($"[mat] {verb} {target.Name} ({target.Type})");
        }
        editor.ApplyRequested += () => Commit(Loc.Get("Common.Apply"));
        if (!MaterialEditorViewModel.ShouldCommit(AskMaterial(editor), editor)) return;
        Commit(isNew ? Loc.Get("Common.Add") : Loc.Get("Common.Modify"));
    }

    // ================================================== 区域 / 草绘
    [RelayCommand]
    private void AddRectRegion()
    {
        Regions.Add(new RegionModel
        {
            Id = NextId(Regions.Select(r => r.Id)), Name = NameUtil.UniqueName($"rect_{Regions.Count + 1}", Regions.Select(r => r.Name)),
            MaterialId = null, GeomType = "rectangle",
            X0 = SketchX0, Y0 = SketchY0, Width = SketchW, Height = SketchH
        });
        ApplyEdits();
    }

    [RelayCommand]
    private void AddPolylineRegion()
    {
        Guard(() =>
        {
            var pts = SketchPolyline.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Split(',').Select(v => double.Parse(v.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray())
                .ToList();
            if (pts.Count < 3 || pts.Any(p => p.Length != 2)) throw new FormatException(Loc.Get("Err.PolyFmt"));
            Regions.Add(new RegionModel
            {
                Id = NextId(Regions.Select(r => r.Id)), Name = NameUtil.UniqueName($"poly_{Regions.Count + 1}", Regions.Select(r => r.Name)),
                MaterialId = null, GeomType = "polygon",
                PolygonJson = JsonSerializer.Serialize(pts)
            });
            ApplyEdits();
        });
    }

    [RelayCommand]
    private void DeleteRegion() { if (SelectedRegion != null) { Regions.Remove(SelectedRegion); ApplyEdits(); } }

    // ================================================== 边界 / 荷载 / 加密

    partial void OnSelectedConstraintChanged(ConstraintModel? value)
    {
        _syncingBoundTarget = true;
        try
        {
            if (value != null)
                BoundTargetKind = BoundaryLoadService.InferTargetKind(value.Target);
            else if (SelectedSeepageBc != null)
                BoundTargetKind = BoundaryLoadService.InferTargetKind(SelectedSeepageBc.Target);
            else
                BoundTargetKind = BoundaryLoadService.InferTargetKind(null);
            RefreshBoundTargets();
        }
        finally { _syncingBoundTarget = false; }
        OnPropertyChanged(nameof(ShowBoundBox));
        OnPropertyChanged(nameof(ShowBoundDofs));
        SyncBoundDofsFromConstraint(value);
        OnPropertyChanged(nameof(BoundConstraintType));
        NotifyBoundaryPageChrome();
    }

    partial void OnSelectedSeepageBcChanged(SeepageBcModel? value)
    {
        if (value == null || SelectedConstraint != null) return;
        _syncingBoundTarget = true;
        try
        {
            BoundTargetKind = BoundaryLoadService.InferTargetKind(value.Target);
            RefreshBoundTargets();
        }
        finally { _syncingBoundTarget = false; }
        OnPropertyChanged(nameof(ShowBoundBox));
    }

    partial void OnBoundTargetKindChanged(string value)
    {
        if (!_syncingBoundTarget && Project != null && !string.IsNullOrEmpty(value))
        {
            if (SelectedSeepageBc != null && (IsSeepageBoundMode || SelectedConstraint == null))
            {
                var cur = BoundaryLoadService.InferTargetKind(SelectedSeepageBc.Target);
                if (!string.Equals(cur, value, StringComparison.OrdinalIgnoreCase))
                    SelectedSeepageBc.Target = BoundaryLoadService.DefaultTarget(Project, value);
            }
            else if (SelectedConstraint != null)
            {
                var cur = BoundaryLoadService.InferTargetKind(SelectedConstraint.Target);
                var typ = (SelectedConstraint.Type ?? "").Trim().ToLowerInvariant();
                var keepEdge = typ is "spring" or "line_spring"
                    && string.Equals(cur, "line", StringComparison.OrdinalIgnoreCase)
                    && (SelectedConstraint.Target ?? "").Contains('E', StringComparison.OrdinalIgnoreCase);
                if (keepEdge && !string.Equals(cur, value, StringComparison.OrdinalIgnoreCase))
                {
                    _syncingBoundTarget = true;
                    try { BoundTargetKind = cur; }
                    finally { _syncingBoundTarget = false; }
                }
                else if (!string.Equals(cur, value, StringComparison.OrdinalIgnoreCase))
                    SelectedConstraint.Target = BoundaryLoadService.DefaultTarget(Project, value);
            }
        }
        RefreshBoundTargets();
        OnPropertyChanged(nameof(ShowBoundBox));
        // 只有武装「选择目标」后才跟着切视口过滤器；未武装（刚开窗）不改过滤器
        if (IsTargetPickArmed)
        {
            Drawing.ClearSelection();
            Drawing.ClearLastPickBox();
            SyncViewportFilterFromBoundTarget();
        }
        RefreshSelectTargetLabels();
    }

    void RefreshBoundTargets()
    {
        BoundTargets.Clear();
        if (Project == null) return;
        foreach (var t in BoundaryLoadService.TargetsForKind(Project, BoundTargetKind))
            BoundTargets.Add(t);
    }

    void RefreshConstraintGroupNames()
    {
        if (Project == null) { ConstraintGroupNames.Clear(); return; }
        var names = BoundGroups.Names(Project).ToList();
        // 含当前编辑中尚未 Apply 的组名
        foreach (var g in Constraints.Select(c => c.Group).Where(g => !string.IsNullOrWhiteSpace(g)))
            if (g != null && names.All(n => n != g)) names.Add(g);
        names.Sort(StringComparer.Ordinal);
        Reset(ConstraintGroupNames, names);
        _stageTool?.RefreshGroupCatalog();
    }

    void RefreshSeepageGroupNames()
    {
        if (Project == null) { SeepageGroupNames.Clear(); return; }
        var names = SeepageGroups.Names(Project);
        foreach (var g in SeepageBcs.Select(c => SeepageGroups.Normalize(c.Group)))
            if (names.All(n => n != g)) names.Add(g);
        names.Sort(StringComparer.Ordinal);
        Reset(SeepageGroupNames, names);
    }


    void RefreshLoadGroupNames()
    {
        if (Project == null) { LoadGroupNames.Clear(); return; }
        var names = LoadGroups.Names(Project);
        foreach (var g in Loads.Select(l => l.Group).Where(g => !string.IsNullOrWhiteSpace(g)))
            if (g != null && names.All(n => n != g)) names.Add(g);
        names.Sort(StringComparer.Ordinal);
        Reset(LoadGroupNames, names);
        _stageTool?.RefreshGroupCatalog();
    }

    void RebuildLoadTargetKindChoices()
    {
        // 清空选项时，荷载窗「目标类型」组合框会把 SelectedValue 回写为 null；
        // 若不屏蔽，OnLoadTargetKindChanged 会把当前荷载目标重置为默认 E1（应用后自重目标被改写的根因）。
        var keep = LoadTargetKind;
        var was = _syncingLoadTarget;
        _syncingLoadTarget = true;
        try
        {
            RebuildLoadTargetKindChoicesCore();
            if (!string.IsNullOrEmpty(keep) && LoadTargetKindChoices.Any(c => c.Id == keep))
                LoadTargetKind = keep;
            else if (SelectedLoad != null && LoadTargetKindChoices.Count > 0)
            {
                var k = BoundaryLoadService.InferLoadTargetKind(SelectedLoad.Type, SelectedLoad.Target);
                LoadTargetKind = LoadTargetKindChoices.Any(c => c.Id == k) ? k : LoadTargetKindChoices[0].Id;
            }
        }
        finally { _syncingLoadTarget = was; }
    }

    void RebuildLoadTargetKindChoicesCore()
    {
        LoadTargetKindChoices.Clear();
        foreach (var id in BoundaryLoadService.LoadTargetKindIds(SelectedLoad?.Type))
        {
            var label = id switch
            {
                "vertex" => Loc.Get("Bound.TargetKind.Vertex"),
                "node" => Loc.Get("Bound.TargetKind.Node"),
                "line" => Loc.Get("Bound.TargetKind.Line"),
                "struct" => Loc.Get("Load.TargetKind.Struct"),
                "region" => Loc.Get("Load.TargetKind.Region"),
                "all" => Loc.Get("Load.TargetKind.All"),
                _ => id,
            };
            LoadTargetKindChoices.Add(new BoundTargetKindChoice(id, label));
        }
    }

    void RefreshLoadTargets()
    {
        // 荷载窗目标是可编辑组合框（Text 双向绑定）：清空 ItemsSource 时它会把 Text 回写为空，
        // 抹掉刚拾取的目标（录屏发现：线压点选后目标变空）。刷新前记住、刷新后恢复。
        var load = SelectedLoad;
        var keep = load?.Target;
        LoadTargets.Clear();
        if (Project != null)
            foreach (var x in BoundaryLoadService.LoadTargetsForKind(Project, LoadTargetKind))
                LoadTargets.Add(x);
        if (load != null && ReferenceEquals(load, SelectedLoad) && !string.IsNullOrEmpty(keep) && load.Target != keep)
        {
            load.Target = keep;
            OnPropertyChanged(nameof(SelectedLoad));
        }
    }

    partial void OnSelectedLoadChanged(LoadModel? value)
    {
        _syncingLoadTarget = true;
        try
        {
            RebuildLoadTargetKindChoices();
            var kind = BoundaryLoadService.InferLoadTargetKind(value?.Type, value?.Target);
            if (LoadTargetKindChoices.All(c => c.Id != kind) && LoadTargetKindChoices.Count > 0)
                kind = LoadTargetKindChoices[0].Id;
            LoadTargetKind = kind;
            RefreshLoadTargets();
        }
        finally { _syncingLoadTarget = false; }
        OnPropertyChanged(nameof(ShowLoadBox));
    }

    partial void OnLoadTargetKindChanged(string value)
    {
        // 空值/不在当前可选列表中的类型（组合框清空选项时的回写）不得改写荷载目标
        if (!_syncingLoadTarget && SelectedLoad != null && Project != null
            && !string.IsNullOrEmpty(value) && LoadTargetKindChoices.Any(c => c.Id == value))
        {
            var cur = BoundaryLoadService.InferLoadTargetKind(SelectedLoad.Type, SelectedLoad.Target);
            if (!string.Equals(cur, value, StringComparison.OrdinalIgnoreCase))
            {
                SelectedLoad.Target = BoundaryLoadService.DefaultLoadTarget(Project, value);
            }
        }
        RefreshLoadTargets();
        OnPropertyChanged(nameof(ShowLoadBox));
        OnPropertyChanged(nameof(CanLoadPick));
        // 只有武装「选择目标」后才跟着切视口过滤器；未武装（刚开窗）不改过滤器
        if (IsTargetPickArmed)
        {
            Drawing.ClearSelection();
            Drawing.ClearLastPickBox();
            SyncViewportFilterFromLoadTarget();
        }
        RefreshSelectTargetLabels();
    }


    partial void OnBoundDialogModeChanged(string? value)
    {
        OnPropertyChanged(nameof(BoundTypeEditable));
        // 开窗不进入点选/框选：须点「选择目标」才切过滤器并 InstallPickHandler
        // mode 置空不再丢弃会话：丢弃在关窗（PlaceTool.Closed → DiscardBoundSession）或开窗取消规则里做
        if (!string.IsNullOrWhiteSpace(value))
            RefreshSelectTargetLabels();
        NotifyBoundaryPageChrome();
    }


    void SyncBoundDofsFromConstraint(ConstraintModel? c)
    {
        _syncingBoundDof = true;
        try
        {
            var typ = (c?.Type ?? "").Trim().ToLowerInvariant();
            BoundDofTx = typ is "fixed" or "hinge" or "fix_ux";
            BoundDofTy = typ is "fixed" or "hinge" or "fix_uy";
        }
        finally { _syncingBoundDof = false; }
        OnPropertyChanged(nameof(BoundConstraintType));
    }

    void ApplyBoundDofsToConstraint()
    {
        if (_syncingBoundDof || SelectedConstraint == null) return;
        var typ = (SelectedConstraint.Type ?? "").Trim().ToLowerInvariant();
        if (typ is "disp" or "spring" or "line_spring" or "no_rot") return;
        // hinge stays hinge when both DOFs on; otherwise fall back to fix_* family
        if (BoundDofTx && BoundDofTy)
            SelectedConstraint.Type = typ == "hinge" ? "hinge" : "fixed";
        else if (BoundDofTx) SelectedConstraint.Type = "fix_ux";
        else if (BoundDofTy) SelectedConstraint.Type = "fix_uy";
        else
        {
            SelectedConstraint.Type = "free";
            StatusText = Loc.Get("Bound.Dof.None");
        }
        OnPropertyChanged(nameof(ShowBoundDofs));
        OnPropertyChanged(nameof(BoundConstraintType));
    }

    partial void OnBoundDofTxChanged(bool value)
    {
        if (!_syncingBoundDof) ApplyBoundDofsToConstraint();
    }

    partial void OnBoundDofTyChanged(bool value)
    {
        if (!_syncingBoundDof) ApplyBoundDofsToConstraint();
    }

    public void DetachBoundaryCloseHandler() { /* event unsubscribed in window Closed */ }

    /// <summary>
    /// 把当前边界/荷载会话的工作副本合并进集合（CommitEdits 开头、SyncBack 之前调用）。
    /// 组名先 Normalize；按 Id 找到已入库行就抄字段，找不到才 Add(副本.Clone())。
    /// 工作副本本身不放进集合，合并后会话仍绑原副本（对话框继续编辑它）。
    /// </summary>
    private void MergeDialogSessions()
    {
        if (_boundSession is { } bs)
        {
            if (bs.IsSeepage && bs.Seepage is { } s)
            {
                s.Group = SeepageGroups.Normalize(s.Group);
                var hit = SeepageBcs.FirstOrDefault(x => x.Id == s.Id);
                if (hit != null) hit.CopyFrom(s);
                else
                {
                    // 新建草稿的占位 Id 可能已被别处插入的行占用，合并前换一个空闲 Id
                    if (bs.IsNew && SeepageBcs.Any(x => x.Id == s.Id)) s.Id = NextId(SeepageBcs.Select(x => x.Id));
                    SeepageBcs.Add(s.Clone());
                }
            }
            else if (!bs.IsSeepage && bs.Constraint is { } c)
            {
                c.Group = BoundGroups.Normalize(c.Group);
                var hit = Constraints.FirstOrDefault(x => x.Id == c.Id);
                if (hit != null) hit.CopyFrom(c);
                else
                {
                    if (bs.IsNew && Constraints.Any(x => x.Id == c.Id)) c.Id = NextId(Constraints.Select(x => x.Id));
                    Constraints.Add(c.Clone());
                }
            }
            bs.IsNew = false;
        }
        if (_loadSession is { } ls)
        {
            var l = ls.Load;
            l.Group = LoadGroups.Normalize(l.Group);
            var hit = Loads.FirstOrDefault(x => x.Id == l.Id);
            if (hit != null) hit.CopyFrom(l);
            else
            {
                if (ls.IsNew && Loads.Any(x => x.Id == l.Id)) l.Id = NextId(Loads.Select(x => x.Id));
                Loads.Add(l.Clone());
            }
            ls.IsNew = false;
        }
    }

    /// <summary>丢弃边界会话（不合并、不删已入库行），Selected* 指回集合里已入库那条（没有则空）。</summary>
    private void DiscardBoundSession()
    {
        var s = _boundSession;
        _boundSession = null;
        if (s == null) return;
        if (s.IsSeepage)
        {
            var id = s.Seepage?.Id;
            SelectedSeepageBc = id is long sid ? SeepageBcs.FirstOrDefault(b => b.Id == sid) : null;
            if (SelectedSeepageBc != null) SelectedConstraint = null;
        }
        else
        {
            var id = s.Constraint?.Id;
            SelectedConstraint = id is long cid ? Constraints.FirstOrDefault(c => c.Id == cid) : null;
            if (SelectedConstraint != null) SelectedSeepageBc = null;
        }
    }

    /// <summary>丢弃荷载会话（不合并、不删已入库行），SelectedLoad 指回集合里已入库那条（没有则空）。</summary>
    private void DiscardLoadSession()
    {
        var s = _loadSession;
        _loadSession = null;
        if (s == null) return;
        var id = s.Load.Id;
        SelectedLoad = Loads.FirstOrDefault(l => l.Id == id);
    }

    /// <summary>集合里已有行的 id 上限 +1；游离草稿用它占位，合并时才能按 id 找准。</summary>
    long NextBoundId(bool seepage) => seepage
        ? NextId(SeepageBcs.Select(b => b.Id).Concat(Project?.SeepageBcs.Select(b => b.Id) ?? Enumerable.Empty<long>()))
        : NextId(Constraints.Select(b => b.Id).Concat(Project?.Constraints.Select(b => b.Id) ?? Enumerable.Empty<long>()));

    /// <summary>集合里已有荷载的 id 上限 +1。</summary>
    long NextLoadId() => NextId(Loads.Select(l => l.Id).Concat(Project?.Loads.Select(l => l.Id) ?? Enumerable.Empty<long>()));

    /// <summary>开窗前的统一收尾：丢上一场会话（不删已入库行）、解除拾取、清空选择、过滤器回全部。</summary>
    private void ResetDialogViewport()
    {
        EndPick();
        Drawing.ClearSelection();
        Drawing.ClearLastPickBox();
        Drawing.SelectionFilter = SelectionFilterKind.All;
    }

    /// <summary>
    /// 开边界/渗流窗：只建游离草稿（克隆）并挂会话，不写集合、不提交。
    /// </summary>
    /// <param name="mode">constraint / disp / fixed / fix_* / spring / nodal_head / seepage_face。</param>
    internal void BeginBoundDialogSession(string mode)
    {
        if (Project == null) return;
        // 取消规则：丢掉上一场边界会话（不删已入库的行）
        DiscardBoundSession();
        ResetDialogViewport();
        BoundDialogMode = mode;
        SideTreeTabIndex = SideTreeLayers.Analysis;
        var toolKey = BoundToolKey(mode);
        var tk = ForcedTargetKind(mode) ?? (string.IsNullOrWhiteSpace(BoundTargetKind) ? "line" : BoundTargetKind);
        _syncingBoundTarget = true;
        try { BoundTargetKind = tk; }
        finally { _syncingBoundTarget = false; }
        var target = BoundaryLoadService.DefaultTarget(Project, tk);
        if (mode is "nodal_head" or "seepage_face")
        {
            var draft = new SeepageBcModel
            {
                Id = NextBoundId(seepage: true),
                Name = NameUtil.UniqueName(Loc.Get("Bound.Seepage.DefaultName", SeepageBcs.Count + 1), SeepageBcs.Select(x => x.Name)),
                Kind = mode,
                Target = target,
                Value = mode == "nodal_head" ? 0.0 : null,
                HeadType = "total",
                Group = SeepageGroups.Default,
            };
            _boundSession = new BoundaryDialogSession { IsSeepage = true, ToolKey = toolKey, IsNew = true, Seepage = draft };
            SelectedConstraint = null;
            SelectedSeepageBc = draft;
        }
        else
        {
            var type = mode switch
            {
                "disp" => "disp",
                "spring" => "spring",
                "line_spring" => "line_spring",
                "fix_ux" => "fix_ux",
                "fix_uy" => "fix_uy",
                "fixed" => "fixed", // 旧入口/脚本仍可显式建 fixed
                _ => "hinge",       // 约束对话框默认铰接（下拉已无「固定」）
            };
            var draft = new ConstraintModel
            {
                Id = NextBoundId(seepage: false),
                Name = NameUtil.UniqueName(Loc.Get(NewConstraintNameKey(type), Constraints.Count + 1), Constraints.Select(x => x.Name)),
                Target = target,
                Type = type,
                Group = BoundGroups.Default,
                SpringFrame = "global",
            };
            _boundSession = new BoundaryDialogSession { IsSeepage = false, ToolKey = toolKey, IsNew = true, Constraint = draft };
            SelectedSeepageBc = null;
            SelectedConstraint = draft;
            OnPropertyChanged(nameof(ShowBoundDofs));
        }
        RefreshSelectTargetLabels();
    }

    /// <summary>工程树编辑已入库约束：克隆那条再开同一套会话（先解除拾取、过滤器回全部）。</summary>
    /// <param name="row">集合里的已入库约束。</param>
    /// <param name="mode">窗口模式（disp / constraint）。</param>
    internal void BeginBoundEditSession(ConstraintModel row, string mode)
    {
        DiscardBoundSession();
        ResetDialogViewport();
        BoundDialogMode = mode;
        SideTreeTabIndex = SideTreeLayers.Analysis;
        var draft = row.Clone();
        if (string.Equals(mode, "line_spring", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(draft.SpringFrame))
            draft.SpringFrame = "global";
        _boundSession = new BoundaryDialogSession
        {
            IsSeepage = false, ToolKey = BoundToolKey(mode), IsNew = false, Constraint = draft,
        };
        SelectedSeepageBc = null;
        SelectedConstraint = draft;
        OnPropertyChanged(nameof(ShowBoundDofs));
        RefreshSelectTargetLabels();
    }

    /// <summary>工程树编辑已入库渗流边界：克隆那条再开同一套会话（先解除拾取、过滤器回全部）。</summary>
    /// <param name="row">集合里的已入库渗流边界。</param>
    /// <param name="mode">窗口模式（nodal_head / seepage_face）。</param>
    internal void BeginSeepageEditSession(SeepageBcModel row, string mode)
    {
        DiscardBoundSession();
        ResetDialogViewport();
        BoundDialogMode = mode;
        SideTreeTabIndex = SideTreeLayers.Analysis;
        var draft = row.Clone();
        _boundSession = new BoundaryDialogSession
        {
            IsSeepage = true, ToolKey = BoundToolKey(mode), IsNew = false, Seepage = draft,
        };
        SelectedConstraint = null;
        SelectedSeepageBc = draft;
        RefreshSelectTargetLabels();
    }

    /// <summary>
    /// 开荷载窗：只建游离草稿（克隆）并挂会话，不写集合、不提交。
    /// 自重若库里已有则克隆那一条编辑；预应力无杆件直接返回 false（不开窗、不留会话）。
    /// </summary>
    /// <param name="type">point_force / point_moment / edge_pressure / prestress / gravity / body …</param>
    internal bool BeginLoadDialogSession(string type)
    {
        if (Project == null) return false;
        DiscardLoadSession();
        ResetDialogViewport();
        LoadDialogMode = type;
        SideTreeTabIndex = SideTreeLayers.Analysis;
        bool isNew = true;
        LoadModel? draft = null;
        if (type == "gravity")
        {
            // 自重全工程唯一：已有则编辑那一条，不再新建
            var existing = Loads.Concat(Project.Loads).FirstOrDefault(l => l.Type == "gravity");
            if (existing != null)
            {
                draft = existing.Clone();
                isNew = false;
            }
        }
        else if (type == "prestress" && !BoundaryLoadService.PrestressableMembers(Project).Any())
        {
            if (!Headless) System.Windows.MessageBox.Show(Loc.Get("Dlg.PrestressNeed"), Loc.Get("App.Name"));
            LoadDialogMode = null;
            return false;
        }
        if (draft == null)
        {
            var kind = BoundaryLoadService.LoadTargetKindIds(type).FirstOrDefault() ?? "line";
            draft = new LoadModel
            {
                Id = NextLoadId(),
                Name = NameUtil.UniqueName(type == "gravity" ? "gravity" : $"{type}_{Loads.Count + 1}", Loads.Select(x => x.Name)),
                Type = type,
                Target = BoundaryLoadService.DefaultLoadTarget(Project, kind),
                CaseId = SelectedCase?.Id ?? Cases.FirstOrDefault()?.Id ?? 1,
                Group = LoadGroups.Default,
            };
            switch (type)
            {
                case "edge_pressure": draft.Q1 = draft.Q2 = 100e3; break;
                case "hydrostatic": draft.WaterY = 0; draft.GammaW = 9810; break;
                case "point_force": draft.Fy = -10e3; break;
                case "point_moment": draft.Magnitude = 10e3; break;
                case "prestress": draft.Magnitude = 100e3; break;
                case "body": draft.Kh = 0.1; draft.Kv = 0; break;
                case "gravity": draft.Gx = 0; draft.Gy = -9.81; draft.Target = "*"; break;
            }
        }
        _loadSession = new LoadDialogSession { ToolKey = "load", IsNew = isNew, Load = draft };
        SelectedLoad = draft;
        RefreshSelectTargetLabels();
        return true;
    }

    /// <summary>工程树编辑已入库荷载：克隆那条再开同一套会话（先解除拾取、过滤器回全部）。</summary>
    /// <param name="row">集合里的已入库荷载。</param>
    internal void BeginLoadEditSession(LoadModel row)
    {
        DiscardLoadSession();
        ResetDialogViewport();
        LoadDialogMode = row.Type;
        SideTreeTabIndex = SideTreeLayers.Analysis;
        var draft = row.Clone();
        _loadSession = new LoadDialogSession { ToolKey = "load", IsNew = false, Load = draft };
        SelectedLoad = draft;
        RefreshSelectTargetLabels();
    }

    /// <summary>
    /// 关窗收尾：按工具键丢弃会话（不合并、不删行）。工具键对不上说明刚换了窗，不能动新会话。
    /// </summary>
    /// <param name="toolKey">被关闭的窗口键。</param>
    public void DiscardDialogSessionOnClose(string toolKey)
    {
        if (string.IsNullOrWhiteSpace(toolKey)) return;
        if (toolKey == "load")
        {
            if (_loadSession != null && string.Equals(_loadSession.ToolKey, toolKey, StringComparison.Ordinal))
                DiscardLoadSession();
            return;
        }
        if (_boundSession != null && string.Equals(_boundSession.ToolKey, toolKey, StringComparison.Ordinal))
            DiscardBoundSession();
    }

    [RelayCommand]
    private void ConfirmBoundary()
    {
        ApplyEdits();
        BoundaryCloseRequested?.Invoke();
    }

    /// <summary>取消与点 X 同一套：丢工作副本、Selected* 回已入库那条，然后关窗。不删除、不适用。</summary>
    [RelayCommand]
    private void CancelBoundary()
    {
        DiscardBoundSession();
        BoundaryCloseRequested?.Invoke();
    }

    [RelayCommand]
    private void ConfirmLoad()
    {
        ApplyEdits();
        LoadCloseRequested?.Invoke();
    }

    /// <summary>取消与点 X 同一套：丢工作副本、SelectedLoad 回已入库那条，然后关窗。不删除、不适用。</summary>
    [RelayCommand]
    private void CancelLoad()
    {
        DiscardLoadSession();
        LoadCloseRequested?.Invoke();
    }

    [RelayCommand]
    private void BoundPickTarget()
    {
        // 武装拾取：先清空视口选择与上次框选，再按目标类型设过滤器并装回调
        Drawing.ClearSelection();
        Drawing.ClearLastPickBox();
        Drawing.SetTool("Select");
        // node=mesh nodes: Box filter records box/click only (no fake geo vertices)
        Drawing.SelectionFilter = BoundTargetKind switch
        {
            "vertex" => SelectionFilterKind.Point,
            "line" => SelectionFilterKind.Line,
            "node" => SelectionFilterKind.Box,
            _ => SelectionFilterKind.All,
        };
        StatusText = Loc.Get(BoundTargetKind == "node" ? "Pick.NodeHint" : "Bound.PickHint");
        // 回调只把目标写进当前草稿（游离工作副本），不提交、不刷新视口/树
        InstallPickHandler(() =>
        {
            if (!TryApplyBoundPickFromSelection()) return;
            RefreshSelectTargetLabels();
        });
        RefreshSelectTargetLabels();
    }

    /// <summary>把当前视口选择写进边界/渗流草稿的 Target；true 表示写入成功。</summary>
    bool TryApplyBoundPickFromSelection()
    {
        if (Project == null) return false;
        // 有会话写工作副本（对话框草稿）；脚本/测试的「添加即提交」路径没有会话，写选中的已入库那条
        if (_boundSession is { } bs)
        {
            return bs.IsSeepage
                ? bs.Seepage != null && TryWriteBoundTarget(
                    t => bs.Seepage.Target = t,
                    () => bs.Seepage.BoxX0 = bs.Seepage.BoxY0 = bs.Seepage.BoxX1 = bs.Seepage.BoxY1 = null,
                    () => OnPropertyChanged(nameof(SelectedSeepageBc)))
                : bs.Constraint != null && TryWriteBoundTarget(
                    t => bs.Constraint.Target = t,
                    () => bs.Constraint.BoxX0 = bs.Constraint.BoxY0 = bs.Constraint.BoxX1 = bs.Constraint.BoxY1 = null,
                    () => OnPropertyChanged(nameof(SelectedConstraint)));
        }
        if (IsSeepageBoundMode)
        {
            if (SelectedSeepageBc == null) return false;
            return TryWriteBoundTarget(
                t => SelectedSeepageBc.Target = t,
                () => SelectedSeepageBc.BoxX0 = SelectedSeepageBc.BoxY0 = SelectedSeepageBc.BoxX1 = SelectedSeepageBc.BoxY1 = null,
                () => OnPropertyChanged(nameof(SelectedSeepageBc)));
        }
        if (SelectedConstraint == null) return false;
        return TryWriteBoundTarget(
            t => SelectedConstraint.Target = t,
            () => SelectedConstraint.BoxX0 = SelectedConstraint.BoxY0 = SelectedConstraint.BoxX1 = SelectedConstraint.BoxY1 = null,
            () => OnPropertyChanged(nameof(SelectedConstraint)));
    }

    /// <summary>按当前目标类型（顶点/线/节点框）写 Target；写成功才刷新目标列表。</summary>
    /// <param name="setTarget">写入 Target 字符串。</param>
    /// <param name="clearBox">节点模式下清空 BOX 坐标。</param>
    /// <param name="notify">写入后通知绑定刷新。</param>
    bool TryWriteBoundTarget(Action<string> setTarget, Action clearBox, Action notify)
    {
        if (BoundTargetKind == "vertex")
        {
            if (Drawing.SelectedPoints.Count == 0) return false;
            setTarget(string.Join(",", Drawing.SelectedPoints.OrderBy(id => id).Select(id => "P" + id)));
        }
        else if (BoundTargetKind == "line")
        {
            if (Drawing.Selection.Count == 0) return false;
            setTarget(string.Join(",", Drawing.Selection.OrderBy(id => id).Select(id => "E" + id)));
        }
        else if (BoundTargetKind == "node")
        {
            if (!TryWriteSelectedMeshNodes(setTarget, clearBox)) return false;
        }
        else return false;
        StatusText = Loc.Get("Bound.PickHint");
        notify();
        RefreshBoundTargets();
        return true;
    }

    /// <summary>把当前高亮的网格节点写成 N 列表。计数和写入用同一集合；没有高亮则不写。</summary>
    bool TryWriteSelectedMeshNodes(Action<string> setTarget, Action clearBox)
    {
        if (Drawing.SelectedMeshNodes.Count == 0)
        {
            StatusText = Loc.Get("Pick.NeedBox");
            return false;
        }
        setTarget(string.Join(",", Drawing.SelectedMeshNodes.OrderBy(id => id).Select(id => "N" + id.ToString(CultureInfo.InvariantCulture))));
        clearBox();
        return true;
    }

    internal (double X0, double Y0, double X1, double Y1)? NodePickBox()
    {
        if (Drawing.LastSelectBox is { } b) return (b.Lo.X, b.Lo.Y, b.Hi.X, b.Hi.Y);
        if (Drawing.LastClickPoint is not { } c) return null;
        var r = Math.Max(Drawing.PickPixels * Drawing.PixelSize, 1e-6);
        if (_mesh != null && _mesh.Nodes.Count > 0)
        {
            var best = _mesh.Nodes.Values.MinBy(n => (n.X - c.X) * (n.X - c.X) + (n.Y - c.Y) * (n.Y - c.Y));
            var d = Math.Sqrt((best.X - c.X) * (best.X - c.X) + (best.Y - c.Y) * (best.Y - c.Y));
            if (d <= r)
            {
                var e = 1e-6 * Math.Max(1.0, Math.Abs(best.X) + Math.Abs(best.Y));
                return (best.X - e, best.Y - e, best.X + e, best.Y + e);
            }
        }
        return (c.X - r, c.Y - r, c.X + r, c.Y + r);
    }

    Action? _pickPrevGeom;
    Action? _pickHandler;

    /// <summary>安装一次性拾取回调；重复点「选择目标」不会层层嵌套旧回调。</summary>
    void InstallPickHandler(Action onPicked)
    {
        UninstallPickHandler();
        _pickPrevGeom = Drawing.GeomPicked;
        void Handler() { _pickPrevGeom?.Invoke(); onPicked(); }
        _pickHandler = Handler;
        Drawing.GeomPicked = Handler;
    }

    /// <summary>结束当前「选择目标/赋给所选」拾取（边界/荷载/材料/属性窗关闭时调用）。</summary>
    
    /// <summary>边界/渗流目标类型 → 视口选择过滤器（顶点/线/节点=Box）。</summary>
    void SyncViewportFilterFromBoundTarget()
    {
        Drawing.SetTool("Select");
        Drawing.SelectionFilter = BoundTargetKind switch
        {
            "vertex" => SelectionFilterKind.Point,
            "line" => SelectionFilterKind.Line,
            "node" => SelectionFilterKind.Box,
            _ => SelectionFilterKind.All,
        };
    }

    /// <summary>荷载目标类型 → 视口选择过滤器。</summary>
    void SyncViewportFilterFromLoadTarget()
    {
        Drawing.SetTool("Select");
        Drawing.SelectionFilter = LoadTargetKind switch
        {
            "vertex" => SelectionFilterKind.Point,
            "line" => SelectionFilterKind.Line,
            "struct" => SelectionFilterKind.Line,
            "region" => SelectionFilterKind.Face,
            "node" => SelectionFilterKind.Box,
            "all" => SelectionFilterKind.All,
            _ => SelectionFilterKind.All,
        };
    }

    int CountBoundViewportSelection() => BoundTargetKind switch
    {
        "vertex" => Drawing.SelectedPoints.Count,
        "line" => Drawing.Selection.Count,
        "node" => Drawing.SelectedMeshNodes.Count,
        _ => Drawing.Selection.Count + Drawing.SelectedPoints.Count,
    };

    int CountLoadViewportSelection() => LoadTargetKind switch
    {
        "vertex" => Drawing.SelectedPoints.Count,
        "line" => Drawing.Selection.Count,
        "struct" => Drawing.SelectedMembers.Count > 0
            ? Drawing.SelectedMembers.Count
            : Drawing.Selection.Count,
        "region" => Drawing.SelectedRegions.Count,
        "node" => Drawing.SelectedMeshNodes.Count,
        "all" => 0,
        _ => Drawing.Selection.Count + Drawing.SelectedPoints.Count + Drawing.SelectedRegions.Count,
    };

    public void RefreshSelectTargetLabels()
    {
        OnPropertyChanged(nameof(IsTargetPickArmed));
        OnPropertyChanged(nameof(BoundSelectTargetText));
        OnPropertyChanged(nameof(LoadSelectTargetText));
    }

    /// <summary>边界/荷载「选择目标」拾取是否已武装（仅点按钮后为 true；开窗不为 true）。</summary>
    public bool IsTargetPickArmed => _pickHandler != null;

    public void EndPick()
    {
        UninstallPickHandler();
        // Box 仅用于网格节点拾取，不在主视口下拉中；结束后恢复为全部几何，避免假锁死不可选
        if (Drawing.SelectionFilter == SelectionFilterKind.Box)
            Drawing.SelectionFilter = SelectionFilterKind.All;
    }

    void UninstallPickHandler()
    {
        if (_pickHandler != null && Drawing.GeomPicked == _pickHandler) Drawing.GeomPicked = _pickPrevGeom;
        _pickHandler = null;
    }

    /// <summary>「赋给所选」：视口已有所选则立即赋值；否则进入点选/框选，选中后自动赋值一次。</summary>
    void AssignOrPick(SelectionFilterKind filter, Func<bool> hasSel, Action assign, string hintKey)
    {
        if (hasSel()) { assign(); return; }
        Drawing.SetTool("Select");
        Drawing.SelectionFilter = filter;
        StatusText = Loc.Get(hintKey);
        InstallPickHandler(() =>
        {
            if (!hasSel()) return;
            UninstallPickHandler();
            assign();
        });
    }

    /// <summary>材料窗「赋给所选面」：点选/框选面后把当前土材料赋给它们。</summary>
    [RelayCommand]
    private void PickAssignMaterial()
    {
        if (Project == null) return;
        AssignOrPick(SelectionFilterKind.Face, () => Drawing.SelectedRegions.Count > 0, AssignMaterialToFaces, "Pick.FaceHint");
    }


    /// <summary>重力/体力目标为「全部」时无需拾取。</summary>
    public bool CanLoadPick => !string.Equals(LoadTargetKind, "all", StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void LoadPickTarget()
    {
        // 按钮已按 CanLoadPick 禁用；命令仍可能被调用，这里给出原因并保持目标不变。
        if (!CanLoadPick)
        {
            StatusText = Loc.Get("Load.PickAllDisabled");
            return;
        }
        // 武装拾取：先清空视口选择与上次框选，再按目标类型设过滤器并装回调
        Drawing.ClearSelection();
        Drawing.ClearLastPickBox();
        Drawing.SetTool("Select");
        Drawing.SelectionFilter = LoadTargetKind switch
        {
            "vertex" => SelectionFilterKind.Point,
            "line" => SelectionFilterKind.Line,
            "struct" => SelectionFilterKind.Line,
            "node" => SelectionFilterKind.Box,
            "region" => SelectionFilterKind.Face,
            _ => SelectionFilterKind.All,
        };
        StatusText = Loc.Get(LoadTargetKind switch { "node" => "Pick.NodeHint", "struct" => "Load.PickStructHint", _ => "Load.PickHint" });
        // 回调只把目标写进当前草稿（游离工作副本），不提交、不刷新视口/树
        InstallPickHandler(() =>
        {
            if (!TryApplyLoadPickFromSelection()) return;
            RefreshSelectTargetLabels();
        });
        RefreshSelectTargetLabels();
    }

    bool TryApplyLoadPickFromSelection()
    {
        if (Project == null) return false;
        // 有会话写工作副本（对话框草稿）；脚本/测试的「添加即提交」路径没有会话，写选中的已入库那条
        var l = _loadSession?.Load ?? SelectedLoad;
        if (l == null) return false;
        if (LoadTargetKind == "vertex" && Drawing.SelectedPoints.Count > 0)
            l.Target = string.Join(",", Drawing.SelectedPoints.OrderBy(id => id).Select(id => "P" + id));
        else if (LoadTargetKind == "line" && Drawing.Selection.Count > 0)
            l.Target = string.Join(",", Drawing.Selection.OrderBy(id => id).Select(id => "E" + id));
        else if (LoadTargetKind == "struct")
        {
            var ids = Drawing.SelectedMembers.Union(StructService.MembersOfEdges(Project, Drawing.Selection))
                .Distinct().OrderBy(id => id).ToList();
            if (ids.Count == 0) { StatusText = Loc.Get("Load.NeedMember"); return false; }
            l.Target = string.Join(",", ids.Select(id => "S" + id));
        }
        else if (LoadTargetKind == "node")
        {
            if (!TryWriteSelectedMeshNodes(t => l.Target = t, () =>
            {
                l.BoxX0 = l.BoxY0 = l.BoxX1 = l.BoxY1 = null;
            })) return false;
        }
        else if (LoadTargetKind == "region" && Drawing.SelectedRegions.Count > 0)
            l.Target = string.Join(",", Drawing.SelectedRegions.OrderBy(id => id).Select(id => "R" + id));
        else return false;
        OnPropertyChanged(nameof(SelectedLoad));
        OnPropertyChanged(nameof(ShowLoadBox));
        RefreshLoadTargets();
        return true;
    }

    [RelayCommand]
    private void BoundFocusTree()
    {
        SideTreeTabIndex = SideTreeLayers.Analysis;
        StatusText = Loc.Get("Bound.List.Tip");
    }

    [RelayCommand]
    private void BoundManageGroup()
    {
        StatusText = Loc.Get("Bound.Group.Manage.Tip");
    }


    partial void OnLoadDialogModeChanged(string? value)
    {
        OnPropertyChanged(nameof(LoadTypeEditable));
        // 开窗不进入点选/框选：须点「选择目标」才切过滤器并 InstallPickHandler
        if (!string.IsNullOrWhiteSpace(value))
            RefreshSelectTargetLabels();
    }

    [RelayCommand]
    private void AddSeepageBc(string? kind)
    {
        // 「添加即提交」脚本/测试路径：先结束可能残留的对话框会话，避免草稿与集合对象混用
        DiscardBoundSession();
        kind = string.IsNullOrWhiteSpace(kind) ? "nodal_head" : kind.Trim();
        var tk = string.IsNullOrWhiteSpace(BoundTargetKind) ? "line" : BoundTargetKind;
        var target = Project != null
            ? BoundaryLoadService.DefaultTarget(Project, tk)
            : (tk == "node" ? "BOX" : tk == "vertex" ? "P1" : "E1");
        var s = new SeepageBcModel
        {
            Id = NextId(SeepageBcs.Select(b => b.Id)),
            Name = NameUtil.UniqueName(Loc.Get("Bound.Seepage.DefaultName", SeepageBcs.Count + 1), SeepageBcs.Select(b => b.Name)),
            Kind = kind,
            Target = target,
            Value = kind == "nodal_head" ? 0.0 : null,
            HeadType = "total",
            Group = SeepageGroups.Default
        };
        SeepageBcs.Add(s);
        SelectedSeepageBc = s;
        SelectedConstraint = null;
        ApplyEdits();
    }

    [RelayCommand]
    private void BoundManageSeepageGroup()
    {
        if (SelectedSeepageBc == null) return;
        SelectedSeepageBc.Group = SeepageGroups.Normalize(SelectedSeepageBc.Group);
        RefreshSeepageGroupNames();
    }

    [RelayCommand]
    private void AddBoundary(string? type)
    {
        // 「添加即提交」脚本/测试路径：先结束可能残留的对话框会话，避免草稿与集合对象混用
        DiscardBoundSession();
        type = string.IsNullOrWhiteSpace(type) ? "hinge" : type.Trim();
        var kind = string.IsNullOrWhiteSpace(BoundTargetKind) ? "line" : BoundTargetKind;
        var target = Project != null
            ? BoundaryLoadService.DefaultTarget(Project, kind)
            : (kind == "node" ? "BOX" : kind == "vertex" ? "P1" : "E1");
        var c = new ConstraintModel
        {
            Id = NextId(Constraints.Select(b => b.Id)),
            Name = NameUtil.UniqueName(Loc.Get("Bound.DefaultName", Constraints.Count + 1), Constraints.Select(b => b.Name)),
            Target = target,
            Type = type,
            Group = BoundGroups.Default
        };
        Constraints.Add(c);
        SelectedConstraint = c;
        SelectedSeepageBc = null;
        OnPropertyChanged(nameof(ShowBoundDofs));
        ApplyEdits();
    }

    /// <summary>外框底固支 + 左右水平滚轴（与脚本 bbox-supports 同一套）。</summary>
    [RelayCommand]
    private void AddFrameSupports()
    {
        if (Project == null) { if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject")); return; }
        Guard(() =>
        {
            SyncBack();
            var before = UndoService.Capture(Project!);
            var n = _bl.EnsureFrameSupports(Project);
            _lines.History.CommitTransition(before, Project!);
            Reset(Constraints, Project.Constraints);
            Visibility.ClearStageFilter();
            CommitProject();
            RememberHistoryBaseline();
            AppendLog("[bc] " + Loc.Get("Bound.FrameAdded", n));
        });
    }

    [RelayCommand]
    private void DeleteBoundary()
    {
        // 有会话时按会话种类判断（更准）；没有会话时退回按窗口模式
        var useSeepage = _boundSession?.IsSeepage ?? IsSeepageBoundMode;
        if (useSeepage)
        {
            if (SelectedSeepageBc == null) return;
            // 当前选中的若是会话工作副本：先结束会话（不合并），再按 Id 删集合里已入库那条
            var dropSession = _boundSession is { IsSeepage: true } && _boundSession.Seepage?.Id == SelectedSeepageBc.Id;
            if (dropSession) DiscardBoundSession();
            var hit = SeepageBcs.FirstOrDefault(b => b.Id == SelectedSeepageBc?.Id);
            if (hit != null) SeepageBcs.Remove(hit);
            SelectedSeepageBc = null;
            ApplyEdits();
            return;
        }
        if (SelectedConstraint == null) return;
        var dropConstraintSession = _boundSession is { IsSeepage: false } && _boundSession.Constraint?.Id == SelectedConstraint.Id;
        if (dropConstraintSession) DiscardBoundSession();
        var row = Constraints.FirstOrDefault(c => c.Id == SelectedConstraint?.Id);
        if (row != null) Constraints.Remove(row);
        SelectedConstraint = null;
        ApplyEdits();
    }

    [RelayCommand]
    private void AddLoad(string? type)
    {
        // 「添加即提交」脚本/测试路径：先结束可能残留的对话框会话，避免草稿与集合对象混用
        DiscardLoadSession();
        type ??= "edge_pressure";
        var kind = BoundaryLoadService.LoadTargetKindIds(type).FirstOrDefault() ?? "line";
        var target = Project != null
            ? BoundaryLoadService.DefaultLoadTarget(Project, kind)
            : kind switch
            {
                "node" => "BOX",
                "vertex" => "P1",
                "struct" => "S1",
                "all" => "*",
                "region" => "R1",
                _ => "E1",
            };
        if (type == "prestress" && Project != null && !BoundaryLoadService.PrestressableMembers(Project).Any())
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.PrestressNeed"), Loc.Get("App.Name"));
            return;
        }
        var l = new LoadModel
        {
            Id = NextId(Loads.Select(x => x.Id)),
            Name = NameUtil.UniqueName($"{type}_{Loads.Count + 1}", Loads.Select(x => x.Name)),
            Type = type,
            Target = target,
            CaseId = SelectedCase?.Id ?? Cases.FirstOrDefault()?.Id ?? 1,
            Group = LoadGroups.Default,
        };
        switch (type)
        {
            case "edge_pressure": l.Q1 = l.Q2 = 100e3; break;
            case "hydrostatic": l.WaterY = 0; l.GammaW = 9810; break;
            case "point_force": l.Fy = -10e3; break;
            case "point_moment": l.Magnitude = 10e3; break;
            case "prestress": l.Magnitude = 100e3; break;
            case "body": l.Kh = 0.1; l.Kv = 0; break;
        }
        Loads.Add(l);
        SelectedLoad = l;
        ApplyEdits();
    }

    [RelayCommand]
    private void DeleteLoad()
    {
        if (SelectedLoad == null) return;
        // 当前选中的若是会话工作副本：先结束会话（不合并），再按 Id 删集合里已入库那条
        if (_loadSession != null && _loadSession.Load.Id == SelectedLoad.Id) DiscardLoadSession();
        var hit = Loads.FirstOrDefault(l => l.Id == SelectedLoad?.Id);
        if (hit != null) Loads.Remove(hit);
        SelectedLoad = null;
        ApplyEdits();
    }

    [RelayCommand]
    private void AddCase() { Cases.Add(new LoadCaseModel { Id = NextId(Cases.Select(c => c.Id)), Name = Loc.Get("Load.CaseName", Cases.Count + 1), Stage = Cases.Count + 1 }); ApplyEdits(); }

    [RelayCommand]
    private void DeleteCase() { if (SelectedCase != null && Cases.Count > 1) { Cases.Remove(SelectedCase); ApplyEdits(); } }

    [RelayCommand]
    private void AddCombo() { Combos.Add(new LoadComboModel { Id = NextId(Combos.Select(c => c.Id)), Name = Loc.Get("Load.ComboName", Combos.Count + 1), ItemsText = string.Join(" + ", Cases.Select(c => $"C{c.Id}*1.0")) }); ApplyEdits(); }

    [RelayCommand]
    private void DeleteCombo() { if (SelectedCombo != null) { Combos.Remove(SelectedCombo); ApplyEdits(); } }

    [RelayCommand]
    private void AddGravity()
    {
        // 「添加即提交」脚本路径：先结束可能残留的荷载会话
        DiscardLoadSession();
        if (Loads.Any(l => l.Type == "gravity")) return;
        Loads.Add(new LoadModel { Id = NextId(Loads.Select(l => l.Id)), Name = NameUtil.UniqueName("gravity", Loads.Select(l => l.Name)), Type = "gravity", Gx = 0, Gy = -9.81, Target = "*", CaseId = Cases.FirstOrDefault()?.Id ?? 1, Group = LoadGroups.Default });
        ApplyEdits();
    }

    [RelayCommand]
    private void AddRefinement()
    {
        Refinements.Add(new MeshRefinementModel
        { Id = NextId(Refinements.Select(r => r.Id)), Target = "edge", Name = "top", Lc = Math.Max(MeshSettings.Lc / 2, 0.1) });
        ApplyEdits();
    }

    [RelayCommand]
    private void DeleteRefinement()
    {
        if (SelectedRefinement == null) return;
        Refinements.Remove(SelectedRefinement);
        ApplyEdits();
    }

    // ================================================== DXF
    [RelayCommand]
    private void ImportDxf()
    {
        if (!RequireProject()) return;
        var dlg = new OpenFileDialog { Title = Loc.Get("Dlg.ImportDxf"), Filter = "DXF|*.dxf" };
        if (dlg.ShowDialog() == true) Guard(() => ImportDxfAuto(dlg.FileName));
    }

    /// <summary>读取 DXF 并以默认用途一次性写入全部可用元素（不弹图层窗），然后自动交点打断。</summary>
    public void ImportDxfAuto(string path)
    {
        LoadDxf(path);
        ApplyDxfLayers();
    }

    public void LoadDxf(string path)
    {
        DxfPath = path;
        DxfLayers.Clear();
        foreach (var l in _dxf.Load(path))
            DxfLayers.Add(new DxfLayerViewModel
            {
                Name = l.Name,
                Summary = Loc.Get("Dxf.Layer.Summary", l.ClosedPolylines, l.OpenPolylines, l.Lines, l.Arcs),
                Role = DefaultDxfRole(l)
            });
        AppendLog(Loc.Get("Dxf.Info.Loaded", path, DxfLayers.Count));
    }

    static string DefaultDxfRole(DxfLayerInfo l)
    {
        if (l.ClosedPolylines > 0) return DxfImportService.RoleSoil;
        if (l.Lines + l.OpenPolylines + l.Arcs <= 0) return DxfImportService.RoleIgnore;
        if (l.Name.Contains("WATER", StringComparison.OrdinalIgnoreCase) || l.Name.Contains("水"))
            return DxfImportService.RoleWater;
        return DxfImportService.RoleLines;
    }

    [RelayCommand]
    private void ApplyDxfLayers()
    {
        if (Project == null) { MessageBox.Show(Loc.Get("Dlg.NeedProject")); return; }
        Guard(() =>
        {
            var roles = DxfLayers.ToDictionary(l => l.Name, l => l.Role);
            var (regs, wy) = _dxf.Apply(roles, EnsureSoilId(), NextId(Regions.Select(r => r.Id)));
            foreach (var r in regs)
            {
                r.Name = NameUtil.UniqueName(r.Name, Regions.Select(x => x.Name));
                Regions.Add(r);
            }
            AppendLog(Loc.Get("Dxf.Info.Applied", regs.Count, wy?.ToString("G4") ?? Loc.Get("Common.None")));
            ApplyEdits();
            ApplyDxfLines(roles);
            BreakImportedAtIntersections();
        });
    }

    // ================================================== 剖分 / 求解
    /// <summary>Menu Mesh/Solve: same gate as ribbon (IsModelEditable).</summary>
    private bool CanRun() => IsModelEditable;

    [RelayCommand(CanExecute = nameof(CanRun))]
    public async Task MeshAsync() => await MeshProjectAsync();

    /// <summary>剖分并将网格写入工程库，只有两步都完成才可继续求解。</summary>
    internal Task<bool> MeshProjectAsync() => RunScriptAsync(meshOnly: true);

    /// <summary>命令行及绘图脚本共用。前置步骤失败或取消时，不读取上次网格或上次结果。</summary>
    internal async Task RunRequestedAnalysisAsync(bool mesh, bool solve)
    {
        if (mesh && !await MeshProjectAsync())
            throw new InvalidOperationException(Loc.Get("Err.MeshFailed"));
        if (solve && !await SolveProjectAsync())
            throw new InvalidOperationException(Loc.Get("Err.SolveFailed"));
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    public async Task SolveAsync() => await SolveProjectAsync();

    /// <summary>求解当前工程。false 表示未开始、已取消或失败。</summary>
    public Task<bool> SolveProjectAsync() => RunScriptAsync(meshOnly: false);

    private async Task<bool> RunScriptAsync(bool meshOnly)
    {
        if (Project == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject"));
            return false;
        }
        if (IsBusy) return false;
        IsBusy = true;

        // 门控先于进度窗：避免缺土材料等错误 MessageBox 与进度窗叠在一起
        try
        {
            if (!meshOnly
                && Project.ActiveAnalysisCaseId is long acid
                && Project.AnalysisCases.FirstOrDefault(c => c.Id == acid) is { } activeCase)
                PushCaseToProject(activeCase);
            SyncBack();
            // 分批剖分：MeshRegionFilter=用户选中面，只对这些面要求土材料；已剖分未选面不拦
            var missingSoil = SoilMaterial.FacesMissingSoil(Project, Project.MeshRegionFilter);
            if (missingSoil.Count > 0)
                throw new InvalidOperationException(Loc.Get("Err.NeedSoilMat", string.Join(Loc.Get("Common.SemiSep"), missingSoil)));
            if (!meshOnly && !ScriptGenerator.IsSeepage(Project))
                SoilMaterialMix.ThrowIfMultipleNonlinear(Project);
            if (!meshOnly && ScriptGenerator.IsSrm(Project))
                SoilMaterialMix.ThrowIfElasticSoilForSrm(Project);
            foreach (var w in StageService.WaterOverlapWarnings(Project))
                AppendLog("[warn] " + w);
            _geo.EnsureTopology(Project);
            _bl.Migrate(Project);
            var errs = _bl.Validate(Project);
            if (errs.Count > 0) throw new InvalidOperationException(Loc.Get("Err.Ref", string.Join("\n", errs)));
        }
        catch (Exception ex)
        {
            AppendLog("[error] " + ex.Message);
            if (!Headless) MessageBox.Show(ex.Message, Loc.Get("App.Name"), MessageBoxButton.OK, MessageBoxImage.Error);
            if (Project != null) Project.MeshRegionFilter = null;
            IsBusy = false;
            return false;
        }

        var solved = false;
        _endSolveUnlock = false;
        _runCts?.Dispose();
        _runCts = new CancellationTokenSource();
        var ct = _runCts.Token;
        var cancelled = false;
        // 快照选中面；GenerateMeshOnly 前仍保留，写出脚本时 ScriptGenerator 再 ∪ 已剖分面
        var meshSelSnapshot = Project.MeshRegionFilter?.ToList();

        try
        {
            if (!Headless) ShowSolveProgress?.Invoke();
            // 尊重分析窗「求解类型」：有施工阶段数据时仍允许静力等，勿自动改成 staged。
            Project.MeshRegionFilter = meshSelSnapshot;
            _db.Save(Project);
            MarkProjectClean();
            if (!meshOnly)
                RetiredBackendGuard.ThrowIfRetired();
            if (!meshOnly)
                RemovedDruckerPrager.ThrowIfPresent(Project);
            if (!meshOnly)
            {
                ClearStaleSolveResults(Project.ProjectPath);
                ClearPostIfResultMissing();
            }
            // 非 --all：按 SolveTarget 过滤/缩放荷载与 disp 约束，再交给各 C# 求解器。
            var solveProject = Project;
            if (!meshOnly && !SolveAllCases)
            {
                var tg = string.IsNullOrWhiteSpace(Project.SolveTarget) ? "all" : Project.SolveTarget.Trim();
                if (!tg.Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    solveProject = SolveAllCasesCsharpSolve.CloneForTarget(Project, tg);
                    AppendLog($"[target] single-solve ApplyScaled -> {tg}");
                }
            }
            // 剖分：薄脚本 geo2d_mesh.py；弹性/摩尔-库仑/HS 静力 / HS staged / 简单 staged / 独立 SRM / 稳态渗流 / 特征模态：C# Tcl；其它求解：显式错误（禁止回落胖脚本）

            if (!meshOnly && SolveAllCasesCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (all-cases csharp-tcl)");
                void OnLineAll(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await SolveAllCasesCsharpSolve.RunAsync(Project, _db, OnLineAll, ct);
            }
            else if (!meshOnly && SolveAllCases)
            {
                throw new InvalidOperationException(
                    "solveAllCases/--all 无法走 C# Tcl（当前材料/结构/模式不受支持）；已禁止回落胖脚本 --all。");
            }
            else if (!meshOnly && ElasticStaticCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (elastic-static csharp-tcl)");
                void OnLine(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await ElasticStaticCsharpSolve.RunAsync(solveProject, _db, OnLine, ct);
            }
            else if (!meshOnly && DpStaticCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (dp-static csharp-tcl)");
                void OnLineDp(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await DpStaticCsharpSolve.RunAsync(solveProject, _db, OnLineDp, ct);
            }
            else if (!meshOnly && MixedStaticCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (mixed-static csharp-tcl)");
                void OnLineMixed(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await MixedStaticCsharpSolve.RunAsync(solveProject, _db, OnLineMixed, ct);
            }
            else if (!meshOnly && HsOpenseesCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (hs-static csharp-tcl)");
                void OnLineHs(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await HsOpenseesCsharpSolve.RunAsync(solveProject, _db, OnLineHs, ct);
            }
            else if (!meshOnly && HsStagedCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (hs-staged csharp-tcl)");
                void OnLineHsStaged(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await HsStagedCsharpSolve.RunAsync(solveProject, _db, OnLineHsStaged, ct);
            }
            else if (!meshOnly && StagedCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (staged csharp-tcl)");
                void OnLineStaged(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await StagedCsharpSolve.RunAsync(solveProject, _db, OnLineStaged, ct);
            }
            else if (!meshOnly && SrmCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (srm csharp-tcl)");
                void OnLineSrm(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await SrmCsharpSolve.RunAsync(solveProject, _db, OnLineSrm, ct);
            }
            else if (!meshOnly && SeepageCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (seepage-steady csharp-tcl)");
                void OnLineSeepage(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await SeepageCsharpSolve.RunAsync(solveProject, _db, OnLineSeepage, ct);
            }
            else if (!meshOnly && EigenCsharpSolve.ShouldUse(Project, SolveAllCases))
            {
                ProgressText = Loc.Get("Status.Solving");
                AppendLog("[run] (eigen-modal csharp-tcl)");
                void OnLineEigen(string line)
                {
                    void Apply()
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null) disp.Invoke(Apply);
                    else Apply();
                }
                await EigenCsharpSolve.RunAsync(solveProject, _db, OnLineEigen, ct);
            }
            else if (meshOnly)
            {
                var script = _scriptGen.GenerateMeshOnly(Project);
                // mesh_region_ids 已写入脚本；清空过滤器，避免后续求解误用
                Project.MeshRegionFilter = null;
                AppendLog($"[gen] {script}");
                var py = PythonRunner.FindPython(Project.ProjectPath)
                         ?? throw new FileNotFoundException(Loc.Get("Err.Python"));
                AppendLog($"[run] {py} (mesh-only thin)");
                ProgressText = Loc.Get("Status.Meshing");
                var code = await _runner.RunAsync(py, script, "", Project.ProjectPath,
                    line => Application.Current.Dispatcher.Invoke(() =>
                    {
                        AppendLog(line);
                        if (line.StartsWith('[')) ProgressText = line.Length > 80 ? line[..80] : line;
                    }), ct);
                AppendLog($"[run] exit={code}");
                if (code != 0) throw new InvalidOperationException(Loc.Get("Err.Script", code));
            }
            else
            {
                // 真真空：求解不再回落胖脚本 geo2d_model.py；能力不足须显式错误
                throw new InvalidOperationException(
                    "当前工程无法走任何 C# Tcl 求解器（材料/模式/结构/荷载/约束不受支持）。"
                    + "已禁止回落胖脚本；请检查分析模式与材料类型，或扩展对应 *CsharpSolve。");
            }

            ct.ThrowIfCancellationRequested();
            if (meshOnly)
            {
                var msh = Path.Combine(Project.ProjectPath, "mesh", "model.msh");
                if (!File.Exists(msh)) throw new InvalidDataException(Loc.Get("Err.MeshImport", msh));
                var generated = _meshReader.Read(msh);
                ImportMeshMap(msh, generated);
                _mesh = DisplayMesh(Project) ?? generated;
                Project.LoadedMeshPath = _mesh.SourcePath ?? msh;
                CheckQuality();
            }
            NotifyFeTargetCommandsCanExecute();
            RefreshScene();
            if (!meshOnly && !_endSolveUnlock)
            {
                var resultPath = Path.Combine(Project.ProjectPath, "results", "result.json");
                if (!File.Exists(resultPath))
                    throw new InvalidOperationException(Loc.Get("Err.NoResultFile"));
                LoadPostResults();
                if (Post.Current == null) throw new InvalidDataException(Loc.Get("Post.NoResult"));
                ReadResult(solveProject);
                RebuildTree(Project, _mesh);
                EnterResultsLocked(activatePost: true);
            }
            else
                RebuildTree(Project, _mesh);
            solved = true;
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            AppendLog("[run] " + Loc.Get("Status.SolveCancelled"));
            if (IsResultsLocked)
                UnlockModel();
            OnPropertyChanged(nameof(IsModelEditable));
            OnPropertyChanged(nameof(ShowPostUi));
            OnPropertyChanged(nameof(ShowModelLockUi));
        }
        catch (Exception ex)
        {
            AppendLog("[error] " + ex.Message);
            if (!Headless) MessageBox.Show(ex.Message, Loc.Get("App.Name"), MessageBoxButton.OK, MessageBoxImage.Error);
            ClearPostIfResultMissing();
        }
        finally
        {
            if (Project != null) Project.MeshRegionFilter = null;
            IsBusy = false;
            ProgressText = "";
            try { _runCts?.Dispose(); } catch { }
            _runCts = null;
            HideSolveProgress?.Invoke();
            if (cancelled && !IsResultsLocked)
                StatusText = Loc.Get("Status.SolveCancelled");
            OnPropertyChanged(nameof(IsModelEditable));
            UnlockModelCommand.NotifyCanExecuteChanged();
            LockModelCommand.NotifyCanExecuteChanged();
            CancelSolveCommand.NotifyCanExecuteChanged();
        }
        return solved && !cancelled;
    }

    /// <summary>
    /// 求解失败且结果文件已经不在时，清掉内存里的旧云图和结果锁，并重建结果树为无结果。
    /// </summary>
    private void ClearPostIfResultMissing()
    {
        if (Project == null) return;
        var resultPath = Path.Combine(Project.ProjectPath, "results", "result.json");
        if (File.Exists(resultPath)) return;
        ResultText = "";
        Post.ClearLoaded();
        Post.Active = false;
        IsResultsLocked = false;
        HasResultSession = false;
        RebuildTree(Project, _mesh);
        RefreshScene(fit: false);
    }

    /// <summary>
    /// 求解开始前删掉上一次的结果文件，避免失败后仍把旧云图当成这次的结果。
    /// 含弹性/摩尔-库仑 <c>stage_*.out</c> 与硬化土 <c>hs_stage_*.out</c>。
    /// </summary>
    private static void ClearStaleSolveResults(string projectPath)
    {
        var dir = Path.Combine(projectPath, "results");
        foreach (var name in new[] { "result.json", "post.json", "cases.json" })
        {
            var path = Path.Combine(dir, name);
            if (File.Exists(path)) File.Delete(path);
        }
        try
        {
            if (Directory.Exists(dir))
            {
                foreach (var pattern in new[] { "stage_*.out", "hs_stage_*.out" })
                {
                    foreach (var f in Directory.EnumerateFiles(dir, pattern))
                    {
                        try { File.Delete(f); } catch { /* ignore locked */ }
                    }
                }
            }
        }
        catch { /* ignore */ }
    }

    /// <summary>剖分后入库：geo_mesh_map + mesh_nodes/elements/edge_segs（网格三表不进 Undo）。</summary>
    private void ImportMeshMap(string msh, MeshGeometryData generated)
    {
        if (Project == null) return;
        var (nNodes, nElems, nSegs, nMap) = _db.ImportMeshAfterMeshing(Project, msh, generated)
            ?? throw new InvalidDataException(Loc.Get("Err.MeshImport", msh));
        var raw = GmshMeshReader.ReadEntityMapRaw(msh);
        if (raw != null)
        {
            var miss = Project.Edges.Count(e => !raw["edges"].ContainsKey(e.Id.ToString()));
            AppendLog($"[map] 几何→网格映射：点 {raw["points"].Count}/{Project.Points.Count}，边 {raw["edges"].Count}/{Project.Edges.Count}，区域 {raw["regions"].Count}" + (miss > 0 ? $"（{miss} 条边未映射）" : "")
                + $"；FE 节点 {nNodes}、单元 {nElems}、边段 {nSegs}、映射行 {nMap}");
        }
        else
            AppendLog($"[map] 无 entity_map，已写入 FE 节点 {nNodes}、单元 {nElems}、边段 {nSegs}");
    }

    private static double? ResultNumber(JsonElement root, string key) =>
        root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetDouble(out var value) && double.IsFinite(value) ? value : null;

    /// <summary>仅显示实际求得的支座反力，弹簧分项已包含在总反力中。</summary>
    private static string ReactionSummary(JsonElement root, bool staged)
    {
        if (ResultNumber(root, "reaction_Rx") is not double rx || ResultNumber(root, "reaction_Ry") is not double ry)
            return "";
        var summary = "\n" + Loc.Get(staged ? "Result.LastReactions" : "Result.Reactions", rx, ry);
        if (ResultNumber(root, "spring_Rx") is double sx && ResultNumber(root, "spring_Ry") is double sy &&
            ResultNumber(root, "spring_max_def_m") is double deformation)
            summary += "\n" + Loc.Get("Result.Springs", sx, sy, deformation * 1000);
        return summary;
    }

    internal void ReadResult(ProjectData solved)
    {
        var path = Path.Combine(Project!.ProjectPath, "results", "result.json");
        if (!File.Exists(path)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (doc.RootElement.TryGetProperty("analysis", out var an))
        {
            if (an.GetString() == "staged") { ReadStagedResult(doc.RootElement); return; }
            if (an.GetString() == "srm") { ReadSrmResult(doc.RootElement); return; }
            if (an.GetString() == "seepage") { ReadSeepageResult(doc.RootElement); return; }
            if (an.GetString() == "eigen") { ReadEigenResult(doc.RootElement); return; }
        }
        var uy = doc.RootElement.GetProperty("uy_surface_mm").GetDouble();
        var root = doc.RootElement;
        var txt = Loc.Get("Result.SurfaceUy", uy) + "\n" +
                  Loc.Get("Result.MeshSize", root.GetProperty("nnode"), root.GetProperty("nelem"));
        if (root.TryGetProperty("vtu", out var vtu) && vtu.ValueKind == JsonValueKind.String && File.Exists(vtu.GetString()))
            txt += $"\nVTU: {vtu.GetString()}";
        if (ResultNumber(root, "applied_Fx") is double fx && ResultNumber(root, "applied_Fy") is double fy)
            txt += "\n" + Loc.Get("Result.Applied", root.GetProperty("target").GetString() ?? "", fx, fy);
        txt += ReactionSummary(root, staged: false);
        var th = SolveAllCases ? null : TheoryService.SurfaceSettlementMm(solved);
        if (th is double t)
            txt += "\n" + Loc.Get(solved.Regions.Count > 1 ? "Result.Layered" : "Result.Confined", t)
                + "\n" + Loc.Get("Result.RelativeError", Math.Abs((uy + t) / t) * 100);
        ResultText = txt;
        AppendLog("[result] " + txt.Replace("\n", " | "));
        StatusText = Loc.Get("Status.Solved", uy);
    }

    // ================================================== 自动化入口（命令行，与菜单同一代码路径）
    /// <summary>测试/自动化：重命名输入。(title, current) => newName；null=取消。</summary>
    public Func<string, string, string?>? AskRenameText { get; set; }

    public bool Headless { get; set; }

    /// <summary>用算例参数 JSON 建工程。随后的 --mesh / --solve 与界面同一条路径。</summary>
    public void LoadExampleParams(string jsonPath, string folder)
    {
        var data = _db.CreateNew(folder);
        ExampleParamsImporter.Apply(data, File.ReadAllText(jsonPath));
        _db.Save(data);
        ApplyProject(_db.Load(data.DbPath));
        AppendLog($"[params] {jsonPath}");
    }

    public void CreateRectGravityProject(string folder)
    {
        var data = _db.CreateNew(folder);
        data.Materials.Add(new MaterialModel { Id = 1, Name = "soil_elastic", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        data.Regions.Add(new RegionModel { Id = 1, Name = "soil_body", MaterialId = 1, GeomType = "rectangle", X0 = 0, Y0 = -10, Width = 20, Height = 10 });
        data.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base_fixed", Edge = "bottom", FixUx = 1, FixUy = 1 });
        data.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left_roller", Edge = "left", FixUx = 1, FixUy = 0 });
        data.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right_roller", Edge = "right", FixUx = 1, FixUy = 0 });
        data.Loads.Add(new LoadModel { Id = 1, Name = "gravity", Type = "gravity", Gx = 0, Gy = -9.81 });
        var ms = data.MeshSettings.FirstOrDefault() ?? new MeshSettingsModel { Id = 1 };
        ms.Lc = 1.0; ms.Nx = 20; ms.Ny = 10;
        if (data.MeshSettings.Count == 0) data.MeshSettings.Add(ms);
        _db.Save(data);
        ApplyProject(_db.Load(data.DbPath));
        AppendLog($"[new] 矩形自重工程：{folder}");
    }

    /// <summary>验收算例（与 GUI 坐标输入同一几何内核路径）。
    /// layered_slope：下层水平 + 上层带斜坡；layered_flat_same / layered_flat_diff：水平两层（同/异材料）；hole：矩形中圆孔。</summary>
    public void CreateCaseProject(string caseName, string folder, bool unstructured = false)
    {
        var p = _db.CreateNew(folder);
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil_upper", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        if (caseName is "layered_slope" or "layered_flat_diff" or "faces_blank")
            p.Materials.Add(new MaterialModel { Id = 2, Name = "soil_lower", Type = "ElasticIsotropic", E = 60e6, Nu = 0.3, Rho = 2000 });
        long lower = p.Materials.Count > 1 ? 2 : 1;
        switch (caseName)
        {
            case "layered_slope":
                _geo.AddLoopRegion(p, "lower_layer", lower, _geo.BuildLoop(p, new[] { (0.0, -20.0), (40.0, -20.0), (40.0, -10.0), (0.0, -10.0) }));
                _geo.AddLoopRegion(p, "upper_slope", 1, _geo.BuildLoop(p, new[] { (0.0, -10.0), (40.0, -10.0), (40.0, -5.0), (25.0, -5.0), (15.0, 0.0), (0.0, 0.0) }));
                break;
            case "layered_flat_same":
            case "layered_flat_diff":
                _geo.AddLoopRegion(p, "lower_layer", lower, _geo.BuildLoop(p, new[] { (0.0, -10.0), (20.0, -10.0), (20.0, -5.0), (0.0, -5.0) }));
                _geo.AddLoopRegion(p, "upper_layer", 1, _geo.BuildLoop(p, new[] { (0.0, -5.0), (20.0, -5.0), (20.0, 0.0), (0.0, 0.0) }));
                break;
            case "hole":
                var r = _geo.AddLoopRegion(p, "soil_with_hole", 1, _geo.BuildLoop(p, new[] { (0.0, -10.0), (20.0, -10.0), (20.0, 0.0), (0.0, 0.0) }));
                _geo.AddHole(p, r.Id, _geo.CircleLoop(p, 10, -5, 2));
                foreach (var e in p.Edges.Where(e => e.Kind == "arc")) e.Name = "hole_1";
                break;
            case "faces_blank": break; // 只有材料/边界/自重，几何由画线脚本 + “生成面”建立（第 3 步③验收）
            default: throw new ArgumentException(Loc.Get("Err.Case", caseName));
        }
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base_fixed", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left_roller", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right_roller", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "gravity", Type = "gravity", Gx = 0, Gy = -9.81 });
        var ms = p.MeshSettings.FirstOrDefault() ?? new MeshSettingsModel { Id = 1 };
        ms.Lc = caseName == "hole" ? 0.8 : 1.0; ms.Nx = null; ms.Ny = null; ms.ElementType = "quad";
        if ((caseName.StartsWith("layered_flat") || caseName == "faces_blank") && !unstructured) { ms.Nx = 20; ms.Ny = 10; } // 与单层矩形同一结构化网格
        if (p.MeshSettings.Count == 0) p.MeshSettings.Add(ms);
        if (caseName == "hole") p.Refinements.Add(new MeshRefinementModel { Id = 1, Target = "edge", Name = "hole_1", Lc = 0.3 });
        _db.Save(p);
        ApplyProject(_db.Load(p.DbPath));
        AppendLog($"[new] 算例 {caseName}：{folder}");
    }

    public void SetElementType(string t) { MeshSettings.ElementType = t; }

    public void TryAutoOpenDefaultProject(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { if (File.Exists(Path.Combine(path, "project.db")) || File.Exists(path)) LoadFromPath(path); } catch { }
    }

    // ================================================== 内部
    internal void LoadFromPath(string path) => ApplyProject(_db.Load(path));

    /// <summary>同一工程目录只允许一个进程编辑。再次打开当前工程则沿用已持有的锁。</summary>
    private void HoldProjectLock(string projectDir)
    {
        var full = Path.GetFullPath(projectDir);
        if (_projectLock != null && string.Equals(_projectLockDir, full, StringComparison.OrdinalIgnoreCase))
            return;
        ProjectSessionLock next;
        try { next = ProjectSessionLock.Acquire(full); }
        catch (IOException)
        {
            throw new IOException(Loc.Get("Err.ProjectInUse"));
        }
        _projectLock?.Dispose();
        _projectLock = next;
        _projectLockDir = full;
    }

    private void ApplyProject(ProjectData data)
    {
        HoldProjectLock(data.ProjectPath);
        _untitled = false;
        bool topo = _geo.EnsureTopology(data);
        bool bl = _bl.Migrate(data);
        int layerMig = GeomGroups.MigrateFaceLayersFromMeshGroup(data);
        int propMig = GeomGroups.MigrateFacePropsFromMaterial(data);
        if (topo || bl || layerMig > 0 || propMig > 0)
        {
            _db.Save(data); // 旧工程迁移：拓扑 / 几何组与网格组分离 / 面材料→二维属性
            if (topo || bl)
                AppendLog(Loc.Get("Migrate.Topology", data.Points.Count, data.Edges.Count, data.Loops.Count));
            if (layerMig > 0)
                AppendLog($"[migrate] 面几何组 Layer 自 MeshGroup 迁入 {layerMig} 个（网格组树不再显示几何组名）");
            if (propMig > 0)
                AppendLog($"[migrate] 面材料迁入二维属性 FaceProp {propMig} 个");
        }
        _mesh = DisplayMesh(data);
        data.LoadedMeshPath = _mesh?.SourcePath;
        Visibility.Clear();
        Project = data;
        UnitStatusText = UnitDisplay.Format(data);
        BoundDispLengthUnit = UnitDisplay.LengthOf(data);
        Reset(Materials, data.Materials);
        Reset(Regions, data.Regions);
        Reset(Boundaries, data.Boundaries);
        Reset(Loads, data.Loads);
        Reset(Constraints, data.Constraints);
        Reset(SeepageBcs, data.SeepageBcs);
        Reset(Cases, data.Cases);
        Reset(Combos, data.Combos);
        // 空工程不预置桩/墙/钢模板。仅对已有模板补截面与结构材料（旧工程迁移）。
        if (data.StructTemplates.Count > 0)
        {
            var secBefore = data.Sections.Count;
            var matBefore = data.Materials.Count;
            var linkBefore = data.StructTemplates.Select(t => (t.SectionId, t.MaterialId)).ToList();
            SectionLibrary.Adopt(data);
            bool structMigrated = data.Sections.Count != secBefore || data.Materials.Count != matBefore
                || data.StructTemplates.Where((t, i) => i < linkBefore.Count && (t.SectionId != linkBefore[i].SectionId || t.MaterialId != linkBefore[i].MaterialId)).Any();
            if (structMigrated && !string.IsNullOrWhiteSpace(data.DbPath))
            {
                _db.Save(data);
                AppendLog($"[migrate] 截面 {data.Sections.Count}，结构模板已指向截面与材料");
            }
        }
        Reset(Materials, data.Materials);
        Reset(Sections, data.Sections);
        Reset(StructTemplates, data.StructTemplates);
        Reset(FaceProps, data.FaceProps);
        SolveTarget = data.SolveTarget;
        LoadStages(data);
        RefreshLists();
        Reset(Refinements, data.Refinements);
        if (data.MeshSettings.Count == 0) data.MeshSettings.Add(new MeshSettingsModel { Id = 1 });
        MeshSettings = data.MeshSettings[0];
        ResultText = "";
        WindowTitle = MakeWindowTitle(Path.GetFileName(data.ProjectPath.TrimEnd('\\', '/')));
        if (!_untitled && !Headless) RecentStore.Remember(data.DbPath);
        RefreshRecentMenus();
        ResetDrawing();
        if (_post != null) { _post.Active = false; LoadPostResults(); }
        RefreshScene();
        RebuildTree(data, _mesh);
        NotifyFeTargetCommandsCanExecute();
        RebuildProperties(null);
        MarkProjectClean();
    }

    /// <summary>
    /// 视口和模型树使用的网格。库里已有单元时用 mesh_*；只有 model.msh 时先入库再显示，使两边一致。
    /// </summary>
    private MeshGeometryData? DisplayMesh(ProjectData data)
    {
        var dbPath = string.IsNullOrWhiteSpace(data.DbPath) ? data.ProjectPath : data.DbPath;
        MeshTablesData tables;
        try { tables = _db.LoadMeshTables(dbPath); }
        catch (IOException) { tables = new MeshTablesData(); }
        catch (InvalidOperationException) { tables = new MeshTablesData(); }

        var file = _meshReader.TryFindAndRead(data.ProjectPath);
        var fromDb = MeshTableGeometry.ToDisplay(tables);
        if (fromDb != null)
        {
            if (!string.IsNullOrWhiteSpace(file?.SourcePath))
                fromDb.SourcePath = file.SourcePath;
            return fromDb;
        }
        if (file == null || string.IsNullOrWhiteSpace(file.SourcePath))
            return file;
        try
        {
            if (_db.ImportMeshAfterMeshing(data, file.SourcePath, file) == null)
                return file;
        }
        catch (InvalidDataException ex)
        {
            AppendLog("[map] " + ex.Message);
            return file;
        }
        fromDb = MeshTableGeometry.ToDisplay(_db.LoadMeshTables(dbPath));
        if (fromDb == null) return file;
        fromDb.SourcePath = file.SourcePath;
        return fromDb;
    }

    /// <summary>加载工程时改分析类型开关，不要中途写库。</summary>
    private int _suspendPersist;

    /// <summary>把当前内存工程写入 project.db，并记为已保存。树和视口已经按这份工程刷新。</summary>
    private void PersistProject()
    {
        if (_suspendPersist > 0) return;
        if (Project == null || string.IsNullOrWhiteSpace(Project.DbPath)) return;
        _db.Save(Project);
        MarkProjectClean();
    }

    private void SyncBack()
    {
        if (Project == null) return;
        Project.Materials = Materials.ToList();
        var matIds = Materials.Select(m => m.Id).ToHashSet();
        foreach (var r in Regions)
            if (r.MaterialId is long mid && !matIds.Contains(mid)) r.MaterialId = SoilMaterial.PreferredId(Materials);
        var regIds = Regions.Select(r => r.Id).ToHashSet();
        foreach (var l in Loads)
            if (l.RegionId is long rid && !regIds.Contains(rid)) l.RegionId = null;
        Project.Regions = Regions.ToList();
        Project.Boundaries = Boundaries.ToList();
        Project.Constraints = Constraints.ToList();
        Project.SeepageBcs = SeepageBcs.ToList();
        Project.Cases = Cases.ToList();
        Project.Combos = Combos.ToList();
        Project.SolveTarget = string.IsNullOrWhiteSpace(SolveTarget) ? "all" : SolveTarget;
        Project.Loads = Loads.ToList();
        Project.Refinements = Refinements.ToList();
        Project.Sections = Sections.ToList();
        foreach (var stpl in StructTemplates)
            if (stpl.MaterialId is long mid && Materials.FirstOrDefault(m => m.Id == mid)?.E is double eMat)
                stpl.E = eMat;
        Project.StructTemplates = StructTemplates.ToList();
        Project.FaceProps = FaceProps.ToList();
        Project.MeshSettings = new List<MeshSettingsModel> { MeshSettings };
        SyncStages(Project);
    }

    private void RefreshLists()
    {
        if (Project == null) return;
        void Sync<T>(ObservableCollection<T> c, IEnumerable<T> src) { var l = src.ToList(); if (!c.SequenceEqual(l)) Reset(c, l); }
        Sync(GeoTargets, BoundaryLoadService.GeoTargets(Project));
        var st = SolveTarget;
        Sync(SolveTargets, BoundaryLoadService.SolveTargets(Project));
        SolveTarget = SolveTargets.Contains(st) ? st : "all";
        Sync(CaseIds, Project.Cases.Select(c => c.Id));
        RefreshSoilMaterials();
        RefreshMeshGroupNames();
        RefreshConstraintGroupNames();
        RefreshSeepageGroupNames();
        RefreshLoadGroupNames();
        RefreshBoundTargets();
        RebuildLoadTargetKindChoices();
        RefreshLoadTargets();
        RefreshGeomWorkflow();
    }

    void RefreshGeomWorkflow()
    {
        if (Project == null) { GeomWorkflowText = ""; return; }
        var miss = SoilMaterial.FacesMissingSoil(Project).Count;
        GeomWorkflowText = Loc.Get("Geom.Workflow", Project.Edges.Count, Project.Regions.Count, miss);
    }

    private void RefreshMeshGroupNames()
    {
        if (Project == null) { MeshGroupNames.Clear(); return; }
        Reset(MeshGroupNames, MeshControlService.CatalogNames(Project));
        _drawing?.RefreshMeshGroups();
    }

    /// <summary>网格划分窗赋组后：刷新组名列表（下拉）、重建模型树「网格组」节点，并同步施工阶段窗「组数据」。</summary>
    public void NotifyMeshGroupsChanged()
    {
        RefreshMeshGroupNames();
        if (Project != null)
            RebuildTree(Project, _mesh);
        _stageTool?.RefreshGroupCatalog();
    }


    /// <summary>切换栅格显示。</summary>
    [RelayCommand]
    private void ToggleGrid() => ShowGrid = !ShowGrid;

    /// <summary>切换原点（零点）显示。</summary>
    [RelayCommand]
    private void ToggleOrigin() => ShowOrigin = !ShowOrigin;

    /// <summary>切换节点编号显示。</summary>
    [RelayCommand]
    private void ToggleNodeNumbers() => ShowNodeNumbers = !ShowNodeNumbers;

    /// <summary>切换单元编号显示。</summary>
    [RelayCommand]
    private void ToggleElementNumbers() => ShowElementNumbers = !ShowElementNumbers;

    /// <summary>打开/关闭网格搜索输入。</summary>
    [RelayCommand]
    private void ToggleMeshSearch()
    {
        MeshSearchOpen = !MeshSearchOpen;
        if (!MeshSearchOpen)
        {
            Visibility.HighlightNodeId = null;
            Visibility.HighlightElementIndex = null;
            RefreshScene(fit: false);
        }
    }

    /// <summary>按号搜索并高亮节点或单元。格式：N12 / E3 / 纯数字（先节点后单元）。</summary>
    [RelayCommand]
    private void SearchMesh()
    {
        var raw = (MeshSearchText ?? "").Trim();
        if (raw.Length == 0) { AppendLog(Loc.Get("Sel.Search.Empty")); return; }
        if (_mesh == null) { AppendLog(Loc.Get("Sel.Search.NoMesh")); return; }
        Visibility.HighlightNodeId = null;
        Visibility.HighlightElementIndex = null;
        var up = raw.ToUpperInvariant();
        bool ok = false;
        if (up.StartsWith("N") && int.TryParse(up[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var nid))
        {
            if (_mesh.Nodes.ContainsKey(nid)) { Visibility.HighlightNodeId = nid; ok = true; AppendLog(Loc.Get("Sel.Search.Node", nid)); }
        }
        else if (up.StartsWith("E") && int.TryParse(up[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var e1) && e1 >= 1)
        {
            var idx = e1 - 1;
            if (idx < _mesh.Elements.Count) { Visibility.HighlightElementIndex = idx; ok = true; AppendLog(Loc.Get("Sel.Search.Elem", e1)); }
        }
        else if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
        {
            if (_mesh.Nodes.ContainsKey(n)) { Visibility.HighlightNodeId = n; ok = true; AppendLog(Loc.Get("Sel.Search.Node", n)); }
            else if (n >= 1 && n - 1 < _mesh.Elements.Count) { Visibility.HighlightElementIndex = n - 1; ok = true; AppendLog(Loc.Get("Sel.Search.Elem", n)); }
        }
        if (!ok) AppendLog(Loc.Get("Sel.Search.Miss", raw));
        RefreshScene(fit: false);
    }

        private void EnsureProjectColors()
    {
        if (Project == null) return;
        var assigned = false;
        foreach (var m in Project.Materials) assigned |= ColorAssign.EnsureMaterial(m, Project);
        foreach (var f in Project.FaceProps) assigned |= ColorAssign.EnsureFaceProp(f, Project);
        foreach (var t in Project.StructTemplates) assigned |= ColorAssign.EnsureTemplate(t, Project);
        var metaBefore = Project.Meta.Count;
        foreach (var g in MeshControlService.Groups(Project))
            _ = ColorAssign.MeshGroupColor(Project, g.Name);
        if (assigned || Project.Meta.Count != metaBefore) PersistProject();
    }

private void RefreshScene(bool fit = true)
    {
        if (Project == null) return;
        EnsureProjectColors();
        Visibility.WorkTab = WorkTabIndex;
        var displayMesh = MeshDisplayConsistency.ForDisplay(Project, _mesh);
        var sc = _sceneBuilder.Build(Project, displayMesh, _badElements, Visibility, ViewportColorMode);
        if (_post is { Active: true } && WorkTabLayers.ShowPost(WorkTabIndex))
            Geo2D.App.Post.PostSceneBuilder.Apply(sc, _post);
        sc.Fit = fit;
        Scene = sc;
        StatusText = Scene.StatusText;
        _drawing?.Invalidate();
    }

    /// <summary>切换界面语言（zh-CN / en-US），即时生效并记住偏好。</summary>
    [RelayCommand]
    private void SetLanguage(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture)) return;
        Loc.SetCulture(culture);
        RefreshLocalizedUi();
        AppendLog(Loc.Get("Log.LanguageChanged", Loc.Current));
    }

    /// <summary>语言切换后刷新代码生成的文案（树、属性、提示、单位、状态）。</summary>
    private void RefreshLocalizedUi()
    {
        UnitStatusText = UnitDisplay.Format(Project);
        BoundDispLengthUnit = UnitDisplay.LengthOf(Project);
        if (Project == null)
            StatusText = Loc.Get("Status.NeedProject");
        else
        {
            if (_untitled)
            {
                WindowTitle = MakeWindowTitle(Loc.Get("Main.Untitled"));
                StatusText = Loc.Get("Status.Untitled");
            }
            RebuildTree(Project, _mesh);
            RebuildProperties(SelectedNode);
            RefreshScene(fit: false);
        }
        RefreshPropItems();
        _drawing?.RefreshLanguage();
        if (_geometryTool != null) GeometryTool.RefreshLanguage();
        if (_stageTool != null) StageTool.Refresh();
        _post?.RefreshLanguage();
    }

    /// <summary>把当前所选土材料赋给视口所选面。</summary>
    [RelayCommand]
    private void AssignMaterialToFaces()
    {
        if (Project == null) return;
        var mid = SoilMaterial.PreferredId(Materials, SelectedMaterial) ?? EnsureSoilId();
        if (!Drawing.AssignSoilToSelection(mid) && !string.IsNullOrEmpty(Drawing.LastMessage) && !Headless)
            MessageBox.Show(Drawing.LastMessage, Loc.Get("App.Name"));
    }

    /// <summary>把视口所选面加入当前网格组名（空则从组移除）。</summary>
    [RelayCommand]
    private void AssignGroupToFaces()
    {
        if (Project == null) return;
        Drawing.MeshGroupText = SelectedMeshGroupName ?? Drawing.MeshGroupText ?? "";
        Drawing.AssignMeshGroup();
    }

    /// <summary>工程树材料节点：赋给当前所选面。</summary>
    [RelayCommand]
    private void AssignMaterialFromTree(TreeNodeViewModel? node)
    {
        if (node?.Payload is not MaterialModel mat || Project == null) return;
        var live = Materials.FirstOrDefault(m => m.Id == mat.Id) ?? mat;
        SelectedMaterial = live;
        if (!SoilMaterial.IsSoil(live))
        {
            if (!Headless) MessageBox.Show(Loc.Get("Err.StructToFace", live.Name), Loc.Get("App.Name"));
            return;
        }
        if (!Drawing.AssignSoilToSelection(live.Id) && !string.IsNullOrEmpty(Drawing.LastMessage) && !Headless)
            MessageBox.Show(Drawing.LastMessage, Loc.Get("App.Name"));
    }

    /// <summary>工程树网格组节点：把所选面加入该组。</summary>
    [RelayCommand]
    private void AssignGroupFromTree(TreeNodeViewModel? node)
    {
        if (node?.Payload is not string gname || Project == null) return;
        SelectedMeshGroupName = gname;
        Drawing.MeshGroupText = gname;
        Drawing.AssignMeshGroup();
    }

    /// <summary>工程树：所选面退出网格组，或区域节点退出其所在组。</summary>
    [RelayCommand]
    private void RemoveGroupFromTree(TreeNodeViewModel? node)
    {
        if (Project == null || node == null) return;
        if (node.Payload is RegionModel r)
        {
            r.MeshGroup = null;
            CommitProject();
            AppendLog("[tree] " + Loc.Get("Tree.LeftGroup", r.Name));
            return;
        }
        Drawing.UngroupFaces();
    }

    /// <summary>工程树：解散整个网格组。</summary>
    [RelayCommand]
    private void DissolveGroupFromTree(TreeNodeViewModel? node)
    {
        if (Project == null || node?.Payload is not string gname) return;
        var n = MeshControlService.DissolveGroup(Project, gname);
        CommitProject();
        AppendLog("[tree] " + Loc.Get("Tree.DissolvedGroup", gname, n));
    }

    /// <summary>模型树 F2/右键：重命名几何组或网格组。</summary>
    [RelayCommand]
    private void RenameGroupFromTree(TreeNodeViewModel? node)
    {
        if (Project == null || node?.Payload is not string oldName) return;
        if (node.Category is not ("geomgroup" or "meshgroup")) return;
        var title = Loc.Get(node.Category == "geomgroup" ? "Tree.RenameGeomGroup" : "Tree.RenameMeshGroup");
        var proposed = PromptRename(title, oldName);
        if (proposed == null) return;
        if (node.Category == "geomgroup")
        {
            var (ok, err, n) = GeomGroups.Rename(Project, oldName, proposed);
            if (!ok)
            {
                var msg = Loc.Get(err ?? "Tree.Rename.Empty");
                if (err == "Tree.Rename.Conflict") msg = Loc.Get("Tree.Rename.Conflict", proposed);
                if (!Headless) MessageBox.Show(msg, Loc.Get("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
                AppendLog("[tree] " + msg);
                return;
            }
            if (Drawing.DrawGeomGroup == oldName) Drawing.DrawGeomGroup = proposed.Trim();
            if (Drawing.FaceGeomGroup == oldName) Drawing.FaceGeomGroup = proposed.Trim();
            CommitProject();
            AppendLog("[tree] " + Loc.Get("Tree.RenamedGeomGroup", oldName, proposed.Trim(), n));
        }
        else
        {
            var (ok, err, n) = MeshControlService.RenameGroup(Project, oldName, proposed);
            if (!ok)
            {
                var msg = Loc.Get(err ?? "Tree.Rename.Empty");
                if (err == "Tree.Rename.Conflict") msg = Loc.Get("Tree.Rename.Conflict", proposed);
                if (!Headless) MessageBox.Show(msg, Loc.Get("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
                AppendLog("[tree] " + msg);
                return;
            }
            if (Visibility.HiddenMeshGroups.Remove(oldName))
                Visibility.HiddenMeshGroups.Add(proposed.Trim());
            if (SelectedMeshGroupName == oldName) SelectedMeshGroupName = proposed.Trim();
            if (Drawing.MeshGroupText == oldName) Drawing.MeshGroupText = proposed.Trim();
            CommitProject();
            AppendLog("[tree] " + Loc.Get("Tree.RenamedMeshGroup", oldName, proposed.Trim(), n));
        }
    }

    /// <summary>弹出重命名框；AskRenameText 可注入（单测）；取消返回 null。</summary>
    private string? PromptRename(string title, string current)
    {
        if (AskRenameText != null) return AskRenameText(title, current);
        if (Headless) return null;
        var owner = Application.Current?.MainWindow;
        var w = new Window
        {
            Title = title,
            Width = 380,
            Height = 150,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner,
            ResizeMode = ResizeMode.NoResize,
            Background = System.Windows.Media.Brushes.WhiteSmoke
        };
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = Loc.Get("Tree.Rename.Prompt"), Margin = new Thickness(0, 0, 0, 6) });
        var tb = new TextBox { Text = current, MinHeight = 24 };
        panel.Children.Add(tb);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        string? result = null;
        var ok = new Button { Content = Loc.Get("Common.OK"), Width = 72, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = Loc.Get("Common.Cancel"), Width = 72, IsCancel = true };
        ok.Click += (_, _) => { result = tb.Text; w.DialogResult = true; };
        cancel.Click += (_, _) => { w.DialogResult = false; };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        w.Content = panel;
        w.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        return w.ShowDialog() == true ? result : null;
    }


    
    /// <summary>工程树右键：是否可删除（叶子数据对象或可删组；分类标题不可删）。</summary>
    public static bool CanDeleteFromTree(TreeNodeViewModel? node)
    {
        if (node == null) return false;
        return node.Payload switch
        {
            ConstraintModel => true,
            LoadModel => true,
            SeepageBcModel => true,
            MaterialModel => true,
            FaceProp => true,
            StructTemplate => true,
            LoadCaseModel => true,
            AnalysisCaseModel => true,
            LoadComboModel => true,
            MeshRefinementModel => true,
            StageModel => true,
            StageItemModel => true,
            StructMember => true,
            GeoEdge => true,
            GeoPoint => true,
            RegionModel => true,
            string when node.Category is "constraint" or "load" or "seepage_bc" or "meshgroup" or "geomgroup"
                => true,
            _ => false
        };
    }

    /// <summary>注入确认框（单测）；返回 true=确认删除。</summary>
    public Func<string, bool>? AskConfirmDelete { get; set; }

    /// <summary>工程树右键删除：复用现有集合删除 / 几何 DeleteSelected / 解散网格组，经 ApplyEdits 或 Drawing 入撤销。</summary>
    [RelayCommand]
    private void DeleteFromTree(TreeNodeViewModel? node)
    {
        if (Project == null || node == null || !CanDeleteFromTree(node)) return;
        switch (node.Payload)
        {
            case ConstraintModel c:
            {
                if (_boundSession is { IsSeepage: false } && _boundSession.Constraint?.Id == c.Id) DiscardBoundSession();
                var live = Constraints.FirstOrDefault(x => x.Id == c.Id) ?? c;
                Constraints.Remove(live);
                if (SelectedConstraint?.Id == live.Id) SelectedConstraint = null;
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case SeepageBcModel s:
            {
                if (_boundSession is { IsSeepage: true } && _boundSession.Seepage?.Id == s.Id) DiscardBoundSession();
                var live = SeepageBcs.FirstOrDefault(x => x.Id == s.Id) ?? s;
                SeepageBcs.Remove(live);
                if (SelectedSeepageBc?.Id == live.Id) SelectedSeepageBc = null;
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case LoadModel l:
            {
                if (_loadSession != null && _loadSession.Load.Id == l.Id) DiscardLoadSession();
                var live = Loads.FirstOrDefault(x => x.Id == l.Id) ?? l;
                Loads.Remove(live);
                if (SelectedLoad?.Id == live.Id) SelectedLoad = null;
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case MaterialModel m:
            {
                var live = Materials.FirstOrDefault(x => x.Id == m.Id) ?? m;
                var keepTab = SideTreeTabIndex;
                var remainId = Materials.FirstOrDefault(x => x.Id != live.Id)?.Id;
                Materials.Remove(live);
                if (SelectedMaterial?.Id == live.Id) SelectedMaterial = null;
                RefreshSoilMaterials();
                ApplyEdits();
                EnsureSideTreeTab(keepTab);
                SelectModelTreeAfterDelete("material", remainId);
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case FaceProp fp:
            {
                var live = FaceProps.FirstOrDefault(x => x.Id == fp.Id) ?? fp;
                var keepTab = SideTreeTabIndex;
                var remainId = FaceProps.FirstOrDefault(x => x.Id != live.Id)?.Id;
                FaceProps.Remove(live);
                ApplyEdits();
                RefreshPropItems();
                EnsureSideTreeTab(keepTab);
                SelectModelTreeAfterDelete("faceprop", remainId);
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case StructTemplate st:
            {
                if (Project.StructMembers.Any(mem => mem.TemplateId == st.Id))
                {
                    if (!Headless) MessageBox.Show(Loc.Get("Prop.InUse"), Loc.Get("App.Name"));
                    return;
                }
                var live = StructTemplates.FirstOrDefault(x => x.Id == st.Id) ?? st;
                StructTemplates.Remove(live);
                if (live.SectionId is long sid && StructTemplates.All(x => x.SectionId != sid))
                {
                    var sec = Sections.FirstOrDefault(s => s.Id == sid);
                    if (sec != null) Sections.Remove(sec);
                }
                var keepTabSt = SideTreeTabIndex;
                ApplyEdits();
                RefreshPropItems();
                EnsureSideTreeTab(keepTabSt);
                SelectModelTreeAfterDelete("stemplate", null);
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case AnalysisCaseModel ac:
            {
                var liveAc = Project.AnalysisCases.FirstOrDefault(x => x.Id == ac.Id) ?? ac;
                if (!ConfirmDelete(Loc.Get("Tree.Delete.Confirm", liveAc.Name))) return;
                Project.AnalysisCases.Remove(liveAc);
                if (Project.ActiveAnalysisCaseId == liveAc.Id) Project.ActiveAnalysisCaseId = null;
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", liveAc.Name));
                return;
            }
            case LoadCaseModel cs:
            {
                if (Cases.Count <= 1)
                {
                    if (!Headless) MessageBox.Show(Loc.Get("Tree.Delete.LastCase"), Loc.Get("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var live = Cases.FirstOrDefault(x => x.Id == cs.Id) ?? cs;
                if (!ConfirmDelete(Loc.Get("Tree.Delete.Confirm", live.Name))) return;
                Cases.Remove(live);
                if (SelectedCase?.Id == live.Id) SelectedCase = null;
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case LoadComboModel cb:
            {
                var live = Combos.FirstOrDefault(x => x.Id == cb.Id) ?? cb;
                Combos.Remove(live);
                if (SelectedCombo?.Id == live.Id) SelectedCombo = null;
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case MeshRefinementModel rf:
            {
                var live = Refinements.FirstOrDefault(x => x.Id == rf.Id) ?? rf;
                Refinements.Remove(live);
                if (SelectedRefinement?.Id == live.Id) SelectedRefinement = null;
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case StageModel stg:
            {
                var live = Stages.FirstOrDefault(x => x.Id == stg.Id) ?? stg;
                if (!ConfirmDelete(Loc.Get("Tree.Delete.Confirm", live.Name))) return;
                Stages.Remove(live);
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", live.Name));
                return;
            }
            case StageItemModel it:
            {
                var owner = Stages.FirstOrDefault(s => s.Id == it.StageId) ?? Stages.FirstOrDefault(s => s.Items.Contains(it));
                if (owner == null) return;
                owner.Items.Remove(it);
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", it.Display));
                return;
            }
            case StructMember mem:
            {
                Drawing.SelectedMembers.Clear();
                Drawing.SelectedMembers.Add(mem.Id);
                Drawing.Selection.Clear();
                Drawing.DeleteStruct();
                AppendLog("[tree] " + Loc.Get("Tree.Deleted", mem.Name));
                return;
            }
            case GeoEdge e:
            {
                Drawing.Selection.Clear();
                Drawing.SelectedPoints.Clear();
                Drawing.SelectedRegions.Clear();
                Drawing.Selection.Add(e.Id);
                Drawing.DeleteSelected();
                return;
            }
            case GeoPoint q:
            {
                Drawing.Selection.Clear();
                Drawing.SelectedPoints.Clear();
                Drawing.SelectedRegions.Clear();
                Drawing.SelectedPoints.Add(q.Id);
                Drawing.DeleteSelected();
                return;
            }
            case RegionModel r:
            {
                Drawing.Selection.Clear();
                Drawing.SelectedPoints.Clear();
                Drawing.SelectedRegions.Clear();
                Drawing.SelectedRegions.Add(r.Id);
                Drawing.DeleteSelected();
                return;
            }
            case string gname when node.Category == "constraint":
            {
                var members = Constraints.Where(c => c.Group == gname).ToList();
                if (members.Count == 0) return;
                if (!ConfirmDelete(Loc.Get("Tree.Delete.ConfirmGroup", BoundGroups.DisplayName(gname), members.Count))) return;
                foreach (var c in members) Constraints.Remove(c);
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.DeletedGroup", BoundGroups.DisplayName(gname), members.Count));
                return;
            }
            case string gname when node.Category == "load":
            {
                var members = Loads.Where(l => l.Group == gname).ToList();
                if (members.Count == 0) return;
                if (!ConfirmDelete(Loc.Get("Tree.Delete.ConfirmGroup", LoadGroups.DisplayName(gname), members.Count))) return;
                foreach (var l in members) Loads.Remove(l);
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.DeletedGroup", LoadGroups.DisplayName(gname), members.Count));
                return;
            }
            case string gname when node.Category == "seepage_bc":
            {
                var members = SeepageBcs.Where(c => c.Group == gname).ToList();
                if (members.Count == 0) return;
                if (!ConfirmDelete(Loc.Get("Tree.Delete.ConfirmGroup", SeepageGroups.DisplayName(gname), members.Count))) return;
                foreach (var c in members) SeepageBcs.Remove(c);
                ApplyEdits();
                AppendLog("[tree] " + Loc.Get("Tree.DeletedGroup", SeepageGroups.DisplayName(gname), members.Count));
                return;
            }
            case string gname when node.Category == "meshgroup":
            {
                // 删网格组 = 删组 + 组内 FE 网格/结构构件；若施工阶段仍引用则阻止并提示（不静默无效）
                var stageRefs = MeshControlService.StagesReferencingGroup(Project, gname);
                if (stageRefs.Count > 0)
                {
                    var blocked = Loc.Get("Tree.Delete.MeshGroupInUse", gname, string.Join(", ", stageRefs));
                    if (!Headless)
                        MessageBox.Show(blocked, Loc.Get("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    StatusText = blocked;
                    AppendLog("[tree] " + blocked);
                    return;
                }
                if (!ConfirmDelete(Loc.Get("Tree.Delete.ConfirmMeshGroup", gname))) return;
                var (regionsCleared, membersDeleted, regionIds) = MeshControlService.DeleteGroup(Project, gname);
                Visibility.HiddenMeshGroups.Remove(gname);
                if (SelectedMeshGroupName == gname) SelectedMeshGroupName = null;
                if (Drawing.MeshGroupText == gname) Drawing.MeshGroupText = "";

                int elemsRemoved = 0;
                var dbPath = !string.IsNullOrWhiteSpace(Project.DbPath) ? Project.DbPath : Project.ProjectPath;
                if (!string.IsNullOrWhiteSpace(dbPath))
                {
                    try
                    {
                        var tables = _db.LoadMeshTables(dbPath);
                        (elemsRemoved, _) = MeshTableGeometry.RemoveGroupFromTables(tables, gname, regionIds);
                        if (elemsRemoved > 0)
                            _db.SaveMeshTables(dbPath, tables);
                        _mesh = DisplayMesh(Project);
                    }
                    catch (IOException) { }
                    catch (InvalidOperationException) { }
                }

                var keepTabMg = SideTreeTabIndex;
                CommitProject();
                NotifyMeshGroupsChanged();
                EnsureSideTreeTab(keepTabMg);
                SelectModelTreeAfterDelete("meshgroup", null);
                var done = Loc.Get("Tree.DeletedMeshGroup", gname, regionsCleared, membersDeleted, elemsRemoved);
                StatusText = done;
                AppendLog("[tree] " + done);
                return;
            }
            case string gname when node.Category == "geomgroup":
            {
                var eds = GeomGroups.EdgesIn(Project, gname);
                var faces = GeomGroups.FacesIn(Project, gname);
                var pts = GeomGroups.PointsIn(Project, gname);
                var n = eds.Count + faces.Count + pts.Count;
                if (n == 0) return;
                if (!ConfirmDelete(Loc.Get("Tree.Delete.ConfirmGeomGroup", GeomGroups.DisplayName(gname), n))) return;
                Drawing.Selection.Clear();
                Drawing.SelectedPoints.Clear();
                Drawing.SelectedRegions.Clear();
                foreach (var e in eds) Drawing.Selection.Add(e.Id);
                foreach (var f in faces) Drawing.SelectedRegions.Add(f.Id);
                foreach (var q in pts) Drawing.SelectedPoints.Add(q.Id);
                Drawing.DeleteSelected();
                return;
            }
        }
    }

    /// <summary>删模型树节点后保持原侧栏页（避免 ApplyEdits 因粘滞 Bound/LoadDialogMode 误切分析树）。</summary>
    void EnsureSideTreeTab(int tab)
    {
        if (SideTreeTabIndex != tab)
            SideTreeTabIndex = tab;
    }

    /// <summary>模型树删除后选中同类别剩余叶子，否则选中该类别父节点。</summary>
    void SelectModelTreeAfterDelete(string category, long? remainId)
    {
        TreeNodeViewModel? parent = null;
        TreeNodeViewModel? leaf = null;
        void Walk(TreeNodeViewModel n)
        {
            if (n.Category != category) { foreach (var c in n.Children) Walk(c); return; }
            if (n.Payload == null) parent ??= n;
            else if (remainId is long id)
            {
                var hit = n.Payload switch
                {
                    MaterialModel m => m.Id == id,
                    FaceProp fp => fp.Id == id,
                    StructTemplate st => st.Id == id,
                    _ => false
                };
                if (hit) leaf = n;
            }
            else if (leaf == null && n.Payload != null) leaf = n;
            foreach (var c in n.Children) Walk(c);
        }
        foreach (var r in TreeRoots) Walk(r);
        SelectedNode = leaf ?? parent;
    }

    private bool ConfirmDelete(string message)
    {
        if (AskConfirmDelete != null) return AskConfirmDelete(message);
        if (Headless) return true;
        return MessageBox.Show(message, Loc.Get("App.Name"), MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }


/// <summary>工程树右键：切换几何、网格组、边界、渗流边界、荷载的显隐并刷新视口。</summary>
    [RelayCommand]
    private void ToggleNodeVisibility(TreeNodeViewModel? node)
    {
        if (node == null || !node.CanToggleVisibility || Project == null) return;
        bool on;
        switch (node.Category)
        {
            case "gedge" when node.Payload is GeoEdge e:
                on = Visibility.ToggleEdge(e.Id); break;
            case "gedge" when node.Payload is string gname:
                on = ToggleAll(GeomGroups.EdgesIn(Project, gname).Select(e => e.Id), Visibility.HiddenEdges); break;
            case "gedge": // 父节点：全部线
                on = ToggleAll(Project.Edges.Select(e => e.Id), Visibility.HiddenEdges); break;
            case "gpoint" when node.Payload is GeoPoint q:
                on = Visibility.TogglePoint(q.Id); break;
            case "gpoint" when node.Payload is string gname:
                on = ToggleAll(GeomGroups.PointIdsIn(Project, gname), Visibility.HiddenPoints); break;
            case "gpoint":
                on = ToggleAll(Project.Points.Select(q => q.Id), Visibility.HiddenPoints); break;
            case "region" when node.Payload is RegionModel r:
                on = Visibility.ToggleRegion(r.Id); break;
            case "region" when node.Payload is string gname:
                on = ToggleAll(GeomGroups.FacesIn(Project, gname).Select(r => r.Id), Visibility.HiddenRegions); break;
            case "region":
                on = ToggleAll(Project.Regions.Select(r => r.Id), Visibility.HiddenRegions); break;
            case "geomgroup" when node.Payload is string gname:
            {
                var eIds = GeomGroups.EdgesIn(Project, gname).Select(e => e.Id).ToList();
                var pIds = GeomGroups.PointIdsIn(Project, gname).ToList();
                var rIds = GeomGroups.FacesIn(Project, gname).Select(r => r.Id).ToList();
                bool anyHidden = eIds.Any(Visibility.HiddenEdges.Contains)
                    || pIds.Any(Visibility.HiddenPoints.Contains)
                    || rIds.Any(Visibility.HiddenRegions.Contains);
                void Flip(HashSet<long> hidden, IEnumerable<long> ids)
                {
                    if (anyHidden) foreach (var id in ids) hidden.Remove(id);
                    else foreach (var id in ids) hidden.Add(id);
                }
                Flip(Visibility.HiddenEdges, eIds);
                Flip(Visibility.HiddenPoints, pIds);
                Flip(Visibility.HiddenRegions, rIds);
                on = anyHidden;
                break;
            }
            case "geom":
            {
                var eIds = Project.Edges.Select(e => e.Id).ToList();
                var pIds = Project.Points.Select(q => q.Id).ToList();
                var rIds = Project.Regions.Select(r => r.Id).ToList();
                bool anyHidden = eIds.Any(Visibility.HiddenEdges.Contains)
                    || pIds.Any(Visibility.HiddenPoints.Contains)
                    || rIds.Any(Visibility.HiddenRegions.Contains);
                void Flip(HashSet<long> hidden, IEnumerable<long> ids)
                {
                    if (anyHidden) foreach (var id in ids) hidden.Remove(id);
                    else foreach (var id in ids) hidden.Add(id);
                }
                Flip(Visibility.HiddenEdges, eIds);
                Flip(Visibility.HiddenPoints, pIds);
                Flip(Visibility.HiddenRegions, rIds);
                on = anyHidden;
                break;
            }
            case "meshgroup" when node.Payload is string gname:
                on = Visibility.ToggleMeshGroup(gname); break;
            case "meshgroup":
                on = ToggleAllNames(MeshControlService.Groups(Project).Select(g => g.Name), Visibility.HiddenMeshGroups); break;
            case "constraint" when node.Payload is ConstraintModel c:
                on = Visibility.ToggleConstraint(c.Id); break;
            case "constraint" when node.Payload is string gname:
                on = ToggleAll(Project.Constraints.Where(c => c.Group == gname).Select(c => c.Id), Visibility.HiddenConstraints); break;
            case "constraint":
                on = ToggleAll(Project.Constraints.Select(c => c.Id), Visibility.HiddenConstraints); break;
            case "load" when node.Payload is LoadModel l:
                on = Visibility.ToggleLoad(l.Id); break;
            case "load" when node.Payload is string gname:
                on = ToggleAll(Project.Loads.Where(l => l.Group == gname).Select(l => l.Id), Visibility.HiddenLoads); break;
            case "load":
                on = ToggleAll(Project.Loads.Select(l => l.Id), Visibility.HiddenLoads); break;
            case "seepage_bc" when node.Payload is SeepageBcModel s:
                on = Visibility.ToggleSeepage(s.Id); break;
            case "seepage_bc" when node.Payload is string gname:
                on = ToggleAll(Project.SeepageBcs.Where(s => s.Group == gname).Select(s => s.Id), Visibility.HiddenSeepage); break;
            case "seepage_bc":
                on = ToggleAll(Project.SeepageBcs.Select(s => s.Id), Visibility.HiddenSeepage); break;
            default: return;
        }
        ApplyVisibilityToTree();
        RefreshScene(fit: false);
        AppendLog(Loc.Get("View.ShowHide", Loc.Get(on ? "Common.Show" : "Common.Hide"), node.Title));
    }

    private static bool ToggleAll(IEnumerable<long> ids, HashSet<long> hidden)
    {
        var list = ids.ToList();
        bool anyHidden = list.Any(hidden.Contains);
        if (anyHidden) foreach (var id in list) hidden.Remove(id);
        else foreach (var id in list) hidden.Add(id);
        return anyHidden;
    }

    private static bool ToggleAllNames(IEnumerable<string> names, HashSet<string> hidden)
    {
        var list = names.ToList();
        bool anyHidden = list.Any(hidden.Contains);
        if (anyHidden) foreach (var n in list) hidden.Remove(n);
        else foreach (var n in list) hidden.Add(n);
        return anyHidden;
    }

    /// <summary>几何组树勾选态：无成员时保留当前勾选（避免空默认组 All()=true 强制勾回）。</summary>
    private bool GeomGroupTreeVisible(string g, bool current)
    {
        var eds = GeomGroups.EdgesIn(Project!, g);
        var pts = GeomGroups.PointIdsIn(Project!, g);
        var faces = GeomGroups.FacesIn(Project!, g);
        if (eds.Count == 0 && pts.Count == 0 && faces.Count == 0) return current;
        return eds.All(e => Visibility.IsEdgeVisible(e.Id))
            && pts.All(Visibility.IsPointVisible)
            && faces.All(Visibility.IsRegionVisible);
    }

    private void ApplyVisibilityToTree()
    {
        void Walk(TreeNodeViewModel n)
        {
            bool vis = n.Category switch
            {
                "gedge" when n.Payload is GeoEdge e => Visibility.IsEdgeVisible(e.Id),
                "gedge" when n.Payload is string g => GeomGroups.EdgesIn(Project!, g).All(e => Visibility.IsEdgeVisible(e.Id)),
                "gedge" => Project!.Edges.All(e => Visibility.IsEdgeVisible(e.Id)),
                "gpoint" when n.Payload is GeoPoint q => Visibility.IsPointVisible(q.Id),
                "gpoint" when n.Payload is string g => GeomGroups.PointIdsIn(Project!, g).All(Visibility.IsPointVisible),
                "gpoint" => Project!.Points.All(q => Visibility.IsPointVisible(q.Id)),
                "region" when n.Payload is RegionModel r => Visibility.IsRegionVisible(r),
                "region" when n.Payload is string g => GeomGroups.FacesIn(Project!, g).All(Visibility.IsRegionVisible),
                "geomgroup" when n.Payload is string g =>
                    GeomGroupTreeVisible(g, n.IsVisible),
                "geom" => Project!.Edges.All(e => Visibility.IsEdgeVisible(e.Id))
                    && Project.Points.All(q => Visibility.IsPointVisible(q.Id))
                    && Project.Regions.All(Visibility.IsRegionVisible),
                "meshgroup" when n.Payload is string g => Visibility.IsMeshGroupVisible(g),
                "meshgroup" => MeshControlService.Groups(Project!).All(g => Visibility.IsMeshGroupVisible(g.Name)),
                // 树勾选只看 Hidden*，不含粘滞施工阶段过滤（否则阶段未激活的荷载/边界会把勾选永久打回）
                "constraint" when n.Payload is ConstraintModel c => Visibility.IsConstraintTreeVisible(c.Id),
                "constraint" when n.Payload is string g => Project!.Constraints.Where(c => c.Group == g).All(c => Visibility.IsConstraintTreeVisible(c.Id)),
                "constraint" => Project!.Constraints.All(c => Visibility.IsConstraintTreeVisible(c.Id)),
                "load" when n.Payload is LoadModel l => Visibility.IsLoadTreeVisible(l.Id),
                "load" when n.Payload is string g => Project!.Loads.Where(l => l.Group == g).All(l => Visibility.IsLoadTreeVisible(l.Id)),
                "load" => Project!.Loads.All(l => Visibility.IsLoadTreeVisible(l.Id)),
                "seepage_bc" when n.Payload is SeepageBcModel s => Visibility.IsSeepageTreeVisible(s.Id),
                "seepage_bc" when n.Payload is string g => Project!.SeepageBcs.Where(s => s.Group == g).All(s => Visibility.IsSeepageTreeVisible(s.Id)),
                "seepage_bc" => Project!.SeepageBcs.All(s => Visibility.IsSeepageTreeVisible(s.Id)),
                _ => true
            };
            n.SetVisibleSilently(vis);
            foreach (var c in n.Children) Walk(c);
        }
        foreach (var r in TreeRoots) Walk(r);
    }

    private static void Reset<T>(ObservableCollection<T> target, IEnumerable<T> src)
    {
        target.Clear();
        foreach (var x in src) target.Add(x);
    }

    private static long NextId(IEnumerable<long> ids) => ids.DefaultIfEmpty(0).Max() + 1;

    /// <summary>追加日志。超长时只保留末尾，避免长时间求解把界面字符串撑爆。</summary>
    public void AppendLog(string line)
    {
        var next = Log + line + Environment.NewLine;
        const int max = 400_000;
        if (next.Length > max)
            next = next[^max..];
        Log = next;
    }

    private void Guard(Action a)
    {
        try { a(); }
        catch (Exception ex)
        {
            AppendLog("[error] " + ex.Message);
            if (!Headless) MessageBox.Show(ex.Message, Loc.Get("App.Name"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>View/automation: choose new-project folder. Null = use SaveFileDialog.</summary>
    public Func<string, string?>? AskNewFolderPath { get; set; }

    private string? AskNewFolder(string defaultName)
    {
        if (AskNewFolderPath != null)
            return AskNewFolderPath(defaultName);
        var dlg = new SaveFileDialog
        {
            Title = Loc.Get("Dlg.NewProject"),
            FileName = defaultName,
            Filter = Loc.Get("Dlg.NewFilter"),
            OverwritePrompt = false,
            CheckPathExists = true,
            AddExtension = false
        };
        if (dlg.ShowDialog() != true) return null;
        var folder = dlg.FileName;
        if (File.Exists(Path.Combine(folder, "project.db")) &&
            MessageBox.Show(Loc.Get("Dlg.Overwrite", folder), Loc.Get("Dlg.NewTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return null;
        return folder;
    }

    /// <summary>模型树一维属性“显示截面”勾选：写入 meta（随工程保存），即时刷新视口；缺截面参数则撤销并提示。</summary>
    private void OnTemplateSectionToggled(TreeNodeViewModel node, bool on)
    {
        if (Project == null || node.Payload is not StructTemplate t) return;
        SectionDisplay.Dims dims = default;
        if (on && !SectionDisplay.TryGetDims(Project, t, out dims))
        {
            node.SetShowSectionSilently(false);
            var msg = Loc.Get("Tree.ShowSection.Missing", t.Name);
            StatusText = msg;
            if (!Headless) MessageBox.Show(msg, Loc.Get("Tree.ShowSection"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // 勾选即要求看见实际截面：清掉粘滞施工阶段过滤（Structs 空集时 meshOn=false 会吞掉带宽）
        if (on) Visibility.ClearStageFilter();
        SectionDisplay.Set(Project, t.Id, on);
        RefreshScene(fit: false);
        StatusText = on ? Loc.Get("Tree.ShowSection.On", t.Name, SectionDisplay.Describe(dims)) : Loc.Get("Tree.ShowSection.Off", t.Name);
    }

    
    private void OnGroupVisibilityCheck(TreeNodeViewModel node, bool visible)
    {
        if (Project == null) return;
        if (node.Category == "meshgroup" && node.Payload is string mg)
        {
            Visibility.SetMeshGroupVisible(mg, visible);
            node.SetVisibleSilently(visible);
            RefreshScene(fit: false);
            ApplyVisibilityToTree();
            return;
        }
        if (node.Category == "geomgroup" && node.Payload is string gg)
        {
            foreach (var e in GeomGroups.EdgesIn(Project, gg))
                Visibility.SetEdgeVisible(e.Id, visible);
            foreach (var pid in GeomGroups.PointIdsIn(Project, gg))
                Visibility.SetPointVisible(pid, visible);
            foreach (var r in GeomGroups.FacesIn(Project, gg))
                Visibility.SetRegionVisible(r.Id, visible);
            node.SetVisibleSilently(visible);
            RefreshScene(fit: false);
            ApplyVisibilityToTree();
            return;
        }
        if (node.Category == "constraint" && node.Payload is string cg)
        {
            foreach (var c in Project.Constraints.Where(c => c.Group == cg))
                Visibility.SetConstraintVisible(c.Id, visible);
            node.SetVisibleSilently(visible);
            RefreshScene(fit: false);
            ApplyVisibilityToTree();
            return;
        }
        if (node.Category == "load" && node.Payload is string lg)
        {
            foreach (var l in Project.Loads.Where(l => l.Group == lg))
                Visibility.SetLoadVisible(l.Id, visible);
            node.SetVisibleSilently(visible);
            // 勾选要求看见符号：清粘滞阶段过滤（对齐「显示截面」），否则 SceneBuilder 仍被空 StageActiveLoads 挡住
            if (visible) Visibility.ClearStageFilter();
            RefreshScene(fit: false);
            ApplyVisibilityToTree();
            return;
        }
        if (node.Category == "seepage_bc" && node.Payload is string sg)
        {
            foreach (var s in Project.SeepageBcs.Where(s => s.Group == sg))
                Visibility.SetSeepageVisible(s.Id, visible);
            node.SetVisibleSilently(visible);
            RefreshScene(fit: false);
            ApplyVisibilityToTree();
        }
    }

    private void RebuildTree(ProjectData data, MeshGeometryData? mesh)
    {
        // Undo 后几何与网格可能脱节：树与视口统一按 ForDisplay 隐藏陈旧网格
        mesh = MeshDisplayConsistency.ForDisplay(data, mesh);
        TreeRoots.Clear();
        RefreshGeomWorkflow();
        bool Allow(string cat) => SideTreeLayers.Show(cat, SideTreeTabIndex);
        static bool CanVis(string cat) => cat is "gedge" or "gpoint" or "region" or "geomgroup" or "geom" or "meshgroup" or "constraint" or "seepage_bc" or "load";
        bool ExpandCat(string cat) => cat is not ("gpoint" or "gedge" or "meta");
        void MarkGeomSelectOnly(TreeNodeViewModel n)
        {
            n.SelectOnly = true;
            foreach (var c in n.Children) MarkGeomSelectOnly(c);
        }
        void Root<T>(string title, string cat, IEnumerable<T> items, Func<T, string> name)
        {
            if (!Allow(cat)) return;
            var list = items.ToList();
            var r = new TreeNodeViewModel($"{title} ({list.Count})", cat) { CanToggleVisibility = CanVis(cat), IsExpanded = ExpandCat(cat) };
            foreach (var i in list)
            {
                var child = new TreeNodeViewModel(name(i), cat, i) { CanToggleVisibility = CanVis(cat) };
                if (i is MaterialModel mat)
                {
                    child.SwatchBrush = ColorAssign.BrushOf(ColorAssign.MaterialColor(data, mat.Id));
                }
                else if (i is FaceProp fp)
                {
                    child.SwatchBrush = ColorAssign.BrushOf(ColorAssign.FacePropColor(data, fp.Id));
                }
                r.Children.Add(child);
            }
            TreeRoots.Add(r);
        }
        if (SideTreeTabIndex == SideTreeLayers.Results)
        {
            BuildResultsTree();
            return;
        }
        if (Allow("coordsys")) TreeRoots.Add(new TreeNodeViewModel(Loc.Get("Tree.CoordSys"), "coordsys"));
        if (Allow("viewpoint")) TreeRoots.Add(new TreeNodeViewModel(Loc.Get("Tree.Viewpoint"), "viewpoint"));
        if (Allow("workplane")) TreeRoots.Add(new TreeNodeViewModel(Loc.Get("Tree.WorkPlane"), "workplane"));
        Root(Loc.Get("Tree.Meta"), "meta", data.Meta, m => $"{m.Key} = {m.Value}");
        Root(Loc.Get("Tree.Materials"), "material", data.Materials, m => $"{m.Name} [{m.Type}]");
        // FaceProps 并入「属性 → 2D属性」
        string MapInfo(int dim, long id) { var m = data.MeshMap.FirstOrDefault(x => x.Dim == dim && x.GeoId == id); return m == null ? "" : Loc.Get("Tree.Nodes", m.NodeCount); }
        var gbl = Loc.Get("Common.Global");
        // 几何 → 各几何组 → 点 / 线 / 面（不用「区域」）
        if (Allow("geom"))
        {
            var geomRoot = new TreeNodeViewModel(Loc.Get("Tree.Geometry"), "geom") { CanToggleVisibility = true, IsExpanded = true };
            foreach (var gname in GeomGroups.Names(data))
            {
                var pts = GeomGroups.PointsIn(data, gname);
                var eds = GeomGroups.EdgesIn(data, gname);
                var faces = GeomGroups.FacesIn(data, gname);
                var gn = new TreeNodeViewModel(GeomGroups.DisplayName(gname), "geomgroup", gname) { CanToggleVisibility = true, IsExpanded = true, ShowVisibilityCheck = true };
                gn.VisibilityCheckChanged += OnGroupVisibilityCheck;
                var ptFolder = new TreeNodeViewModel(Loc.Get("Tree.PointsFolder", pts.Count), "gpoint", gname) { CanToggleVisibility = true, IsExpanded = false };
                foreach (var q in pts)
                    ptFolder.Children.Add(new TreeNodeViewModel($"P{q.Id} ({q.X:G6}, {q.Y:G6}){MapInfo(0, q.Id)}", "gpoint", q) { CanToggleVisibility = true });
                var edFolder = new TreeNodeViewModel(Loc.Get("Tree.LinesFolder", eds.Count), "gedge", gname) { CanToggleVisibility = true, IsExpanded = false };
                foreach (var e in eds)
                    edFolder.Children.Add(new TreeNodeViewModel(
                        $"E{e.Id} {(e.Kind == "arc" ? Loc.Get("Tree.Arc") : Loc.Get("Tree.Line"))}{(e.Source is "draw" or "dxf" or "edit" or "coord" ? $"[{e.Source}]" : "")} P{e.StartId}→P{e.EndId}{(e.Kind == "arc" ? $" c=({e.Cx:G6},{e.Cy:G6})" : "")}{MapInfo(1, e.Id)}",
                        "gedge", e) { CanToggleVisibility = true });
                var faceFolder = new TreeNodeViewModel(Loc.Get("Tree.FacesFolder", faces.Count), "region", gname) { CanToggleVisibility = true, IsExpanded = true };
                foreach (var r in faces)
                {
                    var rn = new TreeNodeViewModel(Loc.Get("Tree.Face", r.Id, r.Name), "region", r) { CanToggleVisibility = true };
                    foreach (var l in data.Loops.Where(l => l.RegionId == r.Id).OrderBy(l => l.Seq))
                        rn.Children.Add(new TreeNodeViewModel($"{(l.Role == "outer" ? Loc.Get("Tree.Outer") : Loc.Get("Tree.Hole"))} L{l.Id}: {string.Join(",", GeometryService.ParseEdges(l.EdgesJson).Select(v => (v < 0 ? "-E" : "E") + Math.Abs(v)))}", "loop", l));
                    faceFolder.Children.Add(rn);
                }
                gn.Children.Add(ptFolder);
                gn.Children.Add(edFolder);
                gn.Children.Add(faceFolder);
                geomRoot.Children.Add(gn);
            }
            MarkGeomSelectOnly(geomRoot);
            TreeRoots.Add(geomRoot);
        }
        if (data.EmbeddedLines.Count > 0) Root(Loc.Get("Tree.Embed"), "embed", data.EmbeddedLines, l => $"{l.Kind} E{l.EdgeId} @ R{l.RegionId}{MapInfo(1, l.EdgeId)}");
        var ctlRoot = new TreeNodeViewModel(Loc.Get("Tree.MeshCtl"), "meshctl");
        foreach (var r in data.Regions.Where(r => r.MeshLc != null || r.MeshElement != null))
            ctlRoot.Children.Add(new TreeNodeViewModel(Loc.Get("Tree.FaceLc", r.Id, r.Name, r.MeshLc?.ToString("G4") ?? gbl, r.MeshElement ?? gbl), "region", r));
        foreach (var e in data.Edges.Where(e => e.HasSeed))
            ctlRoot.Children.Add(new TreeNodeViewModel(
                (e.SeedCount is int sc ? Loc.Get("Tree.SeedCount", e.Id, sc) : Loc.Get("Tree.SeedSize", e.Id, e.SeedSize?.ToString("G4")))
                + (e.SeedBias is double sb ? Loc.Get("Tree.Bias", sb.ToString("G4")) : ""), "gedge", e));
        if (Allow("meshctl"))
        {
            if (ctlRoot.Children.Count > 0)
            {
                ctlRoot.Title = Loc.Get("Tree.MeshCtlN", ctlRoot.Children.Count);
                ctlRoot.IsExpanded = true;
            }
            TreeRoots.Add(ctlRoot);
        }
        var groups = MeshControlService.Groups(data);
        var structGroupNames = StructService.Groups(data)
            .Select(g => g.Name)
            .Where(n => n != "-")
            .ToList();
        var allGroupNames = groups.Select(g => g.Name)
            .Concat(structGroupNames.Where(n => groups.All(g => g.Name != n)))
            .ToList();
        if (allGroupNames.Count > 0)
        {
            var gRoot = new TreeNodeViewModel(Loc.Get("Tree.MeshGroups", allGroupNames.Count), "meshgroup") { CanToggleVisibility = true, IsExpanded = true };
            for (int gi = 0; gi < groups.Count; gi++)
            {
                var gm = data.MeshMap.FirstOrDefault(m => m.Dim == 3 && m.GeoId == gi + 1);
                var gn = new TreeNodeViewModel($"{groups[gi].Name}{(gm == null ? "" : Loc.Get("Tree.NodesInline", gm.NodeCount))}", "meshgroup", groups[gi].Name) { CanToggleVisibility = true, IsExpanded = true, ShowVisibilityCheck = true, SwatchBrush = ColorAssign.BrushOf(ColorAssign.MeshGroupColor(data, groups[gi].Name)) };
                gn.VisibilityCheckChanged += OnGroupVisibilityCheck;
                foreach (var rid in groups[gi].Regions)
                    if (data.Regions.FirstOrDefault(r => r.Id == rid) is { } rr)
                        gn.Children.Add(new TreeNodeViewModel($"R{rr.Id} {rr.Name}{MapInfo(2, rr.Id)}", "region", rr) { CanToggleVisibility = true });
                // 1D members sharing the same mesh group name
                foreach (var m in data.StructMembers.Where(m => (m.Group ?? "") == groups[gi].Name))
                    gn.Children.Add(new TreeNodeViewModel(m.Name, "struct", m));
                gRoot.Children.Add(gn);
            }
            foreach (var sname in structGroupNames.Where(n => groups.All(g => g.Name != n)))
            {
                var gn = new TreeNodeViewModel(sname, "meshgroup", sname) { CanToggleVisibility = true, IsExpanded = true, ShowVisibilityCheck = true, SwatchBrush = ColorAssign.BrushOf(ColorAssign.MeshGroupColor(data, sname)) };
                gn.VisibilityCheckChanged += OnGroupVisibilityCheck;
                foreach (var m in data.StructMembers.Where(m => (m.Group ?? "") == sname))
                    gn.Children.Add(new TreeNodeViewModel(m.Name, "struct", m));
                gRoot.Children.Add(gn);
            }
            if (Allow("meshgroup")) TreeRoots.Add(gRoot);
        }
        // 结构构件（第 5 步）：按组；每个构件显示类型/模板/边与剖分后的单元数
        if (data.StructMembers.Count > 0 && Allow("struct"))
        {
            var sRoot = new TreeNodeViewModel(Loc.Get("Tree.Structs", data.StructMembers.Count), "struct") { IsExpanded = true };
            var lc = data.MeshSettings.FirstOrDefault()?.Lc ?? 1.0;
            foreach (var (gname, ms) in StructService.Groups(data))
            {
                var gn = new TreeNodeViewModel($"{gname} ({ms.Count})", "struct");
                foreach (var m in ms)
                {
                    var t = data.StructTemplates.FirstOrDefault(x => x.Id == m.TemplateId);
                    var (ne, nb) = StructService.ElementCount(data, m, lc);
                    var edges = string.Join(",", StructService.Edges(m.EdgesJson).Select(v => "E" + v));
                    var bond = StructService.Edges(m.BondEdgesJson);
                    gn.Children.Add(new TreeNodeViewModel($"{m.Name} [{(t == null ? "?" : StructService.TypeLabel(t.Type))}: {t?.Name}] {edges}" +
                        (bond.Count > 0 ? Loc.Get("Tree.Bond", string.Join(",", bond.Select(v => "E" + v))) : "") + (m.ChainJson != null ? Loc.Get("Tree.Chain") : "") +
                        Loc.Get("Tree.Elems", $"{ne}{(bond.Count > 0 ? "+" + nb : "")}"), "struct", m));
                }
                sRoot.Children.Add(gn);
            }
            TreeRoots.Add(sRoot);
        }
        Root(Loc.Get("Tree.Sections"), "section", data.Sections, s => $"{s.Name} [{s.TypeLabel}] {s.SpecText} {s.Reduction} A={s.A:G5} I={s.I:G5}");
        // 属性 → 1D属性（模板+截面勾选，默认不勾）/ 2D属性（FaceProp）
        if (Allow("faceprop") || Allow("stemplate") || Allow("prop"))
        {
            var propRoot = new TreeNodeViewModel(Loc.Get("Tree.Props"), "prop") { IsExpanded = true };
            if (Allow("stemplate"))
            {
                var shown = SectionDisplay.Read(data);
                var prop1d = new TreeNodeViewModel($"{Loc.Get("Tree.Prop1D")} ({data.StructTemplates.Count})", "stemplate") { IsExpanded = true };
                foreach (var st in data.StructTemplates)
                {
                    var sec = data.Sections.FirstOrDefault(s => s.Id == st.SectionId)?.Name ?? "-";
                    var mat = data.Materials.FirstOrDefault(m => m.Id == st.MaterialId)?.Name ?? "-";
                    var title = Loc.Get("Tree.Tpl", st.Name, StructService.TypeLabel(st.Type), sec, mat).Trim();
                    var n = new TreeNodeViewModel(title, "stemplate", st) { CanShowSection = true, SwatchBrush = ColorAssign.BrushOf(ColorAssign.TemplateColor(data, st)) };
                    n.SetShowSectionSilently(shown.Contains(st.Id));
                    n.SectionToggled += OnTemplateSectionToggled;
                    prop1d.Children.Add(n);
                }
                propRoot.Children.Add(prop1d);
            }
            if (Allow("faceprop"))
            {
                var prop2d = new TreeNodeViewModel($"{Loc.Get("Tree.Prop2D")} ({data.FaceProps.Count})", "faceprop") { IsExpanded = true };
                foreach (var fp in data.FaceProps)
                {
                    var child = new TreeNodeViewModel(fp.Name, "faceprop", fp)
                    {
                        SwatchBrush = ColorAssign.BrushOf(ColorAssign.FacePropColor(data, fp.Id))
                    };
                    prop2d.Children.Add(child);
                }
                propRoot.Children.Add(prop2d);
            }
            if (propRoot.Children.Count > 0)
                TreeRoots.Add(propRoot);
        }
        // 荷载：按荷载组挂到模型树（未分组单独一枝）；工况树仍挂各工况荷载
        if (Allow("load") && data.Loads.Count > 0)
        {
            string LdLabel(LoadModel l) => $"{l.Name} [{l.Type}]";
            var lRoot = new TreeNodeViewModel(Loc.Get("Tree.Loads") + $" ({data.Loads.Count})", "load")
            { CanToggleVisibility = true, IsExpanded = true };
            var ldGroups = LoadGroups.Names(data).Where(g => data.Loads.Any(l => l.Group == g)).ToList();
            foreach (var gname in ldGroups)
            {
                var members = data.Loads.Where(l => l.Group == gname).ToList();
                var gn = new TreeNodeViewModel($"{LoadGroups.DisplayName(gname)} ({members.Count})", "load", gname)
                { CanToggleVisibility = true, IsExpanded = true, ShowVisibilityCheck = true };
                gn.VisibilityCheckChanged += OnGroupVisibilityCheck;
                foreach (var l in members)
                    gn.Children.Add(new TreeNodeViewModel(LdLabel(l), "load", l) { CanToggleVisibility = true });
                lRoot.Children.Add(gn);
            }
            var ldUngrouped = data.Loads.Where(l => string.IsNullOrWhiteSpace(l.Group)).ToList();
            if (ldUngrouped.Count > 0)
            {
                var ug = new TreeNodeViewModel($"{Loc.Get("Tree.Ungrouped")} ({ldUngrouped.Count})", "load")
                { CanToggleVisibility = true, IsExpanded = true };
                foreach (var l in ldUngrouped)
                    ug.Children.Add(new TreeNodeViewModel(LdLabel(l), "load", l) { CanToggleVisibility = true });
                lRoot.Children.Add(ug);
            }
            TreeRoots.Add(lRoot);
        }
        string TypeLabel(string t) => t switch
        {
            "fixed" => Loc.Get("Bound.Type.Fixed"),
            "hinge" => Loc.Get("Bound.Type.Hinge"),
            "no_rot" => Loc.Get("Bound.Type.NoRot"),
            "fix_ux" => Loc.Get("Bound.Type.FixUx"),
            "fix_uy" => Loc.Get("Bound.Type.FixUy"),
            "disp" => Loc.Get("Bound.Type.Disp"),
            "spring" => Loc.Get("Bound.Type.Spring"),
            "line_spring" => Loc.Get("Bound.Type.LineSpring"),
            _ => t
        };
        // 边界：按边界组挂到模型树（未编组单独一枝）
        if (Allow("constraint") && data.Constraints.Count > 0)
        {
            string ConLabel(ConstraintModel c)
            {
                if (c.Type == "disp")
                {
                    var parts = new System.Collections.Generic.List<string>();
                    if (c.Ux is double ux) parts.Add($"ux={ux}");
                    if (c.Uy is double uy) parts.Add($"uy={uy}");
                    return parts.Count > 0
                        ? $"{c.Name}: {TypeLabel(c.Type)} {string.Join(" ", parts)}"
                        : $"{c.Name}: {TypeLabel(c.Type)}";
                }
                if (c.Type == "line_spring")
                    return $"{c.Name}: {TypeLabel(c.Type)} kh={SiUnit.ToKpa(c.Kx)} kv={SiUnit.ToKpa(c.Ky)}";
                return $"{c.Name}: {TypeLabel(c.Type)}" + (c.Type == "spring" ? $" kx={c.Kx:G3} ky={c.Ky:G3}" : "");
            }
            var cRoot = new TreeNodeViewModel(Loc.Get("Tree.Constraints") + $" ({data.Constraints.Count})", "constraint")
            { CanToggleVisibility = true, IsExpanded = true };
            var bcGroups = StageService.ConstraintGroups(data);
            foreach (var gname in bcGroups)
            {
                var members = data.Constraints.Where(c => c.Group == gname).ToList();
                var gn = new TreeNodeViewModel($"{BoundGroups.DisplayName(gname)} ({members.Count})", "constraint", gname)
                { CanToggleVisibility = true, IsExpanded = true, ShowVisibilityCheck = true };
                gn.VisibilityCheckChanged += OnGroupVisibilityCheck;
                foreach (var c in members)
                    gn.Children.Add(new TreeNodeViewModel(ConLabel(c), "constraint", c) { CanToggleVisibility = true });
                cRoot.Children.Add(gn);
            }
            var ungrouped = data.Constraints.Where(c => string.IsNullOrWhiteSpace(c.Group)).ToList();
            if (ungrouped.Count > 0)
            {
                var ug = new TreeNodeViewModel($"{Loc.Get("Tree.Ungrouped")} ({ungrouped.Count})", "constraint")
                { CanToggleVisibility = true, IsExpanded = true };
                foreach (var c in ungrouped)
                    ug.Children.Add(new TreeNodeViewModel(ConLabel(c), "constraint", c) { CanToggleVisibility = true });
                cRoot.Children.Add(ug);
            }
            TreeRoots.Add(cRoot);
        }
        // 渗流边界：与力学约束分枝（对标 GTS 渗流边界）
        if (Allow("constraint") && data.SeepageBcs.Count > 0)
        {
            string SeepLabel(SeepageBcModel s)
            {
                var kind = s.Kind == "seepage_face" ? Loc.Get("Bound.Type.SeepageFace") : Loc.Get("Bound.Type.NodalHead");
                var ht = s.Kind == "nodal_head"
                    ? ((s.HeadType == "pressure" ? Loc.Get("Bound.Seepage.HeadPressure") : Loc.Get("Bound.Seepage.HeadTotal")) + $"={s.Value:G4}")
                    : "";
                return $"{s.Name}: {kind} {ht}".Trim();
            }
            var sRoot = new TreeNodeViewModel(Loc.Get("Tree.SeepageBcs") + $" ({data.SeepageBcs.Count})", "seepage_bc")
            { CanToggleVisibility = true, IsExpanded = true };
            var sg = StageService.SeepageGroups(data);
            foreach (var gname in sg)
            {
                var members = data.SeepageBcs.Where(c => c.Group == gname).ToList();
                var gn = new TreeNodeViewModel($"{SeepageGroups.DisplayName(gname)} ({members.Count})", "seepage_bc", gname)
                { CanToggleVisibility = true, IsExpanded = true, ShowVisibilityCheck = true };
                gn.VisibilityCheckChanged += OnGroupVisibilityCheck;
                foreach (var c in members)
                    gn.Children.Add(new TreeNodeViewModel(SeepLabel(c), "seepage_bc", c) { CanToggleVisibility = true });
                sRoot.Children.Add(gn);
            }
            var sung = data.SeepageBcs.Where(c => string.IsNullOrWhiteSpace(c.Group)).ToList();
            if (sung.Count > 0)
            {
                var ug = new TreeNodeViewModel($"{Loc.Get("Tree.Ungrouped")} ({sung.Count})", "seepage_bc")
                { CanToggleVisibility = true, IsExpanded = true };
                foreach (var c in sung)
                    ug.Children.Add(new TreeNodeViewModel(SeepLabel(c), "seepage_bc", c) { CanToggleVisibility = true });
                sRoot.Children.Add(ug);
            }
            TreeRoots.Add(sRoot);
        }
        // 施工阶段组：分析树只列组名，不展开 S0/S1；双击/右键进修改施工阶段
        var stageSets = data.StageSets.OrderBy(g => g.Seq).ThenBy(g => g.Id).ToList();
        var stRoot = new TreeNodeViewModel(Loc.Get("Tree.Stages", stageSets.Count), "stage") { IsExpanded = true };
        foreach (var g in stageSets)
            stRoot.Children.Add(new TreeNodeViewModel(g.Name, "stage", g));
        if (Allow("stage")) TreeRoots.Add(stRoot);
        var acRoot = new TreeNodeViewModel(Loc.Get("Tree.AnalysisCases", data.AnalysisCases.Count), "acase") { IsExpanded = true };
        foreach (var ac in data.AnalysisCases.OrderBy(c => c.Id))
        {
            var typeLabel = SolutionTypeChoices.FirstOrDefault(x => x.Key == ac.SolutionType)?.Label ?? ac.SolutionType;
            var title = $"{typeLabel} · {ac.Name}";
            if (ac.SolutionType == "staged")
            {
                var setName = data.StageSets.FirstOrDefault(s => s.Id == ac.StageSetId)?.Name;
                if (!string.IsNullOrWhiteSpace(setName)) title += $" ({setName})";
            }
            acRoot.Children.Add(new TreeNodeViewModel(title, "acase", ac));
        }
        if (Allow("acase")) TreeRoots.Add(acRoot);
        var caseRoot = new TreeNodeViewModel(Loc.Get("Tree.Cases", data.Cases.Count), "case") { IsExpanded = true };
        foreach (var c in data.Cases)
        {
            var cn = new TreeNodeViewModel($"C{c.Id} {c.Name} (stage {c.Stage})", "case", c);
            foreach (var l in data.Loads.Where(l => l.CaseId == c.Id))
                cn.Children.Add(new TreeNodeViewModel($"{l.Name} [{l.Type}]" + (string.IsNullOrEmpty(l.Group) ? "" : $" [{l.Group}]"), "load", l) { CanToggleVisibility = true });
            caseRoot.Children.Add(cn);
        }
        if (Allow("case")) TreeRoots.Add(caseRoot);
        Root(Loc.Get("Tree.Combos"), "combo", data.Combos, c => $"{c.Name}: {c.ItemsText}");
        if (Allow("target")) TreeRoots.Add(new TreeNodeViewModel(Loc.Get("Tree.Target", data.SolveTarget), "target"));
        Root(Loc.Get("Tree.Refine"), "refine", data.Refinements, r => $"{r.Target}:{r.Name} lc={r.Lc}");
        var meshRoot = new TreeNodeViewModel(mesh == null ? Loc.Get("Tree.MeshNone") : Loc.Get("Tree.Mesh", mesh.NodeCount, mesh.ElementCount), "mesh", mesh) { IsExpanded = true };
        if (Allow("mesh")) TreeRoots.Add(meshRoot);
        if (mesh != null && _quality != null)
        {
            var bad = _quality.Where(q => q.Bad).ToList();
            var qn = new TreeNodeViewModel(Loc.Get("Tree.Quality", bad.Count, _quality.Count), "quality");
            foreach (var q in bad.Take(200)) qn.Children.Add(new TreeNodeViewModel(Loc.Get("Tree.Elem", q.Index + 1, q.Problem), "quality", q));
            meshRoot.Children.Add(qn);
        }
        ApplyVisibilityToTree();
    }

    private string MapNodes(int dim, long id)
    {
        var m = Project?.MeshMap.FirstOrDefault(x => x.Dim == dim && x.GeoId == id);
        if (m == null) return Loc.Get("Tree.Unmeshed");
        return m.NodeCount <= 12 ? $"{m.NodeCount}: {m.NodeIdsJson}" : Loc.Get("Tree.NNodes", m.NodeCount);
    }

    /// <summary>属性面板提交。内部存储仍为 SI：E/c/q 的界面值是 kPa。</summary>
    public void ApplyProperty(string key, string text)
    {
        if (Project == null) return;
        var node = _propertyTarget;
        var fromTree = ReferenceEquals(_propertyTarget, SelectedNode?.Payload);
        try
        {
            switch (key)
            {
                case "mat.name" when node is MaterialModel m:
                    m.Name = text.Trim(); break;
                case "mat.E" when node is MaterialModel m && SiUnit.TryKpaRequired(text, out var e) && e > 0:
                    m.E = e; break;
                case "mat.c" when node is MaterialModel m && SiUnit.TryKpa(text, out var c):
                    m.C = c; break;
                case "region.name" when node is RegionModel r:
                    r.Name = text.Trim(); break;
                case "region.mat" when node is RegionModel r:
                {
                    var mat = SoilMaterial.Resolve(Materials, text) ?? throw new InvalidOperationException(Loc.Get("Stage.NeedMat"));
                    SoilMaterial.AssignToFaces(Project, new[] { r.Id }, mat.Id);
                    break;
                }
                case "region.group" when node is RegionModel r:
                    r.MeshGroup = string.IsNullOrWhiteSpace(text) || text.Trim() == "-" ? null : text.Trim();
                    RefreshMeshGroupNames();
                    break;
                case "region.lc" when node is RegionModel r:
                    if (string.IsNullOrWhiteSpace(text)) { r.MeshLc = null; break; }
                    if (!NumericText.TryParse(text, out var lc))
                        throw new FormatException(Loc.Get("Err.NotNum", "lc", text.Trim()));
                    r.MeshLc = lc;
                    break;
                case "region.water" when node is RegionModel r:
                    if (string.IsNullOrWhiteSpace(text)) { r.WaterTableY = null; break; }
                    if (!NumericText.TryParse(text, out var waterY))
                        throw new FormatException(Loc.Get("Err.NotNum", "water", text.Trim()));
                    r.WaterTableY = waterY;
                    break;
                case "load.name" when node is LoadModel l:
                    l.Name = text.Trim(); break;
                case "load.q1" when node is LoadModel l && SiUnit.TryKpa(text, out var q1):
                    l.Q1 = q1; break;
                case "load.q2" when node is LoadModel l && SiUnit.TryKpa(text, out var q2):
                    l.Q2 = q2; break;
                case "con.name" when node is ConstraintModel c:
                    c.Name = text.Trim(); break;
                case "case.name" when node is LoadCaseModel cs:
                    cs.Name = text.Trim(); break;
                case "tpl.iface" when node is StructTemplate st:
                {
                    if (!StructInterface.TryCanonical(text, out var canon, out var err))
                        throw new InvalidOperationException(err);
                    if (canon == StructInterface.Contact && !StructInterface.IsContactBeamType(st))
                        throw new InvalidOperationException(Loc.Get("Contact.Err.NotBeam"));
                    st.Interface = canon;
                    break;
                }
                case "tpl.mu" when node is StructTemplate st:
                    if (!NumericText.TryParse(text, out var mu) || mu < 0)
                        throw new FormatException(Loc.Get(mu < 0 ? "Contact.Err.MuNeg" : "Contact.Err.MuNum"));
                    st.ContactMu = mu;
                    break;
                case "tpl.kn" when node is StructTemplate st:
                    if (!SiUnit.TryKnPerM3(text, out var kn) || kn is null or <= 0)
                        throw new FormatException(Loc.Get("Contact.Err.KPos"));
                    st.ContactKn = kn;
                    break;
                case "tpl.kt" when node is StructTemplate st:
                    if (!SiUnit.TryKnPerM3(text, out var kt) || kt is null or <= 0)
                        throw new FormatException(Loc.Get("Contact.Err.KPos"));
                    st.ContactKt = kt;
                    break;
                case "tpl.mu0" when node is StructTemplate st:
                    st.ContactIgnoreFrictionInit = text.Trim() is not ("0" or "false" or "否");
                    break;
                default: return;
            }
            CommitProject();
            RememberHistoryBaseline();
            if (fromTree) RebuildProperties(SelectedNode);
            else ShowGeomPickProperties();
        }
        catch (Exception ex)
        {
            AppendLog("[prop] " + ex.Message);
            RebuildProperties(SelectedNode);
        }
    }

    private void BuildResultsTree()
    {
        if (Post.Data == null)
        {
            TreeRoots.Add(new TreeNodeViewModel(Loc.Get("Tree.NoResults"), "result"));
            return;
        }
        var root = new TreeNodeViewModel(Loc.Get("Tree.ResultImport"), "result") { IsExpanded = true };
        root.Children.Add(new TreeNodeViewModel(Post.Info, "result"));
        var targets = new TreeNodeViewModel(Loc.Get("Tree.ResultTargets", Post.Targets.Count), "result") { IsExpanded = true };
        foreach (var name in Post.Targets)
            targets.Children.Add(new TreeNodeViewModel(name, "result", name));
        root.Children.Add(targets);
        if (Post.StageList.Count > 0)
        {
            var stages = new TreeNodeViewModel(Loc.Get("Tree.ResultStages", Post.StageList.Count), "result") { IsExpanded = true };
            foreach (var s in Post.StageList)
                stages.Children.Add(new TreeNodeViewModel($"{s.Seq} {s.Name}", "result", s));
            root.Children.Add(stages);
        }
        TreeRoots.Add(root);
    }

    private void RebuildProperties(TreeNodeViewModel? node)
    {
        _propertyTarget = node?.Payload;
        Properties.Clear();
        void P(string n, object? v) => Properties.Add(new PropertyItemViewModel(n, v?.ToString()));
        void Pe(string key, string n, object? v) => Properties.Add(new PropertyItemViewModel(key, n, v?.ToString(), ApplyProperty));
        void PeChoice(string key, string n, string? v, IReadOnlyList<PropChoice> choices) =>
            Properties.Add(new PropertyItemViewModel(key, n, v, choices, ApplyProperty));
        switch (node?.Payload)
        {
            case null when Project != null:
                P(Loc.Get("Prop.Path"), Project.ProjectPath); P(Loc.Get("Prop.Db"), Project.DbPath); P(Loc.Get("Prop.MeshFile"), Project.LoadedMeshPath ?? Loc.Get("Prop.None"));
                break;
            case MetaEntry m: P(Loc.Get("Prop.Key"), m.Key); P(Loc.Get("Prop.Value"), m.Value); break;
            case MaterialModel m:
                P(Loc.Get("Prop.Id"), m.Id); Pe("mat.name", Loc.Get("Prop.Name"), m.Name); P(Loc.Get("Prop.Type"), m.Type);
                Pe("mat.E", "E (kPa)", SiUnit.ToKpa(m.E)); P("ν", m.Nu); P("ρ (kg/m³)", m.Rho);
                    P(Loc.Get("Prop.Ksat"), m.Permeability);
                if (RemovedDruckerPrager.IsType(m.Type))
                    P(Loc.Get("Prop.Note"), Loc.Get("Mat.RemovedDp", string.IsNullOrWhiteSpace(m.Name) ? m.Id.ToString() : m.Name));
                Pe("mat.c", "c (kPa)", SiUnit.ToKpa(m.C)); P("φ (°)", m.Phi); P("ψ (°)", m.Psi);
                break;
            case RegionModel r:
                P(Loc.Get("Prop.Id"), r.Id); Pe("region.name", Loc.Get("Prop.Name"), r.Name);
                {
                    var fp = Project!.FaceProps.FirstOrDefault(f => f.Id == r.FacePropId);
                    P("二维属性", fp?.Name ?? "-");
                    var matName = (fp?.MaterialId ?? r.MaterialId) is long mid
                        ? (Project.Materials.FirstOrDefault(m => m.Id == mid)?.Name ?? mid.ToString())
                        : "-";
                    P(Loc.Get("Prop.MatId"), matName);
                }
                P("几何组", string.IsNullOrWhiteSpace(r.Layer) ? GeomGroups.DisplayName(null) : r.Layer);
                P(Loc.Get("Prop.Geom"), r.GeomType);
                P(Loc.Get("Prop.Holes"), Project!.Loops.Count(l => l.RegionId == r.Id && l.Role == "hole")); P(Loc.Get("Prop.Area"), GeometryService.RegionArea(Project, r.Id).ToString("G6"));
                P(Loc.Get("Prop.X0"), r.X0); P(Loc.Get("Prop.Y0"), r.Y0); P(Loc.Get("Prop.W"), r.Width); P(Loc.Get("Prop.H"), r.Height); P(Loc.Get("Prop.Poly"), r.PolygonJson);
                Pe("region.water", Loc.Get("Prop.WaterY"), r.WaterTableY); P(Loc.Get("Prop.Piezo"), r.WaterLineText);
                Pe("region.lc", Loc.Get("Prop.MeshLc"), r.MeshLc?.ToString("G6") ?? "");
                P(Loc.Get("Prop.MeshElem"), r.MeshElement ?? Loc.Get("Prop.GlobalLc", MeshSettings.ElementType));
                Pe("region.group", Loc.Get("Prop.MeshGroup"), r.MeshGroup ?? "");
                P(Loc.Get("Prop.Embed"), string.Join(",", Project.EmbeddedLines.Where(x => x.RegionId == r.Id).Select(x => "E" + x.EdgeId))); P(Loc.Get("Prop.MeshNodes"), MapNodes(2, r.Id)); break;
            case BoundaryModel b: P(Loc.Get("Prop.Name"), b.Name); P(Loc.Get("Prop.Edge"), b.Edge); P(Loc.Get("Prop.FixUx"), b.FixUx); P(Loc.Get("Prop.FixUy"), b.FixUy); break;
            case LoadModel l:
                Pe("load.name", Loc.Get("Prop.Name"), l.Name); P(Loc.Get("Prop.Type"), l.Type); P(Loc.Get("Prop.Case"), $"C{l.CaseId}"); P(Loc.Get("Prop.Target"), l.Target);
                if (l.Target == "BOX") P(Loc.Get("Prop.Range"), $"x {l.BoxX0}..{l.BoxX1}, y {l.BoxY0}..{l.BoxY1}");
                if (l.Type == "gravity") { P("gx", l.Gx); P("gy", l.Gy); }
                if (l.Type == "body") { P("kh", l.Kh); P("kv", l.Kv); }
                if (l.Type == "edge_pressure") { Pe("load.q1", "q1 (kPa)", SiUnit.ToKpa(l.Q1)); Pe("load.q2", "q2 (kPa)", SiUnit.ToKpa(l.Q2)); P(Loc.Get("Prop.Dir"), l.Direction); if (l.Direction == "global") { P("dx", l.Dx); P("dy", l.Dy); } }
                if (l.Type == "hydrostatic") { P(Loc.Get("Prop.WaterY"), l.WaterY); P("γw (N/m³)", l.GammaW); }
                if (l.Type == "point_force") { P("Fx (N/m)", l.Fx); P("Fy (N/m)", l.Fy); }
                if (l.Type == "point_moment") { P("M (N·m/m)", l.Magnitude); P(Loc.Get("Prop.Note"), Loc.Get("Prop.Moment")); }
                break;
            case ConstraintModel c:
                Pe("con.name", Loc.Get("Prop.Name"), c.Name); P(Loc.Get("Prop.Type"), c.Type); P(Loc.Get("Prop.Target"), c.Target);
                if (c.Target == "BOX") P(Loc.Get("Prop.Range"), $"x {c.BoxX0}..{c.BoxX1}, y {c.BoxY0}..{c.BoxY1}");
                if (c.Type == "disp") { P("ux", c.Ux); P("uy", c.Uy); P(Loc.Get("Prop.Case"), $"C{c.CaseId}"); }
                if (c.Type == "spring") { P("kx", c.Kx); P("ky", c.Ky); P(Loc.Get("Prop.Unit"), c.Target.StartsWith("E") ? Loc.Get("Prop.SpringEdge") : Loc.Get("Prop.SpringNode")); }
                if (c.Type == "line_spring") { P("kh (kN/m³)", SiUnit.ToKpa(c.Kx)); P("kv (kN/m³)", SiUnit.ToKpa(c.Ky)); }
                var (k, id) = ProjectDbService.ParseTarget(c.Target);
                if (k is "edge" or "point") P(Loc.Get("Prop.MeshNodes"), MapNodes(k == "edge" ? 1 : 0, id ?? 0));
                break;
            case LoadComboModel cb: P(Loc.Get("Prop.Name"), cb.Name); P(Loc.Get("Prop.Combo"), cb.ItemsText); break;
            case LoadCaseModel cs: Pe("case.name", Loc.Get("Prop.Name"), cs.Name); P(Loc.Get("Prop.LoadsN"), Project!.Loads.Count(l => l.CaseId == cs.Id)); break;
            case GeoPoint q: P(Loc.Get("Prop.Id"), $"P{q.Id}"); P("x", q.X); P("y", q.Y); P(Loc.Get("Prop.MeshNodes"), MapNodes(0, q.Id)); break;
            case GeoEdge e:
                P(Loc.Get("Prop.Id"), $"E{e.Id}"); P(Loc.Get("Prop.Type"), e.Kind); P(Loc.Get("Prop.Start"), $"P{e.StartId}"); P(Loc.Get("Prop.End"), $"P{e.EndId}");
                if (e.Kind == "arc") { P(Loc.Get("Prop.Cx"), e.Cx); P(Loc.Get("Prop.Cy"), e.Cy); }
                P(Loc.Get("Prop.ParentRegs"), string.Join(",", Project!.Loops.Where(l => GeometryService.ParseEdges(l.EdgesJson).Any(v => Math.Abs(v) == e.Id)).Select(l => $"R{l.RegionId}").Distinct()));
                P(Loc.Get("Prop.Seed"), e.SeedCount is int sc2 ? Loc.Get("Prop.SeedN", sc2) : e.SeedSize is double ss ? Loc.Get("Prop.SeedSz", ss.ToString("G6"), MeshControlService.ExpectedSegments(e, LineEditService.CurveOf(Project, e)?.Length ?? 0)) : "-");
                P(Loc.Get("Prop.Bias"), e.SeedBias?.ToString("G6") ?? "1"); P(Loc.Get("Prop.Embedded"), Project.EmbeddedLines.Any(x => x.EdgeId == e.Id) ? Loc.Get("Common.Yes") : Loc.Get("Common.No"));
                P(Loc.Get("Prop.MeshNodes"), MapNodes(1, e.Id)); break;
            case Geometry.ElementQuality eq:
                P(Loc.Get("Prop.Elem"), Loc.Get("Prop.ElemNNodes", eq.Index + 1, eq.Nodes)); P(Loc.Get("Prop.Problem"), eq.Problem); P(Loc.Get("Prop.Aspect"), eq.Aspect.ToString("F2")); P(Loc.Get("Prop.MinAng"), eq.MinAngle.ToString("F1"));
                P(Loc.Get("Prop.MaxAng"), eq.MaxAngle.ToString("F1")); P(Loc.Get("Prop.Jac"), eq.ScaledJacobian.ToString("F3")); break;
            case StructMember sm:
            {
                var t = Project!.StructTemplates.FirstOrDefault(x => x.Id == sm.TemplateId);
                P(Loc.Get("Prop.Id"), sm.Id); P(Loc.Get("Prop.Name"), sm.Name); P(Loc.Get("Prop.Group"), sm.Group); P(Loc.Get("Prop.Template"), t?.Name); P(Loc.Get("Prop.Type"), t == null ? "?" : StructService.TypeLabel(t.Type));
                if (t != null)
                {
                    var q = StructService.Equivalent(Project, t);
                    P(Loc.Get("Prop.Elem"), q.Element switch { "beam" => Loc.Get("Prop.ElemBeam"), "spring" => Loc.Get("Prop.ElemSpring"), "truss_c" => Loc.Get("Prop.ElemTrussC"), _ => "Truss" });
                    P("E (Pa)", q.E); P(Loc.Get("Prop.APerM"), q.A.ToString("G6")); if (q.Element == "beam") P(Loc.Get("Prop.IPerM"), q.I.ToString("G6"));
                    if (q.Element == "spring") P(Loc.Get("Prop.KPerM"), q.K.ToString("G6"));
                    P(Loc.Get("Prop.Prestress"), q.Prestress.ToString("G6"));
                    var iface = StructInterface.TryCanonical(t.Interface, out var canon, out _) ? canon : t.Interface;
                    var bonded = iface == StructInterface.Contact
                        ? Loc.Get("Prop.SharedContact")
                        : iface == StructInterface.Spring
                            ? Loc.Get("Prop.SharedSpring")
                            : (q.Shared ? Loc.Get("Prop.SharedYes") : (t.Type == "anchor" ? Loc.Get("Prop.SharedAnchor") : Loc.Get("Prop.SharedNo")));
                    P(Loc.Get("Prop.Shared"), bonded);
                }
                P(t?.Type == "anchor" ? Loc.Get("Prop.FreeEdges") : Loc.Get("Prop.Edge"), sm.EdgesJson); if (t?.Type == "anchor") P(Loc.Get("Prop.BondEdges"), sm.BondEdgesJson);
                if (sm.ChainJson != null) P(Loc.Get("Prop.Chain"), sm.ChainJson);
                P(Loc.Get("Prop.FixStart"), sm.FixStart); P(Loc.Get("Prop.FixEnd"), sm.FixEnd);
                var (ne, nb) = StructService.ElementCount(Project, sm, MeshSettings.Lc);
                P(Loc.Get("Prop.ElemN"), nb > 0 ? Loc.Get("Prop.ElemNBond", ne, nb) : ne.ToString());
                break;
            }
            case StructSection sec:
                P(Loc.Get("Prop.Id"), sec.Id); P(Loc.Get("Prop.Name"), sec.Name); P(Loc.Get("Prop.Type"), sec.TypeLabel); P(Loc.Get("Prop.Spec"), sec.SpecText); P(Loc.Get("Prop.Reduction"), sec.Reduction);
                P("A", sec.A.ToString("G8")); P("I", sec.I.ToString("G8")); P(Loc.Get("Prop.Formula"), SectionLibrary.Formula(sec.Type));
                break;
            case StructTemplate st:
            {
                var secN = Project!.Sections.FirstOrDefault(s => s.Id == st.SectionId);
                var matN = Project.Materials.FirstOrDefault(m => m.Id == st.MaterialId);
                P(Loc.Get("Prop.Id"), st.Id); P(Loc.Get("Prop.Name"), st.Name); P(Loc.Get("Prop.Type"), StructService.TypeLabel(st.Type));
                P(Loc.Get("Prop.Section"), secN?.Name ?? "-"); P(Loc.Get("Prop.Material"), matN == null ? "-" : $"{matN.Name} E={matN.E:G6} ν={matN.Nu} ρ={matN.Rho}");
                P(Loc.Get("Prop.Spacing"), st.Spacing); P(Loc.Get("Prop.PreN"), st.Prestress); P(Loc.Get("Prop.Elem"), st.Element); P(Loc.Get("Prop.K"), st.K); P(Loc.Get("Prop.FreeLen"), st.FreeLength);
                PeChoice("tpl.iface", Loc.Get("Prop.Interface"), st.Interface, new PropChoice[]
                {
                    new(StructInterface.Bonded, Loc.Get("LineProp.Iface.Bonded")),
                    new(StructInterface.Spring, Loc.Get("LineProp.Iface.Spring")),
                    new(StructInterface.Contact, Loc.Get("LineProp.Iface.Contact")),
                });
                if (string.Equals(st.Interface, StructInterface.Contact, StringComparison.OrdinalIgnoreCase))
                {
                    Pe("tpl.mu", Loc.Get("LineProp.ContactMu"), (st.ContactMu ?? ContactIds.MuDefault).ToString("G6", CultureInfo.InvariantCulture));
                    Pe("tpl.kn", Loc.Get("LineProp.ContactKn"), SiUnit.ToKnPerM3(st.ContactKn ?? ContactIds.KnDefault));
                    Pe("tpl.kt", Loc.Get("LineProp.ContactKt"), SiUnit.ToKnPerM3(st.ContactKt ?? ContactIds.KtDefault));
                    Pe("tpl.mu0", Loc.Get("LineProp.IgnoreFriction"), (st.ContactIgnoreFrictionInit ?? true) ? "1" : "0");
                }
                try { var q2 = StructService.Equivalent(Project, st); P(Loc.Get("Prop.AIPerM"), $"{q2.A:G5} / {q2.I:G5}"); P("E", q2.E); } catch (Exception ex) { P(Loc.Get("Prop.Error"), ex.Message); }
                break;
            }
            case GeoLoop l: P(Loc.Get("Prop.Id"), $"L{l.Id}"); P(Loc.Get("Prop.Region"), $"R{l.RegionId}"); P(Loc.Get("Prop.Role"), l.Role); P(Loc.Get("Prop.DirEdges"), l.EdgesJson); break;
            case MeshRefinementModel rf: P(Loc.Get("Prop.Object"), rf.Target); P(Loc.Get("Prop.Name"), rf.Name); P("lc", rf.Lc); break;
            case MeshGeometryData mg: P(Loc.Get("Prop.File"), mg.SourcePath); P(Loc.Get("Prop.Nodes"), mg.NodeCount); P(Loc.Get("Prop.Elems"), mg.ElementCount); P(Loc.Get("Prop.Edges"), mg.EdgeCount); break;
        }
    }
}

/// <summary>文件菜单中的算例子目录。</summary>
public sealed record ExampleItem(string Name, string Folder)
{
    public override string ToString() => Name;
}
