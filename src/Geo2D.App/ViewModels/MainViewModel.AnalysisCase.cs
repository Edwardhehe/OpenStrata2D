using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

public partial class MainViewModel
{
    /// <summary>弹出添加/修改分析工况。未注入时（无界面）直接按当前编辑状态提交。</summary>
    public Func<AnalysisCaseEditorViewModel, bool?>? AskAnalysisCase { get; set; }

    /// <summary>分析页「新建分析工况」，以及分析树右键。</summary>
    [RelayCommand]
    private void NewAnalysisCase() => EditAnalysisCase(null);

    /// <summary>打开分析工况对话框。参数可以是工况、树节点，或空（新建）。</summary>
    [RelayCommand]
    private void EditAnalysisCase(object? payload)
    {
        if (!RequireProject() || Project == null) return;
        SyncBack();
        var existing = payload switch
        {
            AnalysisCaseModel m => Project.AnalysisCases.FirstOrDefault(c => c.Id == m.Id) ?? m,
            TreeNodeViewModel n when n.Payload is AnalysisCaseModel m => Project.AnalysisCases.FirstOrDefault(c => c.Id == m.Id) ?? m,
            _ => null
        };
        var editor = new AnalysisCaseEditorViewModel(Project, existing);
        editor.ApplyAction = () => CommitAnalysisCase(editor.BuildModel());
        editor.ActivationChanged = () => PreviewAnalysisCaseActivation(editor);
        if (AskAnalysisCase == null)
        {
            if (editor.Validate()) editor.ApplyAction();
            return;
        }
        try
        {
            PreviewAnalysisCaseActivation(editor);
            AskAnalysisCase(editor);
        }
        finally
        {
            if (Visibility.ClearCasePreview())
                RefreshScene(false);
        }
    }

    /// <summary>分析工况对话框打开期间，模型只显示当前激活的网格、边界和荷载。</summary>
    public void PreviewAnalysisCaseActivation(AnalysisCaseEditorViewModel editor)
    {
        if (Project == null) return;
        if (!editor.HasGroupActivation)
        {
            if (Visibility.ClearCasePreview())
                RefreshScene(false);
            return;
        }
        Visibility.SetCasePreview(AnalysisCaseService.Preview(
            Project, editor.SolutionKey, editor.ActiveMeshKeys, editor.ActiveBoundKeys, editor.ActiveLoadKeys));
        RefreshScene(false);
    }

    /// <summary>写入分析工况，并把它设为当前求解类型（施工阶段同时指定阶段组）。</summary>
    public void CommitAnalysisCase(AnalysisCaseModel draft)
    {
        if (Project == null || string.IsNullOrWhiteSpace(draft.Name)) return;
        var live = Project.AnalysisCases.FirstOrDefault(c => c.Id == draft.Id);
        if (live == null)
        {
            live = draft;
            Project.AnalysisCases.Add(live);
        }
        else
        {
            live.Name = draft.Name;
            live.Notes = draft.Notes;
            live.SolutionType = draft.SolutionType;
            live.StageSetId = draft.StageSetId;
            live.MeshGroupsJson = draft.MeshGroupsJson;
            live.BoundGroupsJson = draft.BoundGroupsJson;
            live.LoadGroupsJson = draft.LoadGroupsJson;
            live.IndependentLoadGroups = draft.IndependentLoadGroups;
            live.ConvTest = draft.ConvTest;
            live.ConvTol = draft.ConvTol;
            live.ConvIter = draft.ConvIter;
            live.InitMethod = draft.InitMethod;
            live.SrmInitialFactor = draft.SrmInitialFactor;
            live.SrmFactorIncrement = draft.SrmFactorIncrement;
            live.SrmResolution = draft.SrmResolution;
            live.SrmMaxFactor = draft.SrmMaxFactor;
            live.SrmULimitRatio = draft.SrmULimitRatio;
            live.LoadSteps = draft.LoadSteps;
            live.EigenNumModes = draft.EigenNumModes;
            live.EigenMassModel = draft.EigenMassModel;
        }
        Project.ActiveAnalysisCaseId = live.Id;
        PushCaseToProject(live);
        var choice = SolutionTypeChoices.FirstOrDefault(c => c.Key == live.SolutionType) ?? SolutionTypeChoices[0];
        SolutionTypeChoice = choice;
        if (live.SolutionType == "staged" && live.StageSetId != null)
            SelectedStageSetId = live.StageSetId;
        ApplyEdits();
        SideTreeTabIndex = SideTreeLayers.Analysis;
        StatusText = Loc.Get("AnalysisCase.Saved", live.Name);
        AppendLog("[analysis-case] " + StatusText);
    }

