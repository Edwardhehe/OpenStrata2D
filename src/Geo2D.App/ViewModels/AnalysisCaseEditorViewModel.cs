using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>添加/修改分析工况。施工阶段只选阶段组；其它求解类型在全部组与激活组之间移动网格、边界、荷载组。</summary>
public partial class AnalysisCaseEditorViewModel : ObservableObject
{
    readonly ProjectData _project;
    bool _ready;
    HashSet<string>? _mesh;
    HashSet<string>? _bound;
    HashSet<string>? _load;

    public AnalysisCaseEditorViewModel(ProjectData project, AnalysisCaseModel? existing)
    {
        _project = project;
        StageSets = project.StageSets.OrderBy(s => s.Seq).ThenBy(s => s.Id).ToList();
        Id = existing?.Id ?? project.AnalysisCases.Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;
        TitleText = string.IsNullOrWhiteSpace(existing?.Name)
            ? Loc.Get("AnalysisCase.DefaultName", project.AnalysisCases.Count + 1)
            : existing!.Name;
        NotesText = existing?.Notes ?? "";
        IndependentLoadGroups = existing?.IndependentLoadGroups ?? false;
        var conv = TclConvergence.Read(null);
        ConvTest = existing == null ? conv.Test : TclConvergence.Normalize(existing.ConvTest);
        ConvTol = existing == null || existing.ConvTol <= 0 ? conv.Tol : existing.ConvTol;
        ConvIter = existing == null || existing.ConvIter <= 0 ? conv.Iter : existing.ConvIter;
        InitMethod = string.IsNullOrWhiteSpace(existing?.InitMethod) ? (project.InitMethod ?? "k0") : existing!.InitMethod!;
        SrmInitialText = (existing?.SrmInitialFactor ?? project.SrmInitialFactor).ToString(CultureInfo.InvariantCulture);
        SrmIncrementText = (existing?.SrmFactorIncrement ?? project.SrmFactorIncrement).ToString(CultureInfo.InvariantCulture);
        SrmResolutionText = (existing?.SrmResolution ?? project.SrmResolution).ToString(CultureInfo.InvariantCulture);
        SrmMaxText = (existing?.SrmMaxFactor ?? project.SrmMaxFactor).ToString(CultureInfo.InvariantCulture);
        SrmULimitText = (existing?.SrmULimitRatio ?? project.SrmULimitRatio).ToString(CultureInfo.InvariantCulture);
        LoadStepsText = (existing?.LoadSteps ?? project.LoadSteps)?.ToString(CultureInfo.InvariantCulture) ?? "";
        EigenModesText = (existing?.EigenNumModes ?? project.EigenNumModes).ToString(CultureInfo.InvariantCulture);
        EigenMass = string.IsNullOrWhiteSpace(existing?.EigenMassModel) ? (project.EigenMassModel ?? "consistent") : existing!.EigenMassModel!;
        StageSetId = existing?.StageSetId ?? project.SelectedStageSetId ?? project.StageSets.FirstOrDefault()?.Id;
        var type = string.IsNullOrWhiteSpace(existing?.SolutionType) ? "static" : existing!.SolutionType;
        if (existing != null && !AnalysisCaseService.IsStaged(type))
        {
            _mesh = AnalysisCaseService.Materialize(existing.MeshGroupsJson, AnalysisCaseService.MeshNames(project));
            _bound = AnalysisCaseService.Materialize(existing.BoundGroupsJson, AnalysisCaseService.BoundNames(project, type));
            _load = AnalysisCaseService.Materialize(existing.LoadGroupsJson, AnalysisCaseService.LoadNames(project));
        }
        SolutionKey = type;
        _ready = true;
        Rebuild(resetToAll: existing == null);
    }

    public long Id { get; }

    public IReadOnlyList<ChoiceItem> SolutionChoices { get; } = new ChoiceItem[]
    {
        new("static", Loc.Get("Analysis.Sol.Static")),
        new("staged", Loc.Get("Analysis.Sol.Staged")),
        new("srm", Loc.Get("Analysis.Sol.Srm")),
        new("seepage", Loc.Get("Analysis.Sol.Seepage")),
        new("eigen", Loc.Get("Analysis.Sol.Eigen")),
    };

    public IReadOnlyList<ChoiceItem> SortChoices { get; } = new ChoiceItem[]
    {
        new("name", Loc.Get("AnalysisCase.Sort.Name")),
    };

    public IReadOnlyList<StageSetModel> StageSets { get; }

    public ObservableCollection<AnalysisSetNode> AllRoots { get; } = new();
    public ObservableCollection<AnalysisSetNode> ActiveRoots { get; } = new();

    /// <summary>确认或适用时写回工程。</summary>
    public Action? ApplyAction { get; set; }

