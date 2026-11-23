using System.IO;
using System.Linq;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class AnalysisCaseTests
{
    static ProjectData Sample()
    {
        var p = new ProjectData { AnalysisMode = "static" };
        p.StageSets.Add(new StageSetModel { Id = 3, Name = "开挖组", Seq = 0, GroupType = StageSetGroupTypes.Stress });
        p.Regions.Add(new RegionModel { Id = 1, Name = "填土", MeshGroup = "土体" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "未分组" });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "底", Type = "fixed", Group = "底边" });
        p.Loads.Add(new LoadModel { Id = 1, Name = "KEEP_LOAD_ZZ", Type = "edge_pressure", Group = "超载" });
        p.Loads.Add(new LoadModel { Id = 2, Name = "DROP_LOAD_ZZ", Type = "edge_pressure", Group = "自重外" });
        p.SeepageBcs.Add(new SeepageBcModel { Id = 1, Name = "上游", Kind = "nodal_head", Group = "上游水头", Value = 10 });
        p.SeepageBcs.Add(new SeepageBcModel { Id = 2, Name = "下游", Kind = "nodal_head", Group = "下游水头", Value = 2 });
        return p;
    }

    [Fact]
    public void Static_ListsMeshBoundAndLoads_BothSidesStartActive()
    {
        var editor = new AnalysisCaseEditorViewModel(Sample(), null);
        Assert.Equal(new[] { "mesh", "bound", "load" }, editor.AllRoots.Select(n => n.Folder));
        Assert.Equal(editor.AllRoots.Count, editor.ActiveRoots.Count);
        Assert.Contains(editor.AllRoots.First(n => n.Folder == "mesh").Children, n => n.Key == "" && n.Title == "默认网格组");
        Assert.Contains(editor.AllRoots.First(n => n.Folder == "mesh").Children, n => n.Key == "土体");
        Assert.False(editor.IsStaged);
    }

    [Fact]
    public void Staged_ClearsGroups_AndKeepsStageSet()
    {
        var editor = new AnalysisCaseEditorViewModel(Sample(), null);
        editor.SolutionKey = "staged";
        Assert.True(editor.IsStaged);
        Assert.Empty(editor.AllRoots);
        Assert.Empty(editor.ActiveRoots);
        Assert.Equal(3L, editor.StageSetId);
        var model = editor.BuildModel();
        Assert.Equal("staged", model.SolutionType);
        Assert.Equal(3L, model.StageSetId);
        Assert.Null(model.MeshGroupsJson);
        Assert.Null(model.LoadGroupsJson);
    }

    [Fact]
    public void Seepage_OmitsStaticLoads_AndUsesSeepageBounds()
    {
        var editor = new AnalysisCaseEditorViewModel(Sample(), null);
        editor.SolutionKey = "seepage";
        Assert.Equal(new[] { "mesh", "bound" }, editor.AllRoots.Select(n => n.Folder));
        var bounds = editor.AllRoots.First(n => n.Folder == "bound").Children.Select(n => n.Key).ToList();
        Assert.Contains("上游水头", bounds);
        Assert.Contains("下游水头", bounds);
        Assert.DoesNotContain("底边", bounds);
    }

    [Fact]
    public void Deactivate_DropsLoadGroup_FromActiveAndModel()
    {
        var editor = new AnalysisCaseEditorViewModel(Sample(), null);
        var node = editor.ActiveRoots.First(n => n.Folder == "load").Children.First(n => n.Key == "自重外");
        editor.SelectedActive = node;
        editor.DeactivateCommand.Execute(null);
        var activeLoads = editor.ActiveRoots.First(n => n.Folder == "load").Children.Select(n => n.Key);
        Assert.DoesNotContain("自重外", activeLoads);
        Assert.Contains("超载", activeLoads);
        var saved = AnalysisCaseService.ParseGroups(editor.BuildModel().LoadGroupsJson);
        Assert.Contains("超载", saved!);
        Assert.DoesNotContain("自重外", saved!);
    }

    [Fact]
    public void Scope_FiltersLoads_AndSeepageBounds()
    {
        var p = Sample();
        p.AnalysisCases.Add(new AnalysisCaseModel
        {
            Id = 1,
            Name = "静力1",
            SolutionType = "static",
            LoadGroupsJson = AnalysisCaseService.FormatGroups(new[] { "超载" }),
            MeshGroupsJson = AnalysisCaseService.FormatGroups(AnalysisCaseService.MeshNames(p)),
            BoundGroupsJson = AnalysisCaseService.FormatGroups(new[] { "底边" })
        });
        p.ActiveAnalysisCaseId = 1;
        var scope = AnalysisCaseService.Scope(p);
        Assert.Equal(new[] { "KEEP_LOAD_ZZ" }, scope.Loads!.Select(l => l.Name));
        Assert.Equal(new[] { "底" }, scope.Constraints!.Select(c => c.Name));

        p.AnalysisMode = "seepage";
        p.AnalysisCases[0].SolutionType = "seepage";
        p.AnalysisCases[0].BoundGroupsJson = AnalysisCaseService.FormatGroups(new[] { "上游水头" });
        var seep = AnalysisCaseService.Scope(p);
        Assert.Null(seep.Loads);
        Assert.Equal(new[] { "上游" }, seep.SeepageBcs!.Select(s => s.Name));
    }

    [Fact]
    public void StagedScope_DoesNotFilterGroups()
    {
        var p = Sample();
        p.AnalysisMode = "staged";
        p.AnalysisCases.Add(new AnalysisCaseModel
        {
            Id = 4,
            Name = "阶段",
            SolutionType = "staged",
            StageSetId = 3,
            LoadGroupsJson = "[]"
        });
        p.ActiveAnalysisCaseId = 4;
        var scope = AnalysisCaseService.Scope(p);
        Assert.NotNull(scope.Case);
        Assert.Null(scope.Loads);
        Assert.Null(scope.MeshRegionIds);
    }

    [Fact]
    public void Scope_MeshSubset_LimitsRegionIds()
    {
        var p = Sample();
        p.AnalysisCases.Add(new AnalysisCaseModel
        {
            Id = 2,
            Name = "仅土体",
            SolutionType = "static",
            MeshGroupsJson = AnalysisCaseService.FormatGroups(new[] { "土体" }),
            BoundGroupsJson = AnalysisCaseService.FormatGroups(AnalysisCaseService.BoundNames(p, "static")),
            LoadGroupsJson = AnalysisCaseService.FormatGroups(AnalysisCaseService.LoadNames(p))
        });
        p.ActiveAnalysisCaseId = 2;
        var scope = AnalysisCaseService.Scope(p);
        Assert.Equal(new long[] { 1 }, scope.MeshRegionIds);
    }

    [Fact]
    public void Db_RoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_ac_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.AnalysisCases.Add(new AnalysisCaseModel
            {
                Id = 7,
                Name = "稳态",
                Notes = "说明",
                SolutionType = "seepage",
                MeshGroupsJson = "[\"\"]",
                BoundGroupsJson = "[\"上游水头\"]",
                IndependentLoadGroups = true
            });
            p.ActiveAnalysisCaseId = 7;
            db.Save(p);
            var q = db.Load(p.DbPath);
            var ac = Assert.Single(q.AnalysisCases);
            Assert.Equal("稳态", ac.Name);
            Assert.Equal("seepage", ac.SolutionType);
            Assert.Equal("说明", ac.Notes);
            Assert.True(ac.IndependentLoadGroups);
            Assert.Equal("[\"\"]", ac.MeshGroupsJson);
            Assert.Equal(7L, q.ActiveAnalysisCaseId);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Generate_WritesOnlyActivatedLoad()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_acg_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.AnalysisMode = "static";
            p.Loads.Add(new LoadModel { Id = 1, Name = "KEEP_LOAD_ZZ", Type = "edge_pressure", Group = "超载" });
            p.Loads.Add(new LoadModel { Id = 2, Name = "DROP_LOAD_ZZ", Type = "edge_pressure", Group = "自重外" });
            p.AnalysisCases.Add(new AnalysisCaseModel
            {
                Id = 1,
                Name = "静力",
                SolutionType = "static",
                LoadGroupsJson = AnalysisCaseService.FormatGroups(new[] { "超载" }),
                MeshGroupsJson = AnalysisCaseService.FormatGroups(AnalysisCaseService.MeshNames(p)),
                BoundGroupsJson = AnalysisCaseService.FormatGroups(AnalysisCaseService.BoundNames(p, "static"))
            });
            p.ActiveAnalysisCaseId = 1;
            var text = new ScriptGenerator().ParamsJson(p);
            Assert.Contains("KEEP_LOAD_ZZ", text);
            Assert.DoesNotContain("DROP_LOAD_ZZ", text);
            Assert.Contains("\"independent_load_groups\": false", text);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SideTree_ShowsAnalysisCase()
    {
        Assert.True(SideTreeLayers.Show("acase", SideTreeLayers.Analysis));
        Assert.False(SideTreeLayers.Show("acase", SideTreeLayers.Model));
        Assert.Contains("acase", SideTreeLayers.ExpectedRoots(SideTreeLayers.Analysis));
    }

    [Fact]
    public void Convergence_DefaultCase_IsNotExplicit()
    {
        var p = new ProjectData();
        Assert.False(TclConvergence.IsExplicit(p));
        p.AnalysisCases.Add(new AnalysisCaseModel { Id = 1, Name = "a" });
        p.ActiveAnalysisCaseId = 1;
        Assert.False(TclConvergence.IsExplicit(p));
        p.AnalysisCases[0].ConvTest = "";
        Assert.False(TclConvergence.IsExplicit(p));
        p.AnalysisCases[0].ConvTest = TclConvergence.DefaultTest;
        p.AnalysisCases[0].ConvTol = 1e-3;
        Assert.True(TclConvergence.IsExplicit(p));
    }

    [Fact]
    public void BuildModel_BlankInitMethod_StaysNull()
    {
        var editor = new AnalysisCaseEditorViewModel(Sample(), null);
        editor.InitMethod = "  ";
        Assert.Null(editor.BuildModel().InitMethod);
        editor.InitMethod = "gravity";
        Assert.Equal("gravity", editor.BuildModel().InitMethod);
    }

    [Fact]
    public void ControlEdit_Restore_DropsCancelledChoices()
    {
        var p = Sample();
        p.InitMethod = "gravity";
        var editor = new AnalysisCaseEditorViewModel(p, null);
        var saved = editor.CaptureControlEdit();
        editor.InitMethod = "none";
        editor.ConvTest = TclConvergence.Energy;
        editor.SrmInitialText = "2.5";
        editor.EigenMass = "lumped";
        editor.EigenModesText = "9";
        editor.RestoreControlEdit(saved);
        Assert.Equal("gravity", editor.InitMethod);
        Assert.Equal(saved.ConvTest, editor.ConvTest);
        Assert.Equal(saved.SrmInitialText, editor.SrmInitialText);
        Assert.Equal(saved.EigenMass, editor.EigenMass);
        Assert.Equal(saved.EigenModesText, editor.EigenModesText);
    }

    [Fact]
    public void DeactivateMesh_Notifies_AndPreviewDropsRegion()
    {
        var p = Sample();
        var editor = new AnalysisCaseEditorViewModel(p, null);
        var n = 0;
        editor.ActivationChanged = () => n++;
        var node = editor.ActiveRoots.First(x => x.Folder == "mesh").Children.First(x => x.Key == "土体");
        editor.SelectedActive = node;
        editor.DeactivateCommand.Execute(null);
        Assert.Equal(1, n);
        Assert.DoesNotContain("土体", editor.ActiveMeshKeys);
        var preview = AnalysisCaseService.Preview(
            p, editor.SolutionKey, editor.ActiveMeshKeys, editor.ActiveBoundKeys, editor.ActiveLoadKeys);
        Assert.DoesNotContain(1L, preview.Regions);
        Assert.Contains(2L, preview.Regions);
        Assert.Contains(1L, preview.Constraints);
        Assert.Contains(1L, preview.Loads);
        Assert.Empty(preview.Seepage);
        var vis = new ViewportVisibility();
        vis.SetCasePreview(preview);
        Assert.False(vis.IsRegionVisible(p.Regions[0]));
        Assert.False(vis.IsMeshOfRegionVisible(p.Regions[0]));
        Assert.True(vis.IsRegionVisible(p.Regions[1]));
        Assert.True(vis.IsConstraintVisible(1));
        Assert.True(vis.IsLoadVisible(1));
        Assert.False(vis.IsSeepageVisible(1));
        Assert.True(vis.ClearCasePreview());
        Assert.True(vis.IsRegionVisible(p.Regions[0]));
        Assert.True(vis.IsSeepageVisible(1));
    }

    [Fact]
    public void SolveFilter_DropsInactiveMeshLoadsAndEdges_WithoutMutatingProject()
    {
        var p = Sample();
        p.AnalysisCases.Add(new AnalysisCaseModel
        {
            Id = 1,
            Name = "静力2",
            SolutionType = "static",
            MeshGroupsJson = AnalysisCaseService.FormatGroups(new[] { AnalysisCaseService.MeshDefaultKey }),
            BoundGroupsJson = AnalysisCaseService.FormatGroups(new[] { "底边" }),
            LoadGroupsJson = AnalysisCaseService.FormatGroups(new[] { "超载" })
        });
        p.ActiveAnalysisCaseId = 1;
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 0, Y = 1 },
                new MeshNodeRow { Id = 4, X = 10, Y = 0 },
                new MeshNodeRow { Id = 5, X = 11, Y = 0 },
                new MeshNodeRow { Id = 6, X = 10, Y = 1 }
            },
            Elements =
            {
                new MeshElementRow { Id = 11, N1 = 1, N2 = 2, N3 = 3, RegionId = 1, MeshGroup = "土体" },
                new MeshElementRow { Id = 22, N1 = 4, N2 = 5, N3 = 6, RegionId = 2 }
            },
            EdgeSegs =
            {
                new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 10 },
                new MeshEdgeSegRow { Id = 2, N1 = 4, N2 = 5, GeoEdgeId = 11 }
            }
        };
        var logs = new List<string>();
        var (solved, filtered) = AnalysisSolveFilter.Apply(p, mesh, logs.Add);
        Assert.NotSame(p, solved);
        Assert.Equal(2, p.Loads.Count);
        Assert.Equal(new[] { "KEEP_LOAD_ZZ" }, solved.Loads.Select(l => l.Name));
        Assert.Equal(new[] { "底" }, solved.Constraints.Select(c => c.Name));
        Assert.Equal(new[] { 22 }, filtered.Elements.Select(e => e.Id));
        Assert.Equal(new[] { 4, 5, 6 }, filtered.Nodes.Select(n => n.Id).OrderBy(id => id));
        Assert.Equal(new[] { 2 }, filtered.EdgeSegs.Select(s => s.Id));
        Assert.Contains(logs, line => line.Contains("单元 1/2"));

        p.AnalysisMode = "staged";
        p.AnalysisCases[0].SolutionType = "staged";
        var (sameP, sameM) = AnalysisSolveFilter.Apply(p, mesh, null);
        Assert.Same(p, sameP);
        Assert.Same(mesh, sameM);
    }
}
