using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>施工阶段：阶段集合、初始地应力方法、分析模式；脚本指令；阶段结果摘要。</summary>
public partial class MainViewModel
{
    public ObservableCollection<StageModel> Stages { get; } = new();
    public ObservableCollection<StageSetModel> StageSets { get; } = new();
    [ObservableProperty] private long? _selectedStageSetId;
    [ObservableProperty] private long? _editingStageSetId;
    [ObservableProperty] private string _stageInitMethod = "k0";

    [ObservableProperty] private bool _stagedAnalysis;
    [ObservableProperty] private bool _srmAnalysis;
    /// <summary>独立稳态渗流分析工况（analysis_mode = seepage；OpenSees seepage-tcl，无需施工阶段组）。</summary>
    [ObservableProperty] private bool _seepageAnalysis;
    /// <summary>Eigenvalue / modal analysis (analysis_mode = eigen; OpenSees eigen Tcl).</summary>
    [ObservableProperty] private bool _eigenAnalysis;
    [ObservableProperty] private string _eigenNumModes = "5";
    /// <summary>consistent (default) or lumped continuum mass for eigen.</summary>
    [ObservableProperty] private string _eigenMassModel = "consistent";
    private IReadOnlyList<ChoiceItem>? _eigenMassModelChoices;
    public IReadOnlyList<ChoiceItem> EigenMassModelChoices => _eigenMassModelChoices ??= new ChoiceItem[]
    {
        new("consistent", Loc.Get("Eigen.Mass.Consistent")),
        new("lumped", Loc.Get("Eigen.Mass.Lumped")),
    };
    [ObservableProperty] private string _srmInitialFactor = "1";
    [ObservableProperty] private string _srmFactorIncrement = "0.1";
    [ObservableProperty] private string _srmResolution = "0.01";
    [ObservableProperty] private string _srmMaxFactor = "3";

    /// <summary>分析工况求解类型（仅现有可算：static / staged / srm）。</summary>
    private IReadOnlyList<ChoiceItem>? _solutionTypeChoices;
    /// <summary>分析工况求解类型（与分析窗口：static / staged / srm）。缓存列表，避免 ComboBox 引用不相等写回错误值。</summary>
    public IReadOnlyList<ChoiceItem> SolutionTypeChoices => _solutionTypeChoices ??= new List<ChoiceItem>
    {
        new("static", Loc.Get("Analysis.Sol.Static")),
        new("staged", Loc.Get("Analysis.Sol.Staged")),
        new("srm", Loc.Get("Analysis.Sol.Srm")),
        new("seepage", Loc.Get("Analysis.Sol.Seepage")),
        new("eigen", Loc.Get("Analysis.Sol.Eigen")),
    };