    /// <summary>激活组或求解类型变化时通知，供主视口按当前激活集重画。</summary>
    public Action? ActivationChanged { get; set; }

    static readonly HashSet<string> EmptyKeys = new(StringComparer.Ordinal);

    /// <summary>非施工阶段且组列表已经就绪。</summary>
    public bool HasGroupActivation => !IsStaged && _mesh != null && _bound != null && _load != null;

    /// <summary>当前激活的网格组。施工阶段为空集。</summary>
    public IReadOnlySet<string> ActiveMeshKeys => _mesh ?? EmptyKeys;

    /// <summary>当前激活的边界组。施工阶段为空集。</summary>
    public IReadOnlySet<string> ActiveBoundKeys => _bound ?? EmptyKeys;

    /// <summary>当前激活的荷载组。施工阶段为空集。</summary>
    public IReadOnlySet<string> ActiveLoadKeys => _load ?? EmptyKeys;

    [ObservableProperty] private string _titleText = "";
    [ObservableProperty] private string _notesText = "";
    [ObservableProperty] private string _solutionKey = "static";
    [ObservableProperty] private long? _stageSetId;
    [ObservableProperty] private bool _independentLoadGroups;
    [ObservableProperty] private string _convTest = TclConvergence.DefaultTest;
    [ObservableProperty] private double _convTol = TclConvergence.DefaultTol;
    [ObservableProperty] private int _convIter = TclConvergence.DefaultIter;
    [ObservableProperty] private string _initMethod = "k0";
    [ObservableProperty] private string _srmInitialText = "1";
    [ObservableProperty] private string _srmIncrementText = "0.1";
    [ObservableProperty] private string _srmResolutionText = "0.01";
    [ObservableProperty] private string _srmMaxText = "3";
    [ObservableProperty] private string _srmULimitText = "0.05";
    [ObservableProperty] private string _loadStepsText = "";
    [ObservableProperty] private string _eigenModesText = "5";
    [ObservableProperty] private string _eigenMass = "consistent";

    public IReadOnlyList<ChoiceItem> InitChoices { get; } = new ChoiceItem[]
    {
        new("k0", Loc.Get("Stage.Init.K0")),
        new("gravity", Loc.Get("Stage.Init.Gravity")),
        new("none", Loc.Get("Stage.Init.None")),
    };

    public IReadOnlyList<ChoiceItem> EigenMassChoices { get; } = new ChoiceItem[]
    {
        new("consistent", Loc.Get("Eigen.Mass.Consistent")),
        new("lumped", Loc.Get("Eigen.Mass.Lumped")),
    };

    public bool ShowInit => SolutionKey is "static" or "staged";
    /// <summary>独立强度折减，以及施工阶段末折减，都读这组系数。</summary>
    public bool ShowSrm => SolutionKey is "srm" or "staged";
    /// <summary>非施工阶段静力（含强度折减试算）的荷载步数。</summary>
    public bool ShowLoadSteps => SolutionKey is "static" or "srm";
    public bool ShowEigen => SolutionKey == "eigen";
    /// <summary>渗流同样把工况上的准则写进 test 命令。</summary>
    public bool ShowConv => SolutionKey is "static" or "staged" or "srm" or "seepage";

    public IReadOnlyList<ChoiceItem> ConvChoices { get; } = new ChoiceItem[]
    {
        new(TclConvergence.Unbalance, Loc.Get("Conv.Unbalance")),
        new(TclConvergence.DispIncr, Loc.Get("Conv.Disp")),
        new(TclConvergence.Energy, Loc.Get("Conv.Energy")),
    };
    [ObservableProperty] private string _errorText = "";
    [ObservableProperty] private ChoiceItem? _sortChoice;

    public AnalysisSetNode? SelectedAll { get; set; }
    public AnalysisSetNode? SelectedActive { get; set; }

    public bool IsStaged => AnalysisCaseService.IsStaged(SolutionKey);
    public bool CanPickGroups => !IsStaged;

    partial void OnSolutionKeyChanged(string value)
    {
        OnPropertyChanged(nameof(IsStaged));
        OnPropertyChanged(nameof(CanPickGroups));
        OnPropertyChanged(nameof(ShowInit));
        OnPropertyChanged(nameof(ShowSrm));
        OnPropertyChanged(nameof(ShowLoadSteps));
        OnPropertyChanged(nameof(ShowEigen));
        OnPropertyChanged(nameof(ShowConv));
        if (!_ready) return;
        if (AnalysisCaseService.IsStaged(value))
        {
            if (StageSetId == null)
                StageSetId = StageSets.FirstOrDefault()?.Id;
            AllRoots.Clear();
            ActiveRoots.Clear();
            NotifyActivation();
            return;
        }
        _mesh = _bound = _load = null;
        Rebuild(resetToAll: true);
    }

