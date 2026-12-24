using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Post;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>后处理（Phase 3）：结果加载、后处理窗口、命令行自动化参数。</summary>
public partial class MainViewModel
{
    private PostViewModel? _post;
    public PostViewModel Post => _post ??= CreatePost();

    private PostViewModel CreatePost()
    {
        var p = new PostViewModel(() => RefreshScene(fit: false), AppendLog);
        Drawing.PostClick = w => p.Active && p.Click(w.X, w.Y);
        Drawing.PostFinish = () => p.Active && p.FinishPick();
        return p;
    }

    /// <summary>视图层注册：按名称打开（或激活）非模态工具窗口（post / mesh / struct）。</summary>
    public Action<string>? ShowWindow { get; set; }

    /// <summary>视图层注册：模态材料参数对话框。返回 true 表示用户点了确定且校验通过。</summary>
    public Func<MaterialEditorViewModel, bool?>? AskMaterial { get; set; }
    /// <summary>视图层注册：模态截面规格对话框。</summary>
    public Func<SectionEditorViewModel, bool?>? AskSection { get; set; }
    /// <summary>View: modal new-project (units/name) dialog.</summary>
    public Func<NewProjectViewModel, bool?>? AskNewProject { get; set; }

    [RelayCommand]
    public void OpenPostWindow()
    {
        if (Project == null)
        {
            if (!Headless) System.Windows.MessageBox.Show(Loc.Get("Dlg.NeedProject"), Loc.Get("App.Name"));
            return;
        }
        if (Post.Data == null) LoadPostResults();
        if (Post.Data == null)
        {
            if (!Headless) System.Windows.MessageBox.Show(Loc.Get("Post.NoResult"), Loc.Get("App.Name"));
            return;
        }
        // 打开后处理即进入结果锁（解锁建模态下点后处理会重新锁定）
        if (!IsResultsLocked)
            EnterResultsLocked(activatePost: true);
        else
            Post.Active = true;
        ShowWindow?.Invoke("post");
    }

    private void LoadPostResults()
    {
        if (Project == null) return;
        try { Post.Load(Project.ProjectPath); if (Post.Data != null) AppendLog("[post] " + Post.Info); }
        catch (Exception ex)
        {
            Post.ClearLoaded();
            IsResultsLocked = false;
            HasResultSession = false;
            AppendLog("[post][warn] " + ex.Message);
        }
    }

    /// <summary>命令行：--contour q --result t --stage seq|名称|#序号 --history 序列键 --levels n --range a b --deform s|auto</summary>
    public void ApplyPostArgs(Func<string, string?> arg, Func<string, bool> has)
    {
        LoadPostResults();
        if (Post.Data == null) { AppendLog(Loc.Get("Post.Err.NoResult")); return; }
        if (arg("--result") is string r) Post.Target = r;
        if (arg("--stage") is string sg && !Post.SelectStage(sg)) AppendLog(Loc.Get("Post.Warn.NoStage", sg));
        if (arg("--history") is string hs && !Post.SelectHistory(hs)) AppendLog(Loc.Get("Post.Warn.NoHist", hs));
        if (has("--history-export")) Post.ExportHistory();
        if (arg("--contour") is string q && Enum.TryParse<PostQuantity>(q, true, out var pq)) { var hit = Post.Quantities.FirstOrDefault(x => x.Q == pq); if (hit != null) Post.Quantity = hit; else AppendLog(Loc.Get("Post.Warn.NoQty", q, Post.Quantity?.Q)); }
        if (arg("--levels") is string lv)
        {
            if (int.TryParse(lv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var levels) && levels > 0)
                Post.Levels = levels;
            else AppendLog(Loc.Get("Err.NotNum", "--levels", lv));
        }
        if (arg("--range") is string rg)
        {
            var p = rg.Split(',', StringSplitOptions.TrimEntries);
            if (p.Length >= 2)
            {
                Post.AutoRange = false; Post.MinText = p[0]; Post.MaxText = p[1];
            }
            else AppendLog(Loc.Get("Err.NotNum", "--range", rg));
        }
        if (arg("--diagram") is string dg && Enum.TryParse<DiagramKind>(dg, true, out var dk)) Post.Diagram = dk;
        if (arg("--dscale") is string ds) Post.DiagramScaleText = ds;
        if (has("--no-contour")) Post.ShowContour = false;
        if (arg("--post-tab") is string tb)
        {
            if (int.TryParse(tb, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tab) && tab >= 0)
                Post.TabIndex = tab;
            else AppendLog(Loc.Get("Err.NotNum", "--post-tab", tb));
        }
        if (arg("--cut") is string cut) { Post.CutText = cut; Post.UpdateSection(); }
        if (has("--cut-export")) Post.ExportSection();
        if (has("--no-extremes")) Post.ShowExtremes = false;
        if (has("--plastic")) Post.ShowPlastic = true;
        if (has("--streamlines")) Post.ShowStreamlines = true;
        if (has("--no-streamlines")) Post.ShowStreamlines = false;
        if (arg("--view") is string vw)
        {
            var parts = vw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4 && parts.All(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)))
            {
                var vb = parts.Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                Post.ViewBox = (vb[0], vb[1], vb[2], vb[3]);
            }
            else AppendLog(Loc.Get("Err.NotNum", "--view", vw));
        }
        if (arg("--deform") is string df) { Post.Deformed = true; Post.ScaleText = df; }
        Post.Active = true;
        if (arg("--query") is string qq && PostSection.Parse(qq) is { Count: 1 } qp) Post.Query(qp[0].X, qp[0].Y);
        Post.UpdatePlasticInfo();
        if (Post.ShowPlastic) AppendLog("[post] " + Post.PlasticInfo);
        RefreshScene(fit: true);
        if (has("--export")) Post.ExportTables();
        AppendLog(Loc.Get("Post.Info.Contour", Post.Quantity?.Label, Post.Target, Post.Levels) + (Post.Deformed ? Loc.Get("Post.Info.Deform", Post.Scale().ToString("G4", CultureInfo.InvariantCulture)) : ""));
    }
}
