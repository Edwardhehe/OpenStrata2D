using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>分析工况：组目录、对话框、求解过滤、脚本、存档、撤销与分析树。</summary>
public class AnalysisCaseCoverageTests
{
    static string Tmp(string tag) => Path.Combine(Path.GetTempPath(), "geo2d_ac_" + tag + "_" + Guid.NewGuid().ToString("N"));

    static ProjectData Rich()
    {
        var p = new ProjectData { AnalysisMode = "static", SelectedStageSetId = 3 };
        p.StageSets.Add(new StageSetModel { Id = 9, Name = "后做", Seq = 2, GroupType = StageSetGroupTypes.Seepage });
        p.StageSets.Add(new StageSetModel { Id = 3, Name = "开挖组", Seq = 0, GroupType = StageSetGroupTypes.Stress });
        p.Regions.Add(new RegionModel { Id = 1, Name = "填土", MeshGroup = "土体" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "未分组" });
        p.Regions.Add(new RegionModel { Id = 3, Name = "空白组", MeshGroup = "  " });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "底", Type = "fixed", Group = "底边" });
        p.Constraints.Add(new ConstraintModel { Id = 2, Name = "默认边", Type = "fixed", Group = null });
        p.Constraints.Add(new ConstraintModel { Id = 3, Name = "空格边", Type = "fixed", Group = "  底边  " });
        p.Loads.Add(new LoadModel { Id = 1, Name = "KEEP_LOAD_ZZ", Type = "edge_pressure", Group = "超载" });
        p.Loads.Add(new LoadModel { Id = 2, Name = "DROP_LOAD_ZZ", Type = "edge_pressure", Group = "自重外" });
        p.Loads.Add(new LoadModel { Id = 3, Name = "GRAV_ZZ", Type = "gravity", Group = null });
        p.SeepageBcs.Add(new SeepageBcModel { Id = 1, Name = "上游", Kind = "nodal_head", Group = "上游水头", Value = 10 });
        p.SeepageBcs.Add(new SeepageBcModel { Id = 2, Name = "下游", Kind = "nodal_head", Group = "下游水头", Value = 2 });
        p.SeepageBcs.Add(new SeepageBcModel { Id = 3, Name = "未分组水头", Kind = "nodal_head", Group = "  ", Value = 1 });
        p.StructTemplates.Add(new StructTemplate { Id = 1, Name = "梁", Type = "beam", E = 30e9, A = 0.01, I = 1e-4 });
        p.StructMembers.Add(new StructMember { Id = 1, Name = "桩在土体", TemplateId = 1, Group = "土体", EdgesJson = "[]" });
        p.StructMembers.Add(new StructMember { Id = 2, Name = "未分组桩", TemplateId = 1, Group = "-", EdgesJson = "[]" });
        p.StructMembers.Add(new StructMember { Id = 3, Name = "空组桩", TemplateId = 1, Group = null, EdgesJson = "[]" });
        p.StructMembers.Add(new StructMember { Id = 4, Name = "支护", TemplateId = 1, Group = "  土体  ", EdgesJson = "[]" });
        p.StructMembers.Add(new StructMember { Id = 5, Name = "锚杆组", TemplateId = 1, Group = "锚杆", EdgesJson = "[]" });
        return p;
    }

    static AnalysisCaseModel Case(ProjectData p, string type, string? mesh, string? bound, string? load, long id = 1) =>
        new()
        {
            Id = id,
            Name = type + id,
            SolutionType = type,
            MeshGroupsJson = mesh,
            BoundGroupsJson = bound,
            LoadGroupsJson = load
        };

    static void Activate(ProjectData p, AnalysisCaseModel ac)
    {
        p.AnalysisCases.Add(ac);
        p.ActiveAnalysisCaseId = ac.Id;
        p.AnalysisMode = ac.SolutionType;
    }

    static JsonObject ParamsOf(ProjectData p)
    {
        return JsonNode.Parse(new ScriptGenerator().ParamsJson(p))!.AsObject();
    }

    static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
                return Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("repo root");
    }

    [Theory]
    [InlineData("staged", true)]
    [InlineData("STAGED", true)]
    [InlineData(" static ", false)]
    [InlineData("seepage", false)]
    [InlineData("srm", false)]
    [InlineData("eigen", false)]
    [InlineData(null, false)]
    public void IsStaged_OnlyConstruction(string? type, bool staged) =>
        Assert.Equal(staged, AnalysisCaseService.IsStaged(type));

    [Theory]
    [InlineData("static", true)]
    [InlineData("srm", true)]
    [InlineData("eigen", true)]
    [InlineData("SRM", true)]
    [InlineData("seepage", false)]
    [InlineData("SEEPAGE", false)]
    [InlineData("staged", false)]
    [InlineData(null, true)]
    public void ShowsLoads_HidesSeepageAndStaged(string? type, bool show) =>
        Assert.Equal(show, AnalysisCaseService.ShowsLoads(type));

    [Fact]
    public void MeshNames_DefaultPlusFacesAndStructGroups_SkipDash()
    {
        var names = AnalysisCaseService.MeshNames(Rich());
        Assert.Equal("", names[0]);
        Assert.Contains("土体", names);
        Assert.Contains("锚杆", names);
        Assert.DoesNotContain("-", names);
        Assert.Equal(names.Distinct(StringComparer.Ordinal).Count(), names.Count);
        Assert.Equal(new[] { "" }, AnalysisCaseService.MeshNames(new ProjectData()));
    }

    [Fact]
    public void MeshKey_BlankIsDefault()
    {
        Assert.Equal("", AnalysisCaseService.MeshKey(new RegionModel { MeshGroup = null }));
        Assert.Equal("", AnalysisCaseService.MeshKey(new RegionModel { MeshGroup = "  " }));
        Assert.Equal("土体", AnalysisCaseService.MeshKey(new RegionModel { MeshGroup = " 土体 " }));
    }

    [Fact]
    public void BoundNames_MechanicalIncludesDefault_SeepageUsesHeadGroups()
    {
        var mech = AnalysisCaseService.BoundNames(Rich(), "static");
        Assert.Contains(BoundGroups.Default, mech);
        Assert.Contains("底边", mech);
        Assert.DoesNotContain("上游水头", mech);

        var seep = AnalysisCaseService.BoundNames(Rich(), "Seepage");
        Assert.Contains("上游水头", seep);
        Assert.Contains("下游水头", seep);
        Assert.Contains(AnalysisCaseService.SeepageDefault(), seep);
        Assert.DoesNotContain("底边", seep);

        var empty = AnalysisCaseService.BoundNames(new ProjectData(), "seepage");
        Assert.Equal(new[] { AnalysisCaseService.SeepageDefault() }, empty);
    }

    [Fact]
    public void SeepageKey_BlankUsesDefault_Trimmed()
    {
        Assert.Equal(AnalysisCaseService.SeepageDefault(), AnalysisCaseService.SeepageKey(new SeepageBcModel()));
        Assert.Equal("上游水头", AnalysisCaseService.SeepageKey(new SeepageBcModel { Group = " 上游水头 " }));
    }

    [Fact]
    public void Display_LocalizesDefaults_PassesNamedGroups()
    {
        Assert.Equal("默认网格组", AnalysisCaseService.Display("mesh", ""));
        Assert.Equal("土体", AnalysisCaseService.Display("mesh", "土体"));
        Assert.Equal(Loc.Get("Bound.Group.Default"), AnalysisCaseService.Display("bound", BoundGroups.Default));
        Assert.Equal("底边", AnalysisCaseService.Display("bound", "底边"));
        Assert.Equal(Loc.Get("Load.Group.Default"), AnalysisCaseService.Display("load", LoadGroups.Default));
        Assert.Equal("超载", AnalysisCaseService.Display("load", "超载"));
        Assert.Equal("其它", AnalysisCaseService.Display("contact", "其它"));
    }

    [Fact]
    public void ParseAndFormat_NullMeansAll_EmptyArrayMeansNone()
    {
        Assert.Null(AnalysisCaseService.ParseGroups(null));
        Assert.Null(AnalysisCaseService.ParseGroups("  "));
        Assert.Empty(AnalysisCaseService.ParseGroups("[]")!);
        var round = AnalysisCaseService.ParseGroups(AnalysisCaseService.FormatGroups(new[] { "", "土体" }));
        Assert.Equal(new[] { "", "土体" }, round);
    }

    [Fact]
    public void Materialize_NullIsCatalog_UnknownNamesDropped()
    {
        var cat = new[] { "", "土体" };
        Assert.Equal(cat.ToHashSet(), AnalysisCaseService.Materialize(null, cat));
        Assert.Empty(AnalysisCaseService.Materialize("[]", cat));
        var kept = AnalysisCaseService.Materialize(AnalysisCaseService.FormatGroups(new[] { "土体", "不存在" }), cat);
        Assert.Equal(new[] { "土体" }, kept.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void Scope_NoActiveCase_OrMissingId_OrModeMismatch_DoesNotFilter()
    {
        var p = Rich();
        Assert.Null(AnalysisCaseService.Scope(p).Case);

        p.ActiveAnalysisCaseId = 99;
        Assert.Null(AnalysisCaseService.Scope(p).Case);

        Activate(p, Case(p, "static", "[]", "[]", "[]"));
        p.AnalysisMode = "srm";
        var mismatch = AnalysisCaseService.Scope(p);
        Assert.Null(mismatch.Case);
        Assert.Null(mismatch.Loads);
        Assert.Null(mismatch.MeshRegionIds);
    }

    [Fact]
    public void Scope_BlankAnalysisMode_MatchesStatic()
    {
        var p = Rich();
        p.AnalysisMode = "  ";
        Activate(p, Case(p, "static", AnalysisCaseService.FormatGroups(new[] { "土体" }), null, null));
        p.AnalysisMode = "";
        var scope = AnalysisCaseService.Scope(p);
        Assert.NotNull(scope.Case);
        Assert.Equal(new long[] { 1 }, scope.MeshRegionIds);
    }

    [Fact]
    public void Scope_CaseInsensitiveType_StillFilters()
    {
        var p = Rich();
        Activate(p, Case(p, "Static", AnalysisCaseService.FormatGroups(new[] { "土体" }), null, AnalysisCaseService.FormatGroups(new[] { "超载" })));
        p.AnalysisMode = "static";
        var scope = AnalysisCaseService.Scope(p);
        Assert.NotNull(scope.Case);
        Assert.Equal(new[] { "KEEP_LOAD_ZZ" }, scope.Loads!.Select(l => l.Name));
    }

    [Fact]
    public void Scope_NullGroupJson_MeansEveryGroup()
    {
        var p = Rich();
        Activate(p, Case(p, "static", null, null, null));
        var scope = AnalysisCaseService.Scope(p);
        Assert.NotNull(scope.Case);
        Assert.Null(scope.MeshRegionIds);
        Assert.Null(scope.StructMembers);
        Assert.Null(scope.Constraints);
        Assert.Null(scope.Loads);
        Assert.Null(scope.SeepageBcs);
    }

    [Fact]
    public void Scope_MeshSubset_KeepsDefaultFaces_AndMatchingStructs()
    {
        var p = Rich();
        Activate(p, Case(p, "static",
            AnalysisCaseService.FormatGroups(new[] { "" }),
            AnalysisCaseService.FormatGroups(AnalysisCaseService.BoundNames(p, "static")),
            AnalysisCaseService.FormatGroups(AnalysisCaseService.LoadNames(p))));
        var scope = AnalysisCaseService.Scope(p);
        Assert.Equal(new long[] { 2, 3 }, scope.MeshRegionIds);
        Assert.Equal(new[] { "未分组桩", "空组桩" }, scope.StructMembers!.Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Null(scope.Loads);
        Assert.Null(scope.Constraints);
    }

    [Fact]
    public void Scope_NamedMesh_IncludesTrimmedStructGroup_DropsDefault()
    {
        var p = Rich();
        Activate(p, Case(p, "static",
            AnalysisCaseService.FormatGroups(new[] { "土体" }),
            null, null));
        var scope = AnalysisCaseService.Scope(p);
        Assert.Equal(new long[] { 1 }, scope.MeshRegionIds);
        Assert.Equal(new[] { "支护", "桩在土体" }, scope.StructMembers!.Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Scope_EmptyMesh_YieldsNoRegionsOrMembers()
    {
        var p = Rich();
        Activate(p, Case(p, "srm", "[]", null, null));
        var scope = AnalysisCaseService.Scope(p);
        Assert.Empty(scope.MeshRegionIds!);
        Assert.Empty(scope.StructMembers!);
    }

    [Fact]
    public void Scope_BoundAndLoad_NormalizeBlankToDefault()
    {
        var p = Rich();
        Activate(p, Case(p, "eigen",
            null,
            AnalysisCaseService.FormatGroups(new[] { "底边" }),
            AnalysisCaseService.FormatGroups(new[] { LoadGroups.Default })));
        var scope = AnalysisCaseService.Scope(p);
        Assert.Equal(new[] { "底", "空格边" }, scope.Constraints!.Select(c => c.Name).OrderBy(n => n));
        Assert.Equal(new[] { "GRAV_ZZ" }, scope.Loads!.Select(l => l.Name));
        Assert.Null(scope.SeepageBcs);
    }

    [Fact]
    public void Scope_EmptyLoadAndBound_AreEmptyLists()
    {
        var p = Rich();
        Activate(p, Case(p, "static", null, "[]", "[]"));
        var scope = AnalysisCaseService.Scope(p);
        Assert.Empty(scope.Constraints!);
        Assert.Empty(scope.Loads!);
        Assert.Null(scope.MeshRegionIds);
    }

    [Fact]
    public void Scope_Seepage_FiltersHeadGroups_IgnoresMechanical()
    {
        var p = Rich();
        Activate(p, Case(p, "seepage",
            AnalysisCaseService.FormatGroups(new[] { "土体" }),
            AnalysisCaseService.FormatGroups(new[] { AnalysisCaseService.SeepageDefault() }),
            AnalysisCaseService.FormatGroups(new[] { "超载" })));
        var scope = AnalysisCaseService.Scope(p);
        Assert.Equal(new[] { "未分组水头" }, scope.SeepageBcs!.Select(s => s.Name));
        Assert.Null(scope.Constraints);
        Assert.Null(scope.Loads);
        Assert.Equal(new long[] { 1 }, scope.MeshRegionIds);
    }

    [Fact]
    public void Scope_SeepageAllBounds_DoesNotFilter()
    {
        var p = Rich();
        Activate(p, Case(p, "seepage", null,
            AnalysisCaseService.FormatGroups(AnalysisCaseService.BoundNames(p, "seepage")),
            null));
        Assert.Null(AnalysisCaseService.Scope(p).SeepageBcs);
    }

    [Theory]
    [InlineData("staged")]
    [InlineData("STAGED")]
    public void Scope_Staged_IgnoresStoredGroupLists(string type)
    {
        var p = Rich();
        var ac = Case(p, type, "[]", "[]", "[]");
        ac.StageSetId = 3;
        Activate(p, ac);
        p.AnalysisMode = "staged";
        var scope = AnalysisCaseService.Scope(p);
        Assert.Equal(ac.Id, scope.Case!.Id);
        Assert.Null(scope.Loads);
        Assert.Null(scope.Constraints);
        Assert.Null(scope.MeshRegionIds);
        Assert.Null(scope.SeepageBcs);
    }

    [Fact]
    public void Editor_New_IdNotesStageOrder_AndAllGroupsActive()
    {
        var p = Rich();
        p.AnalysisCases.Add(new AnalysisCaseModel { Id = 4, Name = "已有" });
        p.AnalysisCases.Add(new AnalysisCaseModel { Id = 2, Name = "更早" });
        var editor = new AnalysisCaseEditorViewModel(p, null);
        Assert.Equal(5, editor.Id);
        Assert.Equal(Loc.Get("AnalysisCase.DefaultName", 3), editor.TitleText);
        Assert.Equal(new[] { "static", "staged", "srm", "seepage", "eigen" }, editor.SolutionChoices.Select(c => c.Key));
        Assert.Equal("name", Assert.Single(editor.SortChoices).Key);
        Assert.Equal(new long[] { 3, 9 }, editor.StageSets.Select(s => s.Id));
        Assert.Equal(3L, editor.StageSetId);
        Assert.True(editor.CanPickGroups);
        Assert.Equal(new[] { "mesh", "bound", "load" }, editor.AllRoots.Select(n => n.Folder));
        Assert.Equal(editor.AllRoots.Select(n => n.Folder), editor.ActiveRoots.Select(n => n.Folder));
        Assert.All(editor.AllRoots, n => Assert.Equal("folder", n.Kind));
        Assert.All(editor.AllRoots.SelectMany(n => n.Children), n => Assert.Equal("item", n.Kind));
        var meshTitles = editor.AllRoots.First(n => n.Folder == "mesh").Children.Select(n => n.Title).ToList();
        Assert.Equal(meshTitles.OrderBy(t => t, StringComparer.CurrentCulture).ToList(), meshTitles);
    }

    [Fact]
    public void Editor_New_UsesSelectedStageSet_WhenSet()
    {
        var p = Rich();
        p.SelectedStageSetId = 9;
        var editor = new AnalysisCaseEditorViewModel(p, null);
        Assert.Equal(9L, editor.StageSetId);
    }

    [Fact]
    public void Editor_ExistingPartial_KeepsActivation_TrimsText()
    {
        var p = Rich();
        var existing = new AnalysisCaseModel
        {
            Id = 8,
            Name = "  已存  ",
            Notes = "  说明  ",
            SolutionType = "static",
            IndependentLoadGroups = true,
            MeshGroupsJson = AnalysisCaseService.FormatGroups(new[] { "土体", "不存在" }),
            BoundGroupsJson = AnalysisCaseService.FormatGroups(new[] { "底边" }),
            LoadGroupsJson = "[]"
        };
        var editor = new AnalysisCaseEditorViewModel(p, existing);
        Assert.Equal(8, editor.Id);
        Assert.Equal("  已存  ", editor.TitleText);
        Assert.Equal("  说明  ", editor.NotesText);
        Assert.True(editor.IndependentLoadGroups);
        Assert.Equal(new[] { "土体" }, editor.ActiveRoots.First(n => n.Folder == "mesh").Children.Select(n => n.Key));
        Assert.DoesNotContain(editor.ActiveRoots, n => n.Folder == "load");
        Assert.Contains(editor.AllRoots.First(n => n.Folder == "load").Children, n => n.Key == "超载");
        var model = editor.BuildModel();
        Assert.Equal("已存", model.Name);
        Assert.Equal("说明", model.Notes);
        Assert.Null(model.StageSetId);
        Assert.True(model.IndependentLoadGroups);
        Assert.Equal(new[] { "土体" }, AnalysisCaseService.ParseGroups(model.MeshGroupsJson));
    }

    [Fact]
    public void Editor_ExistingNullJson_ActivatesAll_BlankNotesBecomeNull()
    {
        var p = Rich();
        var editor = new AnalysisCaseEditorViewModel(p, new AnalysisCaseModel
        {
            Id = 1, Name = "全", SolutionType = "srm", Notes = "   "
        });
        Assert.Equal(new[] { "mesh", "bound", "load" }, editor.ActiveRoots.Select(n => n.Folder));
        Assert.Null(editor.BuildModel().Notes);
        Assert.Null(editor.BuildModel().StageSetId);
    }

    [Fact]
    public void Editor_ExistingStaged_EmptyTrees_KeepsItsStageSet()
    {
        var p = Rich();
        p.SelectedStageSetId = 9;
        var editor = new AnalysisCaseEditorViewModel(p, new AnalysisCaseModel
        {
            Id = 6, Name = "阶段甲", SolutionType = "staged", StageSetId = 3,
            MeshGroupsJson = "[]", LoadGroupsJson = "[]"
        });
        Assert.True(editor.IsStaged);
        Assert.False(editor.CanPickGroups);
        Assert.Empty(editor.AllRoots);
        Assert.Empty(editor.ActiveRoots);
        Assert.Equal(3L, editor.StageSetId);
        var model = editor.BuildModel();
        Assert.Null(model.MeshGroupsJson);
        Assert.Null(model.BoundGroupsJson);
        Assert.Null(model.LoadGroupsJson);
        Assert.Equal(3L, model.StageSetId);
    }

    [Fact]
    public void Editor_StagedWithoutSets_AllowsEmptyStage()
    {
        var editor = new AnalysisCaseEditorViewModel(new ProjectData(), null);
        editor.SolutionKey = "staged";
        Assert.Null(editor.StageSetId);
        Assert.True(editor.Validate());
        Assert.Null(editor.BuildModel().StageSetId);
        Assert.Equal("", editor.ErrorText);
    }

    [Fact]
    public void Editor_Validate_TitleAndMesh()
    {
        var editor = new AnalysisCaseEditorViewModel(Rich(), null);
        editor.TitleText = "  ";
        Assert.False(editor.Validate());
        Assert.Equal(Loc.Get("AnalysisCase.NeedTitle"), editor.ErrorText);

        editor.TitleText = " 甲 ";
        var mesh = editor.ActiveRoots.First(n => n.Folder == "mesh");
        editor.SelectedActive = mesh;
        editor.DeactivateCommand.Execute(null);
        Assert.False(editor.Validate());
        Assert.Equal(Loc.Get("AnalysisCase.NeedMesh"), editor.ErrorText);
        Assert.DoesNotContain(editor.ActiveRoots, n => n.Folder == "mesh");
        Assert.Contains(editor.AllRoots, n => n.Folder == "mesh");

        editor.SelectedAll = editor.AllRoots.First(n => n.Folder == "mesh").Children.First(n => n.Key == "土体");
        editor.ActivateCommand.Execute(null);
        Assert.True(editor.Validate());
        Assert.Equal("", editor.ErrorText);
        Assert.Equal(new[] { "土体" }, AnalysisCaseService.ParseGroups(editor.BuildModel().MeshGroupsJson));
    }

    [Fact]
    public void Editor_MoveFolder_AndNoSelection_IsStable()
    {
        var editor = new AnalysisCaseEditorViewModel(Rich(), null);
        var before = editor.ActiveRoots.First(n => n.Folder == "load").Children.Select(n => n.Key).OrderBy(k => k).ToList();
        editor.ActivateCommand.Execute(null);
        editor.DeactivateCommand.Execute(null);
        Assert.Equal(before, editor.ActiveRoots.First(n => n.Folder == "load").Children.Select(n => n.Key).OrderBy(k => k));

        editor.SelectedActive = editor.ActiveRoots.First(n => n.Folder == "load");
        editor.DeactivateCommand.Execute(null);
        Assert.DoesNotContain(editor.ActiveRoots, n => n.Folder == "load");

        editor.SelectedAll = editor.AllRoots.First(n => n.Folder == "load");
        editor.ActivateCommand.Execute(null);
        Assert.Equal(before, editor.ActiveRoots.First(n => n.Folder == "load").Children.Select(n => n.Key).OrderBy(k => k));
    }

    [Fact]
    public void Editor_StagedIgnoresMove_SwitchingTypeResetsGroups()
    {
        var editor = new AnalysisCaseEditorViewModel(Rich(), null);
        editor.SelectedActive = editor.ActiveRoots.First(n => n.Folder == "mesh");
        editor.DeactivateCommand.Execute(null);
        Assert.False(editor.Validate());

        editor.SolutionKey = "staged";
        editor.SelectedAll = new AnalysisSetNode { Kind = "item", Folder = "mesh", Key = "土体" };
        editor.ActivateCommand.Execute(null);
        Assert.Empty(editor.AllRoots);
        Assert.True(editor.Validate());

        editor.SolutionKey = "seepage";
        Assert.Equal(new[] { "mesh", "bound" }, editor.AllRoots.Select(n => n.Folder));
        Assert.Equal(editor.AllRoots.Select(FolderKeys), editor.ActiveRoots.Select(FolderKeys));
        Assert.Contains(AnalysisCaseService.SeepageDefault(), editor.AllRoots.First(n => n.Folder == "bound").Children.Select(n => n.Key));

        editor.SolutionKey = "srm";
        Assert.Contains(editor.ActiveRoots, n => n.Folder == "load");
        editor.SolutionKey = "eigen";
        Assert.Contains(editor.ActiveRoots, n => n.Folder == "load");
        Assert.True(editor.Validate());
    }

    static string FolderKeys(AnalysisSetNode n) => n.Folder + ":" + string.Join(",", n.Children.Select(c => c.Key).OrderBy(k => k));

    [Fact]
    public void Editor_SeepageBuild_OmitsLoadJson()
    {
        var editor = new AnalysisCaseEditorViewModel(Rich(), null);
        editor.SolutionKey = "seepage";
        editor.IndependentLoadGroups = true;
        var model = editor.BuildModel();
        Assert.Equal("seepage", model.SolutionType);
        Assert.Null(model.LoadGroupsJson);
        Assert.Null(model.StageSetId);
        Assert.NotNull(model.MeshGroupsJson);
        Assert.NotNull(model.BoundGroupsJson);
        Assert.True(model.IndependentLoadGroups);
    }

    [Fact]
    public void Script_FiltersLoadsConstraintsMesh_KeepsRegionList()
    {
        var dir = Tmp("gen");
        try
        {
            var p = new ProjectDbService().CreateNew(dir);
            p.AnalysisMode = "static";
            p.Regions.Add(new RegionModel { Id = 1, Name = "R土", MeshGroup = "土体" });
            p.Regions.Add(new RegionModel { Id = 2, Name = "R空" });
            p.Constraints.Add(new ConstraintModel { Id = 1, Name = "KEEP_BC", Type = "fixed", Group = "底边" });
            p.Constraints.Add(new ConstraintModel { Id = 2, Name = "DROP_BC", Type = "fixed", Group = "侧边" });
            p.Loads.Add(new LoadModel { Id = 1, Name = "KEEP_LOAD_ZZ", Type = "edge_pressure", Group = "超载" });
            p.Loads.Add(new LoadModel { Id = 2, Name = "DROP_LOAD_ZZ", Type = "edge_pressure", Group = "自重外" });
            p.StructTemplates.Add(new StructTemplate { Id = 1, Name = "梁", Type = "beam", E = 1, A = 0.01, I = 1e-4 });
            p.StructMembers.Add(new StructMember { Id = 1, Name = "KEEP_MEM", TemplateId = 1, Group = "土体", EdgesJson = "[]" });
            p.StructMembers.Add(new StructMember { Id = 2, Name = "DROP_MEM", TemplateId = 1, Group = "锚杆", EdgesJson = "[]" });
            Activate(p, new AnalysisCaseModel
            {
                Id = 1, Name = "静力", SolutionType = "static", IndependentLoadGroups = true,
                MeshGroupsJson = AnalysisCaseService.FormatGroups(new[] { "土体" }),
                BoundGroupsJson = AnalysisCaseService.FormatGroups(new[] { "底边" }),
                LoadGroupsJson = AnalysisCaseService.FormatGroups(new[] { "超载" })
            });
            var root = ParamsOf(p);
            Assert.Equal("static", root["analysis"]!.GetValue<string>());
            Assert.Equal(new[] { 1L }, root["mesh_region_ids"]!.AsArray().Select(n => n!.GetValue<long>()));
            Assert.Contains(root["regions"]!.AsArray(), n => n!["id"]!.GetValue<long>() == 2);
            Assert.Equal(new[] { "KEEP_LOAD_ZZ" }, Names(root["loads"]!));
            Assert.Equal(new[] { "KEEP_BC" }, Names(root["constraints"]!));
            Assert.Equal(new[] { "KEEP_MEM" }, Names(root["structs"]!));
            var ac = root["analysis_case"]!.AsObject();
            Assert.Equal(1, ac["id"]!.GetValue<long>());
            Assert.Equal("静力", ac["name"]!.GetValue<string>());
            Assert.True(ac["independent_load_groups"]!.GetValue<bool>());
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Script_MeshRegionFilter_WinsOverCase()
    {
        var dir = Tmp("batch");
        try
        {
            var p = new ProjectDbService().CreateNew(dir);
            p.Regions.Add(new RegionModel { Id = 1, Name = "A", MeshGroup = "甲" });
            p.Regions.Add(new RegionModel { Id = 2, Name = "B", MeshGroup = "乙" });
            p.MeshRegionFilter = new List<long> { 2 };
            Activate(p, Case(p, "static", AnalysisCaseService.FormatGroups(new[] { "甲" }), null, null));
            var ids = ParamsOf(p)["mesh_region_ids"]!.AsArray().Select(n => n!.GetValue<long>());
            Assert.Equal(new[] { 2L }, ids);
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Script_NoCase_AndModeMismatch_LeaveLoads()
    {
        var dir = Tmp("none");
        try
        {
            var p = new ProjectDbService().CreateNew(dir);
            p.Loads.Add(new LoadModel { Id = 1, Name = "KEEP_LOAD_ZZ", Type = "edge_pressure", Group = "超载" });
            p.Loads.Add(new LoadModel { Id = 2, Name = "DROP_LOAD_ZZ", Type = "edge_pressure", Group = "自重外" });
            var none = ParamsOf(p);
            Assert.Null(none["analysis_case"]);
            Assert.Contains(Names(none["loads"]!), n => n == "KEEP_LOAD_ZZ");
            Assert.Contains(Names(none["loads"]!), n => n == "DROP_LOAD_ZZ");

            p.AnalysisMode = "srm";
            Activate(p, Case(p, "static", null, null, AnalysisCaseService.FormatGroups(new[] { "超载" })));
            p.AnalysisMode = "srm";
            var mismatch = ParamsOf(p);
            Assert.Equal("srm", mismatch["analysis"]!.GetValue<string>());
            Assert.Null(mismatch["analysis_case"]);
            Assert.Contains(Names(mismatch["loads"]!), n => n == "DROP_LOAD_ZZ");
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Script_Staged_KeepsLoads_RecordsStageSet()
    {
        var dir = Tmp("st");
        try
        {
            var p = new ProjectDbService().CreateNew(dir);
            p.AnalysisMode = "staged";
            p.StageSets.Add(new StageSetModel { Id = 3, Name = "开挖组", Seq = 0 });
            p.Stages.Add(new StageModel { Id = 1, Name = "初始", Seq = 0, StageSetId = 3 });
            p.SelectedStageSetId = 3;
            p.Loads.Add(new LoadModel { Id = 1, Name = "KEEP_LOAD_ZZ", Type = "edge_pressure", Group = "超载" });
            p.Loads.Add(new LoadModel { Id = 2, Name = "DROP_LOAD_ZZ", Type = "edge_pressure", Group = "自重外" });
            Activate(p, new AnalysisCaseModel { Id = 4, Name = "阶段", SolutionType = "staged", StageSetId = 3, LoadGroupsJson = "[]" });
            var root = ParamsOf(p);
            Assert.Equal("staged", root["analysis"]!.GetValue<string>());
            Assert.Null(root["mesh_region_ids"]);
            Assert.Contains(Names(root["loads"]!), n => n == "DROP_LOAD_ZZ");
            Assert.Equal(3, root["analysis_case"]!["stage_set_id"]!.GetValue<long>());
            Assert.Equal("staged", root["analysis_case"]!["solution"]!.GetValue<string>());
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Script_Seepage_DropsInactiveHead()
    {
        var dir = Tmp("seep");
        try
        {
            var p = new ProjectDbService().CreateNew(dir);
            p.AnalysisMode = "seepage";
            p.SeepageBcs.Add(new SeepageBcModel { Id = 1, Name = "KEEP_HEAD", Kind = "nodal_head", Group = "上游水头", Value = 1 });
            p.SeepageBcs.Add(new SeepageBcModel { Id = 2, Name = "DROP_HEAD", Kind = "nodal_head", Group = "下游水头", Value = 0 });
            Activate(p, Case(p, "seepage", null, AnalysisCaseService.FormatGroups(new[] { "上游水头" }), null));
            var names = Names(ParamsOf(p)["seepage_bcs"]!);
            Assert.Equal(new[] { "KEEP_HEAD" }, names);
        }
        finally { TryDelete(dir); }
    }

    static string[] Names(JsonNode array) =>
        array.AsArray().Select(n => n!["name"]!.GetValue<string>()).OrderBy(n => n).ToArray();

    [Fact]
    public void Db_ManyCases_OrderOverwrite_BlankType_MissingActiveId()
    {
        var dir = Tmp("db");
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            Assert.Empty(p.AnalysisCases);
            Assert.Null(p.ActiveAnalysisCaseId);
            p.AnalysisCases.Add(new AnalysisCaseModel { Id = 3, Name = "后", SolutionType = "staged", StageSetId = 9, Notes = null });
            p.AnalysisCases.Add(new AnalysisCaseModel { Id = 1, Name = "先", SolutionType = "  ", IndependentLoadGroups = false, MeshGroupsJson = "[]" });
            p.ActiveAnalysisCaseId = 3;
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal(new long[] { 1, 3 }, q.AnalysisCases.Select(c => c.Id));
            Assert.Equal("static", q.AnalysisCases[0].SolutionType);
            Assert.Equal("[]", q.AnalysisCases[0].MeshGroupsJson);
            Assert.Null(q.AnalysisCases[1].Notes);
            Assert.Equal(9L, q.AnalysisCases[1].StageSetId);
            Assert.Equal(3L, q.ActiveAnalysisCaseId);

            q.AnalysisCases[1].Name = "改名";
            q.ActiveAnalysisCaseId = 1;
            db.Save(q);
            var q2 = db.Load(p.DbPath);
            Assert.Equal("改名", q2.AnalysisCases.Single(c => c.Id == 3).Name);
            Assert.Equal(1L, q2.ActiveAnalysisCaseId);

            q2.AnalysisCases.Clear();
            q2.ActiveAnalysisCaseId = 42;
            db.Save(q2);
            var q3 = db.Load(p.DbPath);
            Assert.Empty(q3.AnalysisCases);
            Assert.Null(q3.ActiveAnalysisCaseId);
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Undo_RestoresCases_MissingSnapFieldsBecomeEmpty()
    {
        var p = new ProjectData();
        var hist = new UndoService();
        var before = UndoService.Capture(p);
        p.AnalysisCases.Add(new AnalysisCaseModel { Id = 1, Name = "甲", SolutionType = "seepage", IndependentLoadGroups = true });
        p.ActiveAnalysisCaseId = 1;
        hist.CommitTransition(before, p);
        Assert.True(hist.Undo(p));
        Assert.Empty(p.AnalysisCases);
        Assert.Null(p.ActiveAnalysisCaseId);
        Assert.True(hist.Redo(p));
        Assert.Equal("甲", Assert.Single(p.AnalysisCases).Name);
        Assert.True(p.AnalysisCases[0].IndependentLoadGroups);
        Assert.Equal(1L, p.ActiveAnalysisCaseId);

        var node = JsonNode.Parse(UndoService.Capture(p))!.AsObject();
        node.Remove("AnalysisCases");
        node.Remove("ActiveAnalysisCaseId");
        p.AnalysisCases.Add(new AnalysisCaseModel { Id = 2, Name = "多余" });
        p.ActiveAnalysisCaseId = 2;
        UndoService.Restore(p, node.ToJsonString());
        Assert.Empty(p.AnalysisCases);
        Assert.Null(p.ActiveAnalysisCaseId);
    }

    [Fact]
    public void ViewModel_CommitEditDeleteUndo_AndTree()
    {
        var dir = Tmp("vm");
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.NewAnalysisCaseCommand.Execute(null);
            Assert.Null(vm.Project);

            vm.CreateRectGravityProject(dir);
            vm.CommitAnalysisCase(new AnalysisCaseModel { Id = 1, Name = "  " });
            Assert.Empty(vm.Project!.AnalysisCases);

            var setA = new StageSetModel { Id = 3, Name = "开挖组", Seq = 0, GroupType = StageSetGroupTypes.Stress };
            var setB = new StageSetModel { Id = 9, Name = "另一组", Seq = 1, GroupType = StageSetGroupTypes.Stress };
            vm.StageSets.Add(setA);
            vm.StageSets.Add(setB);

            AnalysisCaseEditorViewModel? seen = null;
            vm.AskAnalysisCase = ed => { seen = ed; return false; };
            vm.NewAnalysisCaseCommand.Execute(null);
            Assert.NotNull(seen);
            Assert.Empty(vm.Project.AnalysisCases);
            seen!.TitleText = "手写";
            seen.NotesText = " 备注 ";
            seen.IndependentLoadGroups = true;
            seen.ApplyAction!.Invoke();

            var live = Assert.Single(vm.Project.AnalysisCases);
            Assert.Equal("手写", live.Name);
            Assert.Equal("备注", live.Notes);
            Assert.True(live.IndependentLoadGroups);
            Assert.Equal(live.Id, vm.Project.ActiveAnalysisCaseId);
            Assert.Equal("static", vm.Project.AnalysisMode);
            Assert.False(vm.StagedAnalysis);
            Assert.Equal(SideTreeLayers.Analysis, vm.SideTreeTabIndex);

            var root = Assert.Single(vm.TreeRoots, r => r.Category == "acase");
            var node = Assert.Single(root.Children);
            Assert.Contains("手写", node.Title);
            Assert.Contains("静力", node.Title);
            Assert.False(MainViewModel.CanDeleteFromTree(root));
            Assert.True(MainViewModel.CanDeleteFromTree(node));
            Assert.DoesNotContain(vm.TreeRoots, r => r.Category == "case");

            vm.SideTreeTabIndex = SideTreeLayers.Model;
            Assert.DoesNotContain(vm.TreeRoots, r => r.Category == "acase");
            vm.SideTreeTabIndex = SideTreeLayers.Results;
            Assert.DoesNotContain(vm.TreeRoots, r => r.Category == "acase");
            vm.SideTreeTabIndex = SideTreeLayers.Analysis;

            seen = null;
            vm.EditAnalysisCaseCommand.Execute(node);
            Assert.Equal("手写", seen!.TitleText);
            Assert.Equal(live.Id, seen.Id);
            seen.TitleText = "改后";
            seen.SolutionKey = "staged";
            seen.StageSetId = 3;
            seen.ApplyAction!.Invoke();
            Assert.Single(vm.Project.AnalysisCases);
            Assert.Equal("改后", vm.Project.AnalysisCases[0].Name);
            Assert.Equal("staged", vm.Project.AnalysisMode);
            Assert.True(vm.StagedAnalysis);
            Assert.Equal(3L, vm.SelectedStageSetId);
            root = Assert.Single(vm.TreeRoots, r => r.Category == "acase");
            Assert.Contains("开挖组", Assert.Single(root.Children).Title);

            vm.SelectedStageSetId = 9;
            typeof(MainViewModel).GetMethod("ApplyEdits", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(vm, null);
            Assert.Equal(9L, vm.Project.AnalysisCases[0].StageSetId);

            vm.EditAnalysisCaseCommand.Execute(vm.Project.AnalysisCases[0]);
            seen!.SolutionKey = "static";
            seen.ApplyAction!.Invoke();
            vm.SelectedStageSetId = 3;
            typeof(MainViewModel).GetMethod("ApplyEdits", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(vm, null);
            Assert.Null(vm.Project.AnalysisCases[0].StageSetId);
            Assert.Equal("static", vm.Project.AnalysisMode);

            root = Assert.Single(vm.TreeRoots, r => r.Category == "acase");
            node = Assert.Single(root.Children);
            vm.AskConfirmDelete = _ => false;
            vm.DeleteFromTreeCommand.Execute(node);
            Assert.Single(vm.Project.AnalysisCases);
            vm.AskConfirmDelete = _ => true;
            vm.DeleteFromTreeCommand.Execute(Assert.Single(vm.TreeRoots.Single(r => r.Category == "acase").Children));
            Assert.Empty(vm.Project.AnalysisCases);
            Assert.Null(vm.Project.ActiveAnalysisCaseId);

            Assert.True(vm.Drawing.CanUndo);
            vm.Drawing.Undo();
            Assert.Equal("改后", vm.Project.AnalysisCases[^1].Name);
            Assert.True(vm.Drawing.CanRedo);
            vm.Drawing.Redo();
            Assert.Empty(vm.Project.AnalysisCases);

            new ProjectDbService().Save(vm.Project);
            var loaded = new ProjectDbService().Load(vm.Project.DbPath);
            Assert.Empty(loaded.AnalysisCases);
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void ViewModel_CommitSeepageAndSrmAndEigen_SetsMode()
    {
        var dir = Tmp("mode");
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            Commit(vm, "seepage", "渗流甲");
            Assert.True(vm.SeepageAnalysis);
            Assert.Equal("seepage", vm.Project!.AnalysisMode);
            Commit(vm, "srm", "稳定甲");
            Assert.True(vm.SrmAnalysis);
            Assert.False(vm.SeepageAnalysis);
            Commit(vm, "eigen", "模态甲");
            Assert.True(vm.EigenAnalysis);
            Assert.Equal(3, vm.Project.AnalysisCases.Count);
            Assert.Equal("模态甲", vm.Project.AnalysisCases.Single(c => c.Id == vm.Project.ActiveAnalysisCaseId).Name);
            var titles = vm.TreeRoots.Single(r => r.Category == "acase").Children.Select(n => n.Title).ToList();
            Assert.Equal(3, titles.Count);
            Assert.Contains(titles, t => t.Contains("渗流甲"));
            Assert.Contains(titles, t => t.Contains("稳定甲"));
            Assert.Contains(titles, t => t.Contains("模态甲"));
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Commit_PushesInitSrmEigen_BlankFallsBackToProject()
    {
        var dir = Tmp("push");
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.Project!.InitMethod = "k0";
            vm.StageInitMethod = "none";
            vm.CommitAnalysisCase(new AnalysisCaseModel
            {
                Id = 1,
                Name = "甲",
                SolutionType = "static",
                InitMethod = "gravity",
                SrmInitialFactor = 0.4,
                SrmFactorIncrement = 0.2,
                SrmResolution = 0.05,
                SrmMaxFactor = 2.5,
                EigenNumModes = 6,
                EigenMassModel = "lumped"
            });
            Assert.Equal("gravity", vm.StageInitMethod);
            Assert.Equal("gravity", vm.Project.InitMethod);
            Assert.Equal(0.4, vm.Project.SrmInitialFactor, 6);
            Assert.Equal(0.2, vm.Project.SrmFactorIncrement, 6);
            Assert.Equal(0.05, vm.Project.SrmResolution, 6);
            Assert.Equal(2.5, vm.Project.SrmMaxFactor, 6);
            Assert.Equal(6, vm.Project.EigenNumModes);
            Assert.Equal("lumped", vm.Project.EigenMassModel);
            Assert.Equal("6", vm.EigenNumModes);
            Assert.Equal("lumped", vm.EigenMassModel);

            vm.StageInitMethod = "none";
            vm.CommitAnalysisCase(new AnalysisCaseModel
            {
                Id = 2,
                Name = "乙",
                SolutionType = "static",
                InitMethod = null
            });
            Assert.Equal("gravity", vm.StageInitMethod);
            Assert.Equal("gravity", vm.Project.InitMethod);
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Apply_BlankInit_DoesNotCarryPreviousCase()
    {
        var dir = Tmp("carry");
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.Project!.InitMethod = "k0";
            vm.StageInitMethod = "k0";
            vm.Project.SrmInitialFactor = 1;
            vm.Project.EigenNumModes = 5;
            vm.Project.EigenMassModel = "consistent";
            var baseline = vm.CaptureCaseNumericsBaseline();
            vm.ApplyAnalysisCase(new AnalysisCaseModel
            {
                Id = 1,
                Name = "A",
                SolutionType = "static",
                InitMethod = "gravity",
                SrmInitialFactor = 0.5,
                EigenNumModes = 8,
                EigenMassModel = "lumped"
            }, baseline);
            Assert.Equal("gravity", vm.StageInitMethod);
            Assert.Equal("gravity", vm.Project.InitMethod);
            Assert.Equal(0.5, vm.Project.SrmInitialFactor, 6);
            Assert.Equal(8, vm.Project.EigenNumModes);

            vm.ApplyAnalysisCase(new AnalysisCaseModel
            {
                Id = 2,
                Name = "B",
                SolutionType = "static"
            }, baseline);
            Assert.Equal("k0", vm.StageInitMethod);
            Assert.Equal("k0", vm.Project.InitMethod);
            Assert.Equal(1, vm.Project.SrmInitialFactor, 6);
            Assert.Equal(5, vm.Project.EigenNumModes);
            Assert.Equal("consistent", vm.Project.EigenMassModel);
            Assert.Equal("consistent", vm.EigenMassModel);
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void SolveChecked_ClearsSolveAllCases_BeforeLoop()
    {
        var src = File.ReadAllText(RepoFile("src", "Geo2D.App", "ViewModels", "ToolViewModels.cs"));
        var i = src.IndexOf("private async Task SolveCheckedAsync()", StringComparison.Ordinal);
        var loop = src.IndexOf("foreach (var id in ids)", i, StringComparison.Ordinal);
        Assert.True(i > 0 && loop > i);
        var slice = src[i..loop];
        Assert.Contains("SolveAllCases = false", slice);
        Assert.Contains("CaptureCaseNumericsBaseline()", slice);
    }

    static void Commit(MainViewModel vm, string type, string name)
    {
        var editor = new AnalysisCaseEditorViewModel(vm.Project!, null);
        editor.TitleText = name;
        editor.SolutionKey = type;
        vm.CommitAnalysisCase(editor.BuildModel());
    }

    [Fact]
    public void Ui_EntryPoints_Exist()
    {
        var main = File.ReadAllText(RepoFile("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        Assert.Contains("NewAnalysisCaseCommand", main);
        Assert.Contains("AnalysisCase.NewMenu", main);
        Assert.Contains("Rib.AnalysisCase", main);
        var dlg = File.ReadAllText(RepoFile("src", "Geo2D.App", "Views", "AnalysisCaseWindow.xaml"));
        Assert.Contains("AnalysisCase.All", dlg);
        Assert.Contains("AnalysisCase.Active", dlg);
        Assert.Contains("StageSet.Select", dlg);
        Assert.Contains("IsStaged", dlg);
        Assert.Contains("ActivateCommand", dlg);
        Assert.Contains("DeactivateCommand", dlg);
        Assert.Contains("AnalysisCase.Independent", dlg);
        var zh = File.ReadAllText(RepoFile("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        var en = File.ReadAllText(RepoFile("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"));
        foreach (var key in new[]
        {
            "AnalysisCase.New", "AnalysisCase.Edit", "AnalysisCase.Title", "AnalysisCase.Mesh.Default",
            "AnalysisCase.NeedTitle", "AnalysisCase.NeedMesh", "AnalysisCase.Confirm", "AnalysisCase.Apply",
            "Tree.AnalysisCases", "Rib.AnalysisCase.Tip"
        })
        {
            Assert.Contains($"x:Key=\"{key}\"", zh);
            Assert.Contains($"x:Key=\"{key}\"", en);
        }
    }

    static void TryDelete(string dir) { try { Directory.Delete(dir, true); } catch { } }
}