    /// <summary>标题为空，或非施工阶段却没有激活网格组时返回 false。</summary>
    public bool Validate()
    {
        if (string.IsNullOrWhiteSpace(TitleText))
        {
            ErrorText = Loc.Get("AnalysisCase.NeedTitle");
            return false;
        }
        if (!IsStaged && (_mesh == null || _mesh.Count == 0))
        {
            ErrorText = Loc.Get("AnalysisCase.NeedMesh");
            return false;
        }
        if (ShowConv && (!double.IsFinite(ConvTol) || ConvTol <= 0))
        {
            ErrorText = Loc.Get("Conv.BadTol");
            return false;
        }
        if (SrmControlError() is string error)
        {
            ErrorText = error;
            return false;
        }
        ErrorText = "";
        return true;
    }

    /// <summary>折减控制留空时继承工程值；填写时必须是有效正数。</summary>
    internal string? SrmControlError()
    {
        if (!ShowSrm) return null;
        foreach (var (value, key) in new[]
        {
            (SrmInitialText, "Srm.Initial"), (SrmIncrementText, "Srm.Increment"),
            (SrmResolutionText, "Srm.Resolution"), (SrmMaxText, "Srm.Max")
        })
            if (!string.IsNullOrWhiteSpace(value) && ParsePositive(value) == null)
                return Loc.Get("Srm.BadControl", Loc.Get(key));
        return !string.IsNullOrWhiteSpace(SrmULimitText) && ParsePositive(SrmULimitText) == null
            ? Loc.Get("Srm.BadULimit") : null;
    }

    /// <summary>分析控制窗打开时的一份拷贝。取消时写回，避免组合框直接改到父窗。</summary>
    public readonly record struct ControlEdit(
        string InitMethod,
        string ConvTest,
        double ConvTol,
        int ConvIter,
        string SrmInitialText,
        string SrmIncrementText,
        string SrmResolutionText,
        string SrmMaxText,
        string SrmULimitText,
        string LoadStepsText,
        string EigenModesText,
        string EigenMass);

    /// <summary>记下分析控制里会立刻写回的字段。</summary>
    public ControlEdit CaptureControlEdit() => new(
        InitMethod, ConvTest, ConvTol, ConvIter,
        SrmInitialText, SrmIncrementText, SrmResolutionText, SrmMaxText,
        SrmULimitText, LoadStepsText,
        EigenModesText, EigenMass);

    /// <summary>分析控制点取消时恢复打开前的值。</summary>
    public void RestoreControlEdit(ControlEdit saved)
    {
        InitMethod = saved.InitMethod;
        ConvTest = saved.ConvTest;
        ConvTol = saved.ConvTol;
        ConvIter = saved.ConvIter;
        SrmInitialText = saved.SrmInitialText;
        SrmIncrementText = saved.SrmIncrementText;
        SrmResolutionText = saved.SrmResolutionText;
        SrmMaxText = saved.SrmMaxText;
        SrmULimitText = saved.SrmULimitText;
        LoadStepsText = saved.LoadStepsText;
        EigenModesText = saved.EigenModesText;
        EigenMass = saved.EigenMass;
    }

    /// <summary>当前对话框状态。施工阶段不写组列表。初始地应力留空则求解时沿用工程当前值。</summary>
    public AnalysisCaseModel BuildModel()
    {
        var staged = IsStaged;
        return new AnalysisCaseModel
        {
            Id = Id,
            Name = TitleText.Trim(),
            Notes = string.IsNullOrWhiteSpace(NotesText) ? null : NotesText.Trim(),
            SolutionType = SolutionKey,
            StageSetId = staged ? StageSetId ?? StageSets.FirstOrDefault()?.Id : null,
            MeshGroupsJson = staged || _mesh == null ? null : AnalysisCaseService.FormatGroups(_mesh),
            BoundGroupsJson = staged || _bound == null ? null : AnalysisCaseService.FormatGroups(_bound),
            LoadGroupsJson = staged || !AnalysisCaseService.ShowsLoads(SolutionKey) || _load == null
                ? null : AnalysisCaseService.FormatGroups(_load),
            IndependentLoadGroups = IndependentLoadGroups,
            ConvTest = TclConvergence.Normalize(ConvTest),
            ConvTol = double.IsFinite(ConvTol) && ConvTol > 0 ? ConvTol : TclConvergence.DefaultTol,
            ConvIter = ConvIter > 0 ? ConvIter : TclConvergence.DefaultIter,
            InitMethod = string.IsNullOrWhiteSpace(InitMethod) ? null : InitMethod.Trim(),
            SrmInitialFactor = ParseOrNull(SrmInitialText),
            SrmFactorIncrement = ParseOrNull(SrmIncrementText),
            SrmResolution = ParseOrNull(SrmResolutionText),
            SrmMaxFactor = ParseOrNull(SrmMaxText),
            SrmULimitRatio = ParsePositive(SrmULimitText),
            LoadSteps = int.TryParse(LoadStepsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var steps) && steps > 0
                ? steps : null,
            EigenNumModes = int.TryParse(EigenModesText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var modes) ? Math.Max(1, modes) : 5,
            EigenMassModel = string.Equals(EigenMass, "lumped", StringComparison.OrdinalIgnoreCase) ? "lumped" : "consistent"
        };
    }