    /// <summary>分析树右键：套用该工况已保存的设置并求解。不沿用「同时算全部工况」。</summary>
    [RelayCommand]
    private async Task SolveTreeCase(object? payload)
    {
        if (Project == null || IsBusy) return;
        var ac = payload switch
        {
            AnalysisCaseModel m => Project.AnalysisCases.FirstOrDefault(c => c.Id == m.Id) ?? m,
            TreeNodeViewModel n when n.Payload is AnalysisCaseModel m => Project.AnalysisCases.FirstOrDefault(c => c.Id == m.Id) ?? m,
            _ => null
        };
        if (ac == null) return;
        var restoreAll = SolveAllCases;
        SolveAllCases = false;
        var baseline = CaptureCaseNumericsBaseline();
        try
        {
            ApplyAnalysisCase(ac, baseline);
            await SolveProjectAsync();
        }
        finally
        {
            SolveAllCases = restoreAll;
        }
    }

    /// <summary>把分析工况上已经保存的求解类型、阶段组和数值控制套到当前求解。</summary>
    /// <param name="baseline">批量求解开始前的工程级数值。空白项回落到这里，避免串上一工况。</param>
    public void ApplyAnalysisCase(AnalysisCaseModel ac, CaseNumericsBaseline? baseline = null)
    {
        if (Project == null) return;
        Project.ActiveAnalysisCaseId = ac.Id;
        PushCaseToProject(ac, baseline);
        var choice = SolutionTypeChoices.FirstOrDefault(c => c.Key == ac.SolutionType) ?? SolutionTypeChoices[0];
        SolutionTypeChoice = choice;
        if (ac.SolutionType == "staged" && ac.StageSetId != null)
            SelectedStageSetId = ac.StageSetId;
        SyncStages(Project);
    }

    /// <summary>批量求解开始前记下的工程级数值。工况留空时回到这份，而不是上一个工况。</summary>
    public readonly record struct CaseNumericsBaseline(
        string InitMethod,
        double SrmInitialFactor,
        double SrmFactorIncrement,
        double SrmResolution,
        double SrmMaxFactor,
        int EigenNumModes,
        string EigenMassModel,
        double SrmULimitRatio,
        int? LoadSteps);

    /// <summary>记下当前工程上的初始地应力、SRM 和特征值，供随后多个工况回落。</summary>
    public CaseNumericsBaseline CaptureCaseNumericsBaseline()
    {
        var p = Project;
        return new CaseNumericsBaseline(
            string.IsNullOrWhiteSpace(p?.InitMethod) ? "k0" : p!.InitMethod,
            p?.SrmInitialFactor ?? 1.0,
            p?.SrmFactorIncrement ?? 0.1,
            p?.SrmResolution ?? 0.01,
            p?.SrmMaxFactor ?? 3.0,
            Math.Max(1, p?.EigenNumModes ?? 5),
            string.Equals(p?.EigenMassModel, "lumped", StringComparison.OrdinalIgnoreCase) ? "lumped" : "consistent",
            p?.SrmULimitRatio > 0 ? p.SrmULimitRatio : 0.05,
            p?.LoadSteps is int n && n > 0 ? n : null);
    }

    /// <summary>
    /// 把工况上的初始地应力、SRM、特征值写到求解器读取的工程级字段。
    /// 空白项回落到 <paramref name="baseline"/>；未给时用调用当下的工程值。
    /// </summary>
    public void PushCaseToProject(AnalysisCaseModel ac, CaseNumericsBaseline? baseline = null)
    {
        if (Project == null) return;
        var b = baseline ?? CaptureCaseNumericsBaseline();
        var inv = CultureInfo.InvariantCulture;

        var init = string.IsNullOrWhiteSpace(ac.InitMethod) ? b.InitMethod : ac.InitMethod.Trim();
        if (string.IsNullOrWhiteSpace(init)) init = "k0";
        StageInitMethod = init;
        Project.InitMethod = init;

        var srm0 = ac.SrmInitialFactor ?? b.SrmInitialFactor;
        var srmInc = ac.SrmFactorIncrement ?? b.SrmFactorIncrement;
        var srmRes = ac.SrmResolution ?? b.SrmResolution;
        var srmMax = ac.SrmMaxFactor ?? b.SrmMaxFactor;
        SrmInitialFactor = srm0.ToString(inv);
        SrmFactorIncrement = srmInc.ToString(inv);
        SrmResolution = srmRes.ToString(inv);
        SrmMaxFactor = srmMax.ToString(inv);
        Project.SrmInitialFactor = srm0;
        Project.SrmFactorIncrement = srmInc;
        Project.SrmResolution = srmRes;
        Project.SrmMaxFactor = srmMax;
        Project.SrmULimitRatio = ac.SrmULimitRatio is double ulim && ulim > 0 ? ulim : b.SrmULimitRatio;
        Project.LoadSteps = ac.LoadSteps is int nstep && nstep > 0 ? nstep : b.LoadSteps;

        var modes = Math.Max(1, ac.EigenNumModes ?? b.EigenNumModes);
        var mass = string.IsNullOrWhiteSpace(ac.EigenMassModel) ? b.EigenMassModel : ac.EigenMassModel.Trim();
        if (!string.Equals(mass, "lumped", StringComparison.OrdinalIgnoreCase)) mass = "consistent";
        EigenNumModes = modes.ToString(inv);
        EigenMassModel = mass;
        Project.EigenNumModes = modes;
        Project.EigenMassModel = mass;
    }
}