    public ChoiceItem SolutionTypeChoice
    {
        get
        {
            var key = EigenAnalysis ? "eigen" : SeepageAnalysis ? "seepage" : SrmAnalysis ? "srm" : StagedAnalysis ? "staged" : "static";
            return SolutionTypeChoices.FirstOrDefault(c => c.Key == key) ?? SolutionTypeChoices[0];
        }
        set
        {
            if (value == null) return;
            switch (value.Key)
            {
                case "eigen":
                    EigenAnalysis = true; SeepageAnalysis = false; SrmAnalysis = false; StagedAnalysis = false; break;
                case "seepage":
                    SeepageAnalysis = true; EigenAnalysis = false; SrmAnalysis = false; StagedAnalysis = false; break;
                case "srm":
                    SrmAnalysis = true; StagedAnalysis = false; SeepageAnalysis = false; EigenAnalysis = false; break;
                case "staged":
                    if (Project != null)
                    {
                        StageSetService.EnsureDefaultSet(Project);
                        if (StageSets.Count == 0)
                            foreach (var g in Project.StageSets.OrderBy(x => x.Seq)) StageSets.Add(g);
                        if (SelectedStageSetId == null && StageSets.Count > 0)
                            SelectedStageSetId = StageSets[0].Id;
                    }
                    StagedAnalysis = true; SrmAnalysis = false; SeepageAnalysis = false; EigenAnalysis = false;
                    break;
                default:
                    StagedAnalysis = false; SrmAnalysis = false; SeepageAnalysis = false; EigenAnalysis = false; break;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsStagedSolution));
            OnPropertyChanged(nameof(IsSrmSolution));
            OnPropertyChanged(nameof(IsSeepageSolution));
            OnPropertyChanged(nameof(IsEigenSolution));
            _stageTool?.Refresh();
        }
    }

    public bool IsStagedSolution => StagedAnalysis && !SrmAnalysis && !SeepageAnalysis && !EigenAnalysis;
    public bool IsSrmSolution => SrmAnalysis && !SeepageAnalysis && !EigenAnalysis;
    public bool IsSeepageSolution => SeepageAnalysis && !EigenAnalysis;
    public bool IsEigenSolution => EigenAnalysis;

    private void LoadStages(ProjectData d)
    {
        _suspendPersist++;
        try
        {
        LoadStagesCore(d);
        }
        finally { _suspendPersist--; }
    }

    private void LoadStagesCore(ProjectData d)
    {
        StageSetService.EnsureDefaultSet(d);
        Reset(StageSets, d.StageSets.OrderBy(s => s.Seq).ThenBy(s => s.Id));
        Reset(Stages, StageService.Ordered(d.Stages));
        SelectedStageSetId = d.SelectedStageSetId ?? StageSets.FirstOrDefault()?.Id;
        EditingStageSetId = null;
        StageInitMethod = d.InitMethod;
        StagedAnalysis = d.AnalysisMode == "staged";
        SrmAnalysis = string.Equals(d.AnalysisMode, "srm", StringComparison.OrdinalIgnoreCase);
        SeepageAnalysis = string.Equals(d.AnalysisMode, "seepage", StringComparison.OrdinalIgnoreCase);
        EigenAnalysis = string.Equals(d.AnalysisMode, "eigen", StringComparison.OrdinalIgnoreCase);
        EigenNumModes = Math.Max(1, d.EigenNumModes).ToString(CultureInfo.InvariantCulture);
        EigenMassModel = string.Equals(d.EigenMassModel, "lumped", StringComparison.OrdinalIgnoreCase) ? "lumped" : "consistent";
        SrmInitialFactor = d.SrmInitialFactor.ToString(CultureInfo.InvariantCulture);
        SrmFactorIncrement = d.SrmFactorIncrement.ToString(CultureInfo.InvariantCulture);
        SrmResolution = d.SrmResolution.ToString(CultureInfo.InvariantCulture);
        SrmMaxFactor = d.SrmMaxFactor.ToString(CultureInfo.InvariantCulture);
        _stageTool?.Refresh();
    }

    /// <summary>施工阶段组或阶段增删改后，走统一收口写回工程、刷新并落库。</summary>
    public void CommitStageEdits() => CommitProject();

    private void SyncStages(ProjectData d)
    {
        for (int i = 0; i < Stages.Count; i++)
        {
            Stages[i].Seq = i;
            foreach (var it in Stages[i].Items) it.StageId = Stages[i].Id;
        }
        for (int i = 0; i < StageSets.Count; i++) StageSets[i].Seq = i;
        d.StageSets = StageSets.ToList();
        d.SelectedStageSetId = SelectedStageSetId;
        d.Stages = Stages.ToList();
        d.InitMethod = StageInitMethod;
        if (EigenAnalysis) d.AnalysisMode = "eigen";
        else if (SeepageAnalysis) d.AnalysisMode = "seepage";
        else if (SrmAnalysis) d.AnalysisMode = "srm";
        else d.AnalysisMode = StagedAnalysis ? "staged" : "static";
        if (d.ActiveAnalysisCaseId is long acid
            && d.AnalysisCases.FirstOrDefault(c => c.Id == acid) is { } acase
            && acase.SolutionType == "staged"
            && d.AnalysisMode == "staged")
            acase.StageSetId = d.SelectedStageSetId;
        if (int.TryParse(EigenNumModes, NumberStyles.Integer, CultureInfo.InvariantCulture, out var enm))
            d.EigenNumModes = Math.Max(1, enm);
        else
            d.EigenNumModes = 5;
        d.EigenMassModel = string.Equals(EigenMassModel, "lumped", StringComparison.OrdinalIgnoreCase) ? "lumped" : "consistent";
        if (double.TryParse(SrmInitialFactor, NumberStyles.Float, CultureInfo.InvariantCulture, out var f0)) d.SrmInitialFactor = f0;
        if (double.TryParse(SrmFactorIncrement, NumberStyles.Float, CultureInfo.InvariantCulture, out var df)) d.SrmFactorIncrement = df;
        if (double.TryParse(SrmResolution, NumberStyles.Float, CultureInfo.InvariantCulture, out var rs)) d.SrmResolution = rs;
        if (double.TryParse(SrmMaxFactor, NumberStyles.Float, CultureInfo.InvariantCulture, out var fm)) d.SrmMaxFactor = fm;
    }

    partial void OnSrmAnalysisChanged(bool value)
    {
        if (value && StagedAnalysis) StagedAnalysis = false;
        if (value && SeepageAnalysis) SeepageAnalysis = false;
        if (value && EigenAnalysis) EigenAnalysis = false;
        OnPropertyChanged(nameof(SolutionTypeChoice));
        OnPropertyChanged(nameof(IsStagedSolution));
        OnPropertyChanged(nameof(IsSrmSolution));
        OnPropertyChanged(nameof(IsSeepageSolution));
            OnPropertyChanged(nameof(IsEigenSolution));
        CommitProject();
    }

    partial void OnStagedAnalysisChanged(bool value)
    {
        if (value && SrmAnalysis) SrmAnalysis = false;
        if (value && SeepageAnalysis) SeepageAnalysis = false;
        if (value && EigenAnalysis) EigenAnalysis = false;
        OnPropertyChanged(nameof(SolutionTypeChoice));
        OnPropertyChanged(nameof(IsStagedSolution));
        OnPropertyChanged(nameof(IsSrmSolution));
        OnPropertyChanged(nameof(IsSeepageSolution));
            OnPropertyChanged(nameof(IsEigenSolution));
        CommitProject();
    }

    partial void OnSeepageAnalysisChanged(bool value)
    {
        if (value && SrmAnalysis) SrmAnalysis = false;
        if (value && StagedAnalysis) StagedAnalysis = false;
        if (value && EigenAnalysis) EigenAnalysis = false;
        OnPropertyChanged(nameof(SolutionTypeChoice));
        OnPropertyChanged(nameof(IsStagedSolution));
        OnPropertyChanged(nameof(IsSrmSolution));
        OnPropertyChanged(nameof(IsSeepageSolution));
            OnPropertyChanged(nameof(IsEigenSolution));
        CommitProject();
    }

    
    partial void OnEigenAnalysisChanged(bool value)
    {
        if (value && SrmAnalysis) SrmAnalysis = false;
        if (value && StagedAnalysis) StagedAnalysis = false;
        if (value && SeepageAnalysis) SeepageAnalysis = false;
        OnPropertyChanged(nameof(SolutionTypeChoice));
        OnPropertyChanged(nameof(IsStagedSolution));
        OnPropertyChanged(nameof(IsSrmSolution));
        OnPropertyChanged(nameof(IsSeepageSolution));
        OnPropertyChanged(nameof(IsEigenSolution));
        CommitProject();
    }

    /// <summary>
    /// 是否处于「施工阶段编辑」上下文（阶段管理/编辑窗打开中）。
    /// 仅此时 <see cref="ApplyStageViewportPreview"/> 才会写入 StageActive*；离开即 <see cref="LeaveStageEditContext"/>。
    /// </summary>
    public bool IsStageEditContext { get; private set; }

    /// <summary>进入施工阶段编辑上下文：允许视口按累计激活集过滤。</summary>
    public void EnterStageEditContext()
    {
        IsStageEditContext = true;
        // 无选中阶段时不 Clear：等 StageTool.Refresh 选中后再 Apply
        if (_stageTool?.SelectedStage != null)
            ApplyStageViewportPreview(_stageTool.SelectedStage);
    }

    /// <summary>离开施工阶段编辑上下文：清除 StageActive*，其它界面只受树 Hidden* 勾选控制。</summary>
    public void LeaveStageEditContext()
    {
        var hadContext = IsStageEditContext;
        var hadFilter = Visibility.HasStageFilter;
        IsStageEditContext = false;
        if (!hadContext && !hadFilter) return;
        if (Visibility.ClearStageFilter() && Project != null)
            RefreshScene(fit: false);
    }

    /// <summary>
    /// 按施工阶段累计激活状态过滤前处理视口：仅显示该阶段仍激活的区域/构件网格与边界/荷载符号。
    /// 与左侧树 HiddenMeshGroups 取交集。约定：仅在施工阶段编辑窗（IsStageEditContext）内生效；
    /// 离开编辑上下文、切回模型页签、勾选荷载组可见或 1D「显示截面」时清除，避免粘滞过滤挡住其它界面。
    /// </summary>
    public void ApplyStageViewportPreview(StageModel? stage)
    {
        if (Project == null || stage == null || !IsStageEditContext)
        {
            if (Visibility.ClearStageFilter())
                RefreshScene(fit: false);
            return;
        }
        // 优先该阶段所属阶段组；否则当前编辑/选中组；再否则全部阶段
        IEnumerable<StageModel> src;
        if (stage.StageSetId is long stageSetId)
            src = Stages.Where(s => s.StageSetId == stageSetId);
        else
        {
            var setId = EditingStageSetId ?? SelectedStageSetId;
            src = setId is long sid ? Stages.Where(s => s.StageSetId == sid) : Stages;
        }
        var view = StageService.Ordered(src).ToList();
        if (view.All(s => s.Id != stage.Id))
            view = StageService.Ordered(Stages).ToList();
        var st = StageService.States(Project, view);
        var i = view.FindIndex(s => s.Id == stage.Id);
        if (i < 0 || i >= st.Count)
            Visibility.ClearStageFilter();
        else
            Visibility.SetStageFilter(st[i]);
        RefreshScene(fit: false);
    }

    public long NextStageId() => NextId(Stages.Select(s => s.Id));
    public long NextStageSetId() => NextId(StageSets.Select(s => s.Id));

    private StageModel? _scriptStage;

    /// <summary>施工阶段脚本指令（端到端测试；与窗口同一集合）。返回 false = 非本组指令。</summary>
    private bool RunStageCommand(string cmd, string[] a, Dictionary<string, string> kv)
    {
        switch (cmd)
        {
            case "analysis":   // analysis static|staged|srm
                if (a[0] is not ("static" or "staged" or "srm" or "seepage" or "eigen")) throw new FormatException("analysis static|staged|srm|seepage|eigen");
                EigenAnalysis = a[0] == "eigen";
                SeepageAnalysis = a[0] == "seepage";
                SrmAnalysis = a[0] == "srm";
                StagedAnalysis = a[0] == "staged";
                _stageTool?.Refresh();
                AppendLog("[draw-script] 分析模式 " + (SrmAnalysis ? "边坡稳定(SRM)" : StagedAnalysis ? "施工阶段" : "静力"));
                return true;
            case "srm": // srm initial=1 increment=0.1 resolution=0.01 max=3
                SrmAnalysis = true; StagedAnalysis = false; SeepageAnalysis = false; EigenAnalysis = false;
                if (kv.TryGetValue("initial", out var iv)) SrmInitialFactor = iv;
                if (kv.TryGetValue("increment", out var ic)) SrmFactorIncrement = ic;
                if (kv.TryGetValue("resolution", out var rr)) SrmResolution = rr;
                if (kv.TryGetValue("max", out var mx)) SrmMaxFactor = mx;
                _stageTool?.Refresh();
                AppendLog("[draw-script] SRM initial=" + SrmInitialFactor + " increment=" + SrmFactorIncrement + " resolution=" + SrmResolution + " max=" + SrmMaxFactor);
                return true;
            case "initstress": // initstress none|k0|gravity
                if (a[0] is not ("none" or "k0" or "gravity")) throw new FormatException("initstress none|k0|gravity");
                StageInitMethod = a[0];
                CommitProject();
                _stageTool?.Refresh();
                AppendLog($"[draw-script] 初始地应力 {a[0]}");
                return true;
            case "k0":         // k0 <材料id|名称> <值|auto>
            {
                var m = SoilMaterial.Resolve(Materials, a[0]) ?? throw new InvalidOperationException(Loc.Get("Err.MatMissing", a[0]));
                m.K0 = a[1] == "auto" ? null : D(a[1]);
                AppendLog($"[draw-script] 材料 {m.Name} K0 = {(m.K0?.ToString("G4", Inv) ?? "auto")}"); return true;
            }
            case "addstage":   // addstage <名称> [reset=1] [water=y|none] [seepage=1] [steps=n]
            {
                var s = new StageModel { Id = NextStageId(), Name = a.Length > 0 && !a[0].Contains('=') ? a[0] : Loc.Get("Stage.NameN", Stages.Count), Seq = Stages.Count };
                if (kv.TryGetValue("reset", out var r)) s.ResetDisp = r is "1" or "true";
                if (kv.TryGetValue("water", out var w)) s.WaterY = w == "none" ? null : D(w);
                if (kv.TryGetValue("seepage", out var sp)) s.Seepage = sp is "1" or "true";
                if (kv.TryGetValue("srm", out var sm)) s.Srm = sm is "1" or "true";
                if (kv.TryGetValue("steps", out var n)) s.Steps = int.Parse(n);
                Stages.Add(s); _scriptStage = s;
                if (!StagedAnalysis)
                {
                    StagedAnalysis = true;
                    AppendLog("[draw-script] " + Loc.Get("Status.AutoStaged"));
                }
                _stageTool?.Refresh(s);
                AppendLog($"[draw-script] 阶段 {s.Seq} {s.Name}"); return true;
            }
            case "usestage":   // usestage <序号|名称>
                _scriptStage = Stages.FirstOrDefault(s => s.Name == a[0]) ?? Stages[int.Parse(a[0])]; return true;
            case "stageitem":  // stageitem <act|deact|set> <kind> <目标 id/名称> [p=预加力 kN/m] [mat=材料]
            {
                var s = _scriptStage ?? Stages.LastOrDefault() ?? throw new InvalidOperationException(Loc.Get("Stage.Err.NeedAddStage"));
                SyncBack();
                var kind = a[1] is "mat" ? "change_mat" : a[1];
                var t = StageService.Resolve(Project!, kind, a[2]);
                var it = new StageItemModel { StageId = s.Id, Kind = kind, TargetId = t.Id, TargetName = t.Name, Action = a[0].StartsWith("deact") ? "deactivate" : a[0] is "set" || kind == "change_mat" ? "set" : "activate" };
                if (kv.TryGetValue("p", out var pv)) it.Value = D(pv) * 1e3;
                if (kind == "change_mat")
                {
                    var key = kv.GetValueOrDefault("mat") ?? (a.Length > 3 ? a[3] : "");
                    var mat = SoilMaterial.Resolve(Project!.Materials, key) ?? throw new InvalidOperationException(Loc.Get("Err.MatMissing", key));
                    it.Value = mat.Id;
                }
                s.Items.Add(it); _stageTool?.Refresh(s);
                AppendLog($"[draw-script] 阶段「{s.Name}」{it.Display}"); return true;
            }
            case "changemat": // changemat <区域/组> <材料>
            {
                var s = _scriptStage ?? Stages.LastOrDefault() ?? throw new InvalidOperationException(Loc.Get("Stage.Err.NeedAddStage"));
                SyncBack();
                var t = StageService.Resolve(Project!, "change_mat", a[0]);
                var mat = SoilMaterial.Resolve(Project!.Materials, a[1]) ?? throw new InvalidOperationException(Loc.Get("Err.MatMissing", a[1]));
                s.Items.RemoveAll(x => x.Kind is "change_mat" or "mat" && x.TargetId == t.Id && x.TargetName == t.Name);
                var it = new StageItemModel { StageId = s.Id, Kind = "change_mat", TargetId = t.Id, TargetName = t.Name, Action = "set", Value = mat.Id };
                s.Items.Add(it); _stageTool?.Refresh(s);
                AppendLog($"[draw-script] 阶段「{s.Name}」{it.Display}"); return true;
            }
            case "expect-changemat":
            {
                SyncBack();
                var n = Project!.Stages.Sum(s => s.Items.Count(i => i.Kind is "change_mat" or "mat"));
                var ok = n == int.Parse(a[0]);
                AppendLog($"[draw-check] Change Property {n}，期望 {a[0]}：{(ok ? "PASS" : "FAIL")}");
                if (!ok) AppendLog("[error] Change Property 条目数不符");
                return true;
            }
            case "worktab":
                WorkTabIndex = int.Parse(a[0]);
                AppendLog($"[draw-script] 工作步 {WorkTabIndex}");
                return true;
            case "iface": // iface <模板名> bonded|spring|contact [mu= kn= kt=]（kn/kt 为 N/m³）
            {
                var t = StructTemplates.First(x => x.Name == a[0] || x.Type == a[0]);
                if (!StructInterface.TryCanonical(a[1], out var canon, out var err))
                    throw new InvalidOperationException(err);
                if (canon == StructInterface.Contact)
                    ContactGuard.ThrowIfNotBeam(t);
                t.Interface = canon;
                if (kv.TryGetValue("mu", out var muText) && NumericText.TryParse(muText, out var mu)) t.ContactMu = mu;
                if (kv.TryGetValue("kn", out var knText) && NumericText.TryParse(knText, out var kn)) t.ContactKn = kn;
                if (kv.TryGetValue("kt", out var ktText) && NumericText.TryParse(ktText, out var kt)) t.ContactKt = kt;
                if (kv.TryGetValue("mu0", out var mu0))
                    t.ContactIgnoreFrictionInit = mu0.Trim() is not ("0" or "false");
                AppendLog($"[draw-script] 模板 {t.Name} interface={t.Interface}");
                return true;
            }
            case "stagewater": // stagewater <区域 R#|网格组名> <y|none> [line=x1,y1;x2,y2…]（分区水位，存档 10.7）
            {
                var s = _scriptStage ?? Stages.LastOrDefault() ?? throw new InvalidOperationException(Loc.Get("Stage.Err.NeedAddStage"));
                SyncBack();
                var t = StageService.Resolve(Project!, "water", a[0]);
                var (lv, line, err) = StageToolViewModel.ParseWater(a.Length > 1 && !a[1].Contains('=') ? a[1] : "", kv.GetValueOrDefault("line"));
                if (err != null) throw new FormatException(err);
                s.Items.RemoveAll(x => x.Kind == "water" && x.TargetId == t.Id && x.TargetName == t.Name);
                var it = new StageItemModel { StageId = s.Id, Kind = "water", TargetId = t.Id, TargetName = t.Name, Action = "set", Value = lv, Data = line };
                s.Items.Add(it); _stageTool?.Refresh(s);
                AppendLog($"[draw-script] 阶段「{s.Name}」{it.Display}"); return true;
            }
            case "regionwater": // regionwater <区域 R#> <y|none> [line=x1,y1;x2,y2…]
            {
                var r = Regions.First(x => x.Id == long.Parse(a[0].TrimStart('R', 'r')));
                var (lv, line, err) = StageToolViewModel.ParseWater(a.Length > 1 && !a[1].Contains('=') ? a[1] : "", kv.GetValueOrDefault("line"));
                if (err != null) throw new FormatException(err);
                r.WaterTableY = lv; r.WaterLineJson = line;
                AppendLog($"[draw-script] 区域 {r.Name} 水位 {WaterService.Of(r).Describe()}"); return true;
            }
            case "expect-stages":
            {
                var ok = Stages.Count == int.Parse(a[0]);
                AppendLog($"[draw-check] 施工阶段数 {Stages.Count}，期望 {a[0]}：{(ok ? "PASS" : "FAIL")}");
                if (!ok) AppendLog("[error] 施工阶段数不符");
                return true;
            }
            case "stage-verify": VerifyStagesReopen(); return true;
        }
        return false;
    }

    /// <summary>存盘后重读：阶段、激活项、初始应力方法、K0 与内存一致。</summary>
    public void VerifyStagesReopen()
    {
        if (Project == null) return;
        SyncBack(); _db.Save(Project);
        static string Sig(ProjectData p) => JsonSerializer.Serialize(new
        {
            p.InitMethod, p.AnalysisMode,
            K0 = p.Materials.OrderBy(m => m.Id).Select(m => new { m.Id, m.K0 }),
            W = p.Regions.OrderBy(r => r.Id).Select(r => new { r.Id, r.WaterTableY, r.WaterLineJson }),
            S = StageService.Ordered(p.Stages).Select(s => new { s.Id, s.Name, s.Seq, s.ResetDisp, s.WaterY, s.Steps, s.Seepage, s.Srm,
                I = s.Items.Select(i => new { i.Kind, i.TargetId, i.TargetName, i.Action, i.Value, i.Data }) })
        });
        var a = Sig(Project); var b = Sig(_db.Load(Project.DbPath));
        var ok = a == b;
        AppendLog($"[draw-check] 施工阶段存盘重开一致性（{Project.Stages.Count} 个阶段，{Project.Stages.Sum(s => s.Items.Count)} 项）：{(ok ? "PASS" : "FAIL")}");
        if (!ok) AppendLog("[error] 施工阶段重开不一致：\n" + a + "\n" + b);
    }

    /// <summary>施工阶段 result.json 摘要。</summary>
    private void ReadStagedResult(JsonElement root)
    {
        var sb = new System.Text.StringBuilder();
        static string Txt(JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : "";
        static double Num(JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
        var init = Txt(root, "init_method");
        var head = string.IsNullOrEmpty(init)
            ? $"施工阶段分析，节点 {Txt(root, "nnode")} / 单元 {Txt(root, "nelem")}"
            : $"施工阶段分析（初始地应力 {init}），节点 {Txt(root, "nnode")} / 单元 {Txt(root, "nelem")}";
        sb.Append(head);
        // result.json 写的是 stages；history / 构件内力在 post.json，缺了不能抛 KeyNotFoundException。
        if (root.TryGetProperty("stages", out var stages) && stages.ValueKind == JsonValueKind.Array)
        {
            foreach (var h in stages.EnumerateArray())
            {
                sb.Append($"\n{Txt(h, "index")} {Txt(h, "name")}：激活单元 {Txt(h, "n_active")}");
                var uy = Num(h, "uy_surface_mm");
                if (!double.IsNaN(uy)) sb.Append($"，地表 uy = {uy:F3} mm");
            }
        }
        if (root.TryGetProperty("history", out var history) && history.ValueKind == JsonValueKind.Array)
        {
            foreach (var h in history.EnumerateArray())
            {
                var maxDisp = Num(h, "max_disp");
                if (!double.IsNaN(maxDisp))
                    sb.Append($"\n{Txt(h, "index")} {Txt(h, "name")}：激活单元 {Txt(h, "n_active")}，max|u| = {maxDisp * 1000:F3} mm");
                if (!h.TryGetProperty("members", out var members) || members.ValueKind != JsonValueKind.Object) continue;
                foreach (var m in members.EnumerateObject())
                {
                    var v = m.Value;
                    var nMin = Num(v, "N_min");
                    var nMax = Num(v, "N_max");
                    if (double.IsNaN(nMin) || double.IsNaN(nMax)) continue;
                    sb.Append($"；{Txt(v, "name")} N∈[{nMin / 1e3:F1}, {nMax / 1e3:F1}] kN/m");
                    var mu = Num(v, "max_ux");
                    if (!double.IsNaN(mu)) sb.Append($" max ux {mu * 1000:F2} mm");
                    var wx = Num(v, "water_Fx");
                    if (!double.IsNaN(wx)) sb.Append($" 净水压力 Fx {wx / 1e3:F2} kN/m");
                }
            }
        }
        if (root.TryGetProperty("init_impl", out var ii) && ii.ValueKind == JsonValueKind.String)
        {
            var impl = ii.GetString() ?? "";
            sb.Append("\n" + Loc.Get("Stage.Result.InitImpl", impl switch
            {
                "k0-initstrain" => Loc.Get("Stage.Result.InitImpl.K0"),
                "gravity-fallback" => Loc.Get("Stage.Result.InitImpl.K0Fallback"),
                "gravity" => Loc.Get("Stage.Result.InitImpl.Gravity"),
                "none" => Loc.Get("Stage.Result.InitImpl.None"),
                _ => impl,
            }));
        }
        if (root.TryGetProperty("srm_coupled", out var sc) && sc.ValueKind == JsonValueKind.Array)
            foreach (var c in sc.EnumerateArray())
            {
                var nm = c.TryGetProperty("stage_name", out var sn) ? sn.GetString() : "";
                if (c.TryGetProperty("Fs", out var fsv) && fsv.ValueKind == JsonValueKind.Number)
                    sb.Append("\n" + Loc.Get("Stage.Result.SrmFs", nm ?? "", fsv.GetDouble().ToString("F4", CultureInfo.InvariantCulture)));
                else
                    sb.Append("\n" + Loc.Get("Stage.Result.SrmNoFs", nm ?? ""));
            }
        if (root.TryGetProperty("k0_balance", out var kb) && kb.ValueKind == JsonValueKind.Object)
        {
            static double G(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
            if (kb.TryGetProperty("residual_rel", out _))
    sb.Append($"\nK0 平衡修正：σ0 残差 {G(kb, "residual_uncorrected_rel"):E2}·W → 初始阶段残差 {G(kb, "residual_rel"):E1}·W，平衡步 max|u| = {G(kb, "nil_umax_m"):E1} m");
            else if (kb.TryGetProperty("ratio_dev_max", out _))
                sb.Append($"\nK0 初始应力校核：|σh/σv − K0| max = {G(kb, "ratio_dev_max"):E1}，偏差 max = {G(kb, "dev_max_kpa"):E1} kPa（{G(kb, "n_elem"):F0} 单元）");
        }
        sb.Append(ReactionSummary(root, staged: true));
        ResultText = sb.ToString();
        AppendLog("[result] " + ResultText.Replace("\n", " | "));
        StatusText = Loc.Get("Status.Staged", root.GetProperty("stages").GetArrayLength());
    }

/// <summary>边坡稳定 SRM result.json 摘要（GTS NX：Safety Factor = 最后收敛的强度折减系数）。</summary>
    private void ReadSrmResult(JsonElement root)
    {
        var fos = root.TryGetProperty("safety_factor", out var sf) && sf.ValueKind == JsonValueKind.Number ? sf.GetDouble() : (double?)null;
        var msg = root.TryGetProperty("message", out var m) ? m.GetString() : null;
        var sb = new System.Text.StringBuilder();
        sb.Append(Loc.Get("Srm.Result.Title"));
        if (fos is double f)
            sb.Append(Loc.Get("Srm.Result.Fs", f.ToString("F4", CultureInfo.InvariantCulture)));
        else
            sb.Append(Loc.Get("Srm.Result.NoFs"));
        if (!string.IsNullOrWhiteSpace(msg)) sb.Append("\n").Append(msg);
        if (root.TryGetProperty("backend", out var bk) && bk.ValueKind == JsonValueKind.String)
            sb.Append("\n" + Loc.Get("Analysis.Backend", bk.GetString() == "tcl" ? "OpenSees.exe (Tcl)" : "OpenSeesPy"));
        if (root.TryGetProperty("srm", out var srm) && srm.ValueKind == JsonValueKind.Object)
        {
            static double G(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
            sb.Append(Loc.Get("Srm.Result.Controls",
                G(srm, "initial_factor").ToString("G4", CultureInfo.InvariantCulture),
                G(srm, "factor_increment").ToString("G4", CultureInfo.InvariantCulture),
                G(srm, "resolution").ToString("G4", CultureInfo.InvariantCulture)));
            if (srm.TryGetProperty("history", out var hist) && hist.ValueKind == JsonValueKind.Array)
            {
                var nOk = 0; var nFail = 0;
                foreach (var h in hist.EnumerateArray())
                {
                    if (h.TryGetProperty("converged", out var c) && c.ValueKind == JsonValueKind.True) nOk++;
                    else nFail++;
                }
                sb.Append(Loc.Get("Srm.Result.Trials", nOk, nFail));
            }
        }
        if (root.TryGetProperty("uy_surface_mm", out var uy))
            sb.Append($"\n{Loc.Get("Srm.Result.Uy", uy.GetDouble().ToString("F4", CultureInfo.InvariantCulture))}");
        ResultText = sb.ToString();
        AppendLog("[result] " + ResultText.Replace("\n", " | "));
        StatusText = fos is double ff ? Loc.Get("Status.Srm", ff.ToString("F3", CultureInfo.InvariantCulture)) : Loc.Get("Status.SrmFail");
    }

    /// <summary>独立稳态渗流 result.json 摘要。</summary>
    private void ReadSeepageResult(JsonElement root)
    {
        static double G(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
        var ok = root.TryGetProperty("converged", out var cv) && cv.ValueKind == JsonValueKind.True;
        var sb = new System.Text.StringBuilder();
        sb.Append(Loc.Get("Seepage.Result.Title"));
        if (ok)
            sb.Append(Loc.Get("Seepage.Result.Body",
                G(root, "h_min_m").ToString("F3", CultureInfo.InvariantCulture),
                G(root, "h_max_m").ToString("F3", CultureInfo.InvariantCulture),
                G(root, "u_max_kpa").ToString("F2", CultureInfo.InvariantCulture),
                G(root, "grad_max").ToString("G4", CultureInfo.InvariantCulture),
                G(root, "v_max_m_s").ToString("E3", CultureInfo.InvariantCulture)));
        else if (root.TryGetProperty("message", out var m)) sb.Append("\n").Append(m.GetString());
        if (root.TryGetProperty("backend", out var bk) && bk.ValueKind == JsonValueKind.String)
            sb.Append("\n" + Loc.Get("Analysis.Backend", bk.GetString() == "opensees" ? "OpenSees.exe (seepage-tcl)" : "Python FEM"));
        ResultText = sb.ToString();
        AppendLog("[result] " + ResultText.Replace("\n", " | "));
        StatusText = ok ? Loc.Get("Status.Seepage") : Loc.Get("Status.SeepageFail");
    }

    /// <summary>Eigenvalue / modal result.json summary.</summary>
    private void ReadEigenResult(JsonElement root)
    {
        var ok = !root.TryGetProperty("converged", out var cv) || cv.ValueKind != JsonValueKind.False;
        var sb = new System.Text.StringBuilder();
        sb.Append(Loc.Get("Eigen.Result.Title"));
        if (ok && root.TryGetProperty("modes", out var modes) && modes.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in modes.EnumerateArray())
            {
                var i = m.TryGetProperty("mode", out var mi) ? mi.GetInt32() : 0;
                var f = m.TryGetProperty("freq_hz", out var ff) && ff.ValueKind == JsonValueKind.Number
                    ? ff.GetDouble().ToString("G6", CultureInfo.InvariantCulture) : "-";
                var T = m.TryGetProperty("period_s", out var tt) && tt.ValueKind == JsonValueKind.Number
                    ? tt.GetDouble().ToString("G6", CultureInfo.InvariantCulture) : "-";
                sb.Append("\n").Append(Loc.Get("Eigen.Result.Mode", i.ToString(CultureInfo.InvariantCulture), f, T));
            }
            var n = modes.GetArrayLength();
            if (root.TryGetProperty("mass_model", out var mm) && mm.ValueKind == JsonValueKind.String)
                sb.Append("\n").Append(Loc.Get("Analysis.Backend", "OpenSees.exe (eigen-tcl) / " + mm.GetString()));
            ResultText = sb.ToString();
            AppendLog("[result] " + ResultText.Replace("\n", " | "));
            StatusText = Loc.Get("Status.Eigen", n.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            if (root.TryGetProperty("message", out var msg)) sb.Append("\n").Append(msg.GetString());
            else sb.Append("\n").Append(Loc.Get("Eigen.Result.Fail"));
            ResultText = sb.ToString();
            AppendLog("[result] " + ResultText.Replace("\n", " | "));
            StatusText = Loc.Get("Status.EigenFail");
        }
    }

}