    static double? ParseOrNull(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    /// <summary>空或非正数视为未填。</summary>
    static double? ParsePositive(string text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v <= 0 || !double.IsFinite(v))
            return null;
        return v;
    }

    [RelayCommand]
    private void Activate() => Change(SelectedAll, add: true);

    [RelayCommand]
    private void Deactivate() => Change(SelectedActive, add: false);

    void Change(AnalysisSetNode? node, bool add)
    {
        if (node == null || IsStaged) return;
        foreach (var leaf in Leaves(node))
        {
            var set = SetFor(leaf.Folder);
            if (set == null) continue;
            if (add) set.Add(leaf.Key);
            else set.Remove(leaf.Key);
        }
        Rebuild(resetToAll: false);
    }

    void Rebuild(bool resetToAll)
    {
        if (IsStaged)
        {
            AllRoots.Clear();
            ActiveRoots.Clear();
            NotifyActivation();
            return;
        }
        var mesh = AnalysisCaseService.MeshNames(_project);
        var bound = AnalysisCaseService.BoundNames(_project, SolutionKey);
        var loads = AnalysisCaseService.ShowsLoads(SolutionKey)
            ? AnalysisCaseService.LoadNames(_project)
            : new List<string>();
        if (resetToAll || _mesh == null) _mesh = new HashSet<string>(mesh, StringComparer.Ordinal);
        else _mesh.IntersectWith(mesh);
        if (resetToAll || _bound == null) _bound = new HashSet<string>(bound, StringComparer.Ordinal);
        else _bound.IntersectWith(bound);
        if (resetToAll || _load == null) _load = new HashSet<string>(loads, StringComparer.Ordinal);
        else _load.IntersectWith(loads);

        Fill(AllRoots, mesh, bound, loads, only: null);
        Fill(ActiveRoots, mesh, bound, loads, only: true);
        NotifyActivation();
    }

    void NotifyActivation() => ActivationChanged?.Invoke();

    void Fill(ObservableCollection<AnalysisSetNode> dest, List<string> mesh, List<string> bound, List<string> loads, bool? only)
    {
        dest.Clear();
        AddFolder(dest, "mesh", Loc.Get("AnalysisCase.Mesh"), mesh, only == null ? null : _mesh);
        AddFolder(dest, "bound", Loc.Get("AnalysisCase.Bound"), bound, only == null ? null : _bound);
        if (loads.Count > 0)
            AddFolder(dest, "load", Loc.Get("AnalysisCase.Load"), loads, only == null ? null : _load);
    }

    static void AddFolder(ObservableCollection<AnalysisSetNode> dest, string folder, string title, IReadOnlyList<string> keys, HashSet<string>? only)
    {
        var items = keys.Where(k => only == null || only.Contains(k))
            .Select(k => new AnalysisSetNode
            {
                Kind = "item",
                Folder = folder,
                Key = k,
                Title = AnalysisCaseService.Display(folder, k)
            })
            .OrderBy(n => n.Title, StringComparer.CurrentCulture)
            .ToList();
        if (items.Count == 0) return;
        var node = new AnalysisSetNode { Kind = "folder", Folder = folder, Title = title };
        foreach (var it in items) node.Children.Add(it);
        dest.Add(node);
    }

    HashSet<string>? SetFor(string folder) => folder switch
    {
        "mesh" => _mesh,
        "bound" => _bound,
        "load" => _load,
        _ => null
    };

    static IEnumerable<AnalysisSetNode> Leaves(AnalysisSetNode n)
    {
        if (n.Kind == "item")
        {
            yield return n;
            yield break;
        }
        foreach (var c in n.Children)
            foreach (var x in Leaves(c))
                yield return x;
    }
}

/// <summary>分析工况对话框里的组节点。folder 为分类，item 为可激活的组。</summary>
public sealed class AnalysisSetNode
{
    public string Kind { get; init; } = "folder";
    public string Folder { get; init; } = "";
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    public ObservableCollection<AnalysisSetNode> Children { get; } = new();
}
