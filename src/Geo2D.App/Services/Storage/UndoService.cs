using System.Text.Json;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 工程级撤销/重做（Memento）：对可序列化建模状态做快照栈。
/// 几何编辑（LineEditService.Checkpoint）与 ApplyEdits 等统一入口共用同一栈；
/// 新建/打开工程时 Clear。不逐命令手写 Undo。
/// </summary>
public sealed class UndoService
{
    public const int MaxHistory = 200;
    private readonly Stack<string> _undo = new();
    private readonly Stack<string> _redo = new();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    /// <summary>历史变化（入栈/出栈/清空）时通知，供 CanExecute 刷新。</summary>
    public event Action? Changed;

    public void Clear()
    {
        if (_undo.Count == 0 && _redo.Count == 0) return;
        _undo.Clear();
        _redo.Clear();
        Changed?.Invoke();
    }

    /// <summary>编辑前快照；清空重做栈。</summary>
    public void Checkpoint(ProjectData p)
    {
        _undo.Push(Capture(p));
        _redo.Clear();
        Trim();
        Changed?.Invoke();
    }

    /// <summary>编辑失败或无变化时丢掉刚压入的快照。</summary>
    public void DropCheckpoint()
    {
        if (_undo.Count == 0) return;
        _undo.Pop();
        Changed?.Invoke();
    }

    /// <summary>出错回滚（Undo）后丢弃产生的重做项。</summary>
    public void DropRedo()
    {
        if (_redo.Count == 0) return;
        _redo.Pop();
        Changed?.Invoke();
    }

    /// <summary>
    /// ApplyEdits 用：若 SyncBack 前后状态不同，把 before 压入撤销栈。
    /// beforeJson 须为 SyncBack 前 Capture 的结果。
    /// </summary>
    public void CommitTransition(string beforeJson, ProjectData after)
    {
        var afterJson = Capture(after);
        if (string.Equals(beforeJson, afterJson, StringComparison.Ordinal)) return;
        _undo.Push(beforeJson);
        _redo.Clear();
        Trim();
        Changed?.Invoke();
    }

    public bool Undo(ProjectData p)
    {
        if (_undo.Count == 0) return false;
        _redo.Push(Capture(p));
        Restore(p, _undo.Pop());
        Changed?.Invoke();
        return true;
    }

    public bool Redo(ProjectData p)
    {
        if (_redo.Count == 0) return false;
        _undo.Push(Capture(p));
        Restore(p, _redo.Pop());
        Changed?.Invoke();
        return true;
    }

    public static string Capture(ProjectData p) => JsonSerializer.Serialize(ToSnap(p), JsonOpts);

    public static void Restore(ProjectData p, string json)
    {
        var sn = JsonSerializer.Deserialize<ModelSnap>(json, JsonOpts)
                 ?? throw new InvalidOperationException("undo snapshot corrupt");
        ApplySnap(p, sn);
    }

    private void Trim()
    {
        if (_undo.Count <= MaxHistory) return;
        var keep = _undo.Take(MaxHistory).Reverse().ToList();
        _undo.Clear();
        foreach (var k in keep) _undo.Push(k);
    }

    /// <summary>建模相关字段快照（不含工程路径/已加载网格；MeshMap/mesh_* 不进 Undo，以 DB 当前网格为准）。</summary>
    private sealed class ModelSnap
    {
        public List<MetaEntry> Meta { get; set; } = new();
        public List<MaterialModel> Materials { get; set; } = new();
        public List<RegionModel> Regions { get; set; } = new();
        public List<BoundaryModel> Boundaries { get; set; } = new();
        public List<LoadModel> Loads { get; set; } = new();
        public List<MeshSettingsModel> MeshSettings { get; set; } = new();
        public List<MeshRefinementModel> Refinements { get; set; } = new();
        public List<GeoPoint> Points { get; set; } = new();
        public List<GeoEdge> Edges { get; set; } = new();
        public List<GeoLoop> Loops { get; set; } = new();
        public List<GeoEmbeddedLine> EmbeddedLines { get; set; } = new();
        public List<StructTemplate> StructTemplates { get; set; } = new();
        public List<StructSection> Sections { get; set; } = new();
        public List<FaceProp> FaceProps { get; set; } = new();
        public List<StructMember> StructMembers { get; set; } = new();
        public List<ConstraintModel> Constraints { get; set; } = new();
        public List<SeepageBcModel> SeepageBcs { get; set; } = new();
        public List<LoadCaseModel> Cases { get; set; } = new();
        public List<LoadComboModel> Combos { get; set; } = new();
        public List<AnalysisCaseModel> AnalysisCases { get; set; } = new();
        public long? ActiveAnalysisCaseId { get; set; }
        public string SolveTarget { get; set; } = "all";
        public List<StageSetModel> StageSets { get; set; } = new();
        public long? SelectedStageSetId { get; set; }
        public List<StageModel> Stages { get; set; } = new();
        public string InitMethod { get; set; } = "k0";
        public string AnalysisMode { get; set; } = "static";
        public double SrmInitialFactor { get; set; } = 1.0;
        public double SrmFactorIncrement { get; set; } = 0.1;
        public double SrmResolution { get; set; } = 0.01;
        public double SrmMaxFactor { get; set; } = 3.0;
        public double SrmULimitRatio { get; set; } = 0.05;
        public int? LoadSteps { get; set; }
        public int EigenNumModes { get; set; } = 6;
        public string EigenMassModel { get; set; } = "consistent";
    }

    private static ModelSnap ToSnap(ProjectData p) => new()
    {
        Meta = p.Meta,
        Materials = p.Materials,
        Regions = p.Regions,
        Boundaries = p.Boundaries,
        Loads = p.Loads,
        MeshSettings = p.MeshSettings,
        Refinements = p.Refinements,
        Points = p.Points,
        Edges = p.Edges,
        Loops = p.Loops,
        EmbeddedLines = p.EmbeddedLines,
        StructTemplates = p.StructTemplates,
        Sections = p.Sections,
        FaceProps = p.FaceProps,
        StructMembers = p.StructMembers,
        Constraints = p.Constraints,
        SeepageBcs = p.SeepageBcs,
        Cases = p.Cases,
        Combos = p.Combos,
        AnalysisCases = p.AnalysisCases,
        ActiveAnalysisCaseId = p.ActiveAnalysisCaseId,
        SolveTarget = p.SolveTarget,
        StageSets = p.StageSets,
        SelectedStageSetId = p.SelectedStageSetId,
        Stages = p.Stages,
        InitMethod = p.InitMethod,
        AnalysisMode = p.AnalysisMode,
        SrmInitialFactor = p.SrmInitialFactor,
        SrmFactorIncrement = p.SrmFactorIncrement,
        SrmResolution = p.SrmResolution,
        SrmMaxFactor = p.SrmMaxFactor,
        SrmULimitRatio = p.SrmULimitRatio,
        LoadSteps = p.LoadSteps,
        EigenNumModes = p.EigenNumModes,
        EigenMassModel = p.EigenMassModel,
    };

    private static void ApplySnap(ProjectData p, ModelSnap sn)
    {
        p.Meta = sn.Meta ?? new();
        p.Materials = sn.Materials ?? new();
        p.Regions = sn.Regions ?? new();
        p.Boundaries = sn.Boundaries ?? new();
        p.Loads = sn.Loads ?? new();
        p.MeshSettings = sn.MeshSettings ?? new();
        p.Refinements = sn.Refinements ?? new();
        p.Points = sn.Points ?? new();
        p.Edges = sn.Edges ?? new();
        p.Loops = sn.Loops ?? new();
        p.EmbeddedLines = sn.EmbeddedLines ?? new();
        p.StructTemplates = sn.StructTemplates ?? new();
        p.Sections = sn.Sections ?? new();
        p.FaceProps = sn.FaceProps ?? new();
        p.StructMembers = sn.StructMembers ?? new();
        p.Constraints = sn.Constraints ?? new();
        p.SeepageBcs = sn.SeepageBcs ?? new();
        p.Cases = sn.Cases ?? new();
        p.Combos = sn.Combos ?? new();
        p.AnalysisCases = sn.AnalysisCases ?? new();
        p.ActiveAnalysisCaseId = sn.ActiveAnalysisCaseId;
        p.SolveTarget = sn.SolveTarget ?? "all";
        p.StageSets = sn.StageSets ?? new();
        p.SelectedStageSetId = sn.SelectedStageSetId;
        p.Stages = sn.Stages ?? new();
        p.InitMethod = sn.InitMethod ?? "k0";
        p.AnalysisMode = sn.AnalysisMode ?? "static";
        p.SrmInitialFactor = sn.SrmInitialFactor;
        p.SrmFactorIncrement = sn.SrmFactorIncrement;
        p.SrmResolution = sn.SrmResolution;
        p.SrmMaxFactor = sn.SrmMaxFactor;
        p.SrmULimitRatio = sn.SrmULimitRatio > 0 ? sn.SrmULimitRatio : 0.05;
        p.LoadSteps = sn.LoadSteps is int n && n > 0 ? n : null;
        p.EigenNumModes = sn.EigenNumModes > 0 ? sn.EigenNumModes : 6;
        p.EigenMassModel = string.IsNullOrWhiteSpace(sn.EigenMassModel) ? "consistent" : sn.EigenMassModel;
    }
}
