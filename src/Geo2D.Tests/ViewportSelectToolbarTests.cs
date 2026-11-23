using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>视口顶栏：选择过滤 / 交叉选 / 全选 / 测量 / 节点单元编号与搜索高亮。</summary>
public class ViewportSelectToolbarTests
{
    private static (DrawingController C, ProjectData P) Ctl()
    {
        var p = new ProjectData();
        var c = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        return (c, p);
    }

    private static void AddRect(LineEditService s, ProjectData p, double x0, double y0, double x1, double y1)
    {
        foreach (var c in Geom.Rect(new V2(x0, y0), new V2(x1, y1)))
            s.AddCurve(p, c);
    }

    [Fact]
    public void CrossingSelect_Toggle_OverridesWindowVsCrossing()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        s.AddCurve(p, new Curve(new(0, 0), new(10, 0))); // 横跨
        c.Tool = DrawTool.Select;

        c.CrossingSelect = false;
        c.LeftDown(new(-1, -1)); c.LeftUp(new(5, 1)); // 只盖住一半 → 窗选不中
        Assert.Empty(c.Selection);

        c.CrossingSelect = true;
        c.LeftDown(new(-1, -1)); c.LeftUp(new(5, 1)); // 交叉即中
        Assert.Single(c.Selection);
    }

    [Fact]
    public void SelectionFilter_LineOnly_IgnoresFacePick()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 4, 4);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);
        Assert.NotEmpty(p.Regions);

        c.Tool = DrawTool.Select;
        c.SelectionFilter = SelectionFilterKind.Line;
        c.LeftDown(new(2, 2)); c.LeftUp(new(2, 2)); // 面内点击
        Assert.Empty(c.SelectedRegions);
        // 点在边上
        c.LeftDown(new(0, 2)); c.LeftUp(new(0, 2));
        Assert.NotEmpty(c.Selection);
    }

    [Fact]
    public void SelectionFilter_FaceOnly_BoxSelectsRegion()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 4, 4);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);

        c.Tool = DrawTool.Select;
        c.SelectionFilter = SelectionFilterKind.Face;
        c.CrossingSelect = true;
        c.LeftDown(new(-1, -1)); c.LeftUp(new(2, 2));
        Assert.Empty(c.Selection);
        Assert.NotEmpty(c.SelectedRegions);
    }

    [Fact]
    public void SelectionFilter_Point_BoxAndPick()
    {
        var (c, p) = Ctl();
        c.Service.AddCurve(p, new Curve(new(0, 0), new(5, 0)));
        Assert.Equal(2, p.Points.Count);

        c.Tool = DrawTool.Select;
        c.SelectionFilter = SelectionFilterKind.Point;
        c.LeftDown(new(-1, -1)); c.LeftUp(new(1, 1));
        Assert.Empty(c.Selection);
        Assert.Contains(p.Points[0].Id, c.SelectedPoints);

        c.ClearSelection();
        Assert.Empty(c.SelectedPoints);
        c.LeftDown(new(5.01, 0.01)); c.LeftUp(new(5.01, 0.01));
        Assert.Contains(p.Points.First(q => q.X > 4).Id, c.SelectedPoints);
    }

    [Fact]
    public void SelectAll_And_Clear_RespectFilter()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 2, 2);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);

        c.SelectionFilter = SelectionFilterKind.All;
        c.SelectAll();
        Assert.Equal(p.Edges.Count, c.Selection.Count);
        Assert.Equal(p.Regions.Count, c.SelectedRegions.Count);
        Assert.Equal(p.Points.Count, c.SelectedPoints.Count);

        c.ClearSelection();
        Assert.Empty(c.Selection);
        Assert.Empty(c.SelectedRegions);
        Assert.Empty(c.SelectedPoints);

        c.SelectionFilter = SelectionFilterKind.Line;
        c.SelectAll();
        Assert.Equal(p.Edges.Count, c.Selection.Count);
        Assert.Empty(c.SelectedRegions);
    }

    [Fact]
    public void Measure_TwoClicks_ReportsDistance()
    {
        var (c, _) = Ctl();
        c.SnapEnabled = false;
        c.Tool = DrawTool.Measure;
        c.LeftDown(new(0, 0));
        c.LeftDown(new(3, 4));
        Assert.Contains("5", c.LastMessage); // 3-4-5
        Assert.NotNull(c.Overlay.MeasureText);
        Assert.NotNull(c.Overlay.MeasureLabelAt);
    }


    [Fact]
    public void Overlay_DragShowsSelectionBox_CrossingDecor()
    {
        var (c, p) = Ctl();
        c.Service.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        c.Tool = DrawTool.Select;

        c.CrossingSelect = true;
        c.LeftDown(new(-1, -1));
        c.MouseMove(new(3, 3));
        Assert.NotNull(c.Overlay.BoxA);
        Assert.NotNull(c.Overlay.BoxB);
        Assert.True(c.Overlay.Crossing);
        Assert.Equal(2, c.Overlay.BoxDecor.Count); // 两条对角线

        c.CrossingSelect = false;
        c.LeftDown(new(-1, -1));
        c.MouseMove(new(3, 3));
        Assert.NotNull(c.Overlay.BoxA);
        Assert.False(c.Overlay.Crossing);
        Assert.Empty(c.Overlay.BoxDecor);
    }

    [Fact]
    public void Overlay_HighlightsSelectedLinePointFace()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 4, 4);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);
        Assert.NotEmpty(p.Regions);

        c.Tool = DrawTool.Select;
        c.SelectionFilter = SelectionFilterKind.All;

        // 点选线
        c.LeftDown(new(0, 2)); c.LeftUp(new(0, 2));
        Assert.NotEmpty(c.Selection);
        Assert.NotEmpty(c.Overlay.Selected);

        // 框选点
        c.ClearSelection();
        c.SelectionFilter = SelectionFilterKind.Point;
        c.LeftDown(new(-0.5, -0.5)); c.LeftUp(new(0.5, 0.5));
        Assert.NotEmpty(c.SelectedPoints);
        Assert.NotEmpty(c.Overlay.SelectedPoints);

        // 框选面 → 填充 + 边框高亮
        c.ClearSelection();
        c.SelectionFilter = SelectionFilterKind.Face;
        c.CrossingSelect = true;
        c.LeftDown(new(-1, -1)); c.LeftUp(new(2, 2));
        Assert.NotEmpty(c.SelectedRegions);
        Assert.NotEmpty(c.Overlay.Selected);      // 环边框
        Assert.NotEmpty(c.Overlay.SelectedFills); // 半透明填充三角
        Assert.True(c.Overlay.SelectedFills.All(t => t.Length == 3));
    }

    [Fact]
    public void Overlay_CrossingFlag_FollowsToolbar()
    {
        var (c, p) = Ctl();
        c.Service.AddCurve(p, new Curve(new(0, 0), new(1, 0)));
        c.Tool = DrawTool.Select;
        c.CrossingSelect = true;
        c.LeftDown(new(0, 0));
        c.MouseMove(new(2, 2));
        Assert.True(c.Overlay.Crossing);
        c.CrossingSelect = false;
        c.LeftDown(new(0, 0));
        c.MouseMove(new(2, 2));
        Assert.False(c.Overlay.Crossing);
    }

    [Fact]
    public void SceneBuilder_NodeElemNumbers_AndHighlight()
    {
        var mesh = new MeshGeometryData();
        mesh.Nodes[10] = (0, 0, 0);
        mesh.Nodes[11] = (1, 0, 0);
        mesh.Nodes[12] = (0, 1, 0);
        mesh.Elements.Add((10, 11, 12, null));
        mesh.Edges.Add((10, 11));
        mesh.Edges.Add((11, 12));
        mesh.Edges.Add((12, 10));

        var vis = new ViewportVisibility { ShowNodeNumbers = true, ShowElementNumbers = true };
        var sc = new SceneBuilder().Build(new ProjectData(), mesh, null, vis);
        Assert.Contains(sc.Labels, l => l.Text == "10");
        Assert.Contains(sc.Labels, l => l.Text == "1"); // 单元 1-based

        vis.ShowNodeNumbers = false;
        vis.ShowElementNumbers = false;
        vis.HighlightNodeId = 11;
        vis.HighlightElementIndex = 0;
        sc = new SceneBuilder().Build(new ProjectData(), mesh, null, vis);
        Assert.Contains(sc.Labels, l => l.Text == "N11");
        Assert.Contains(sc.Labels, l => l.Text == "E1");
        Assert.NotEmpty(sc.LineGroups);
    }

    [Fact]
    public void MainWindow_Xaml_ViewportToolbarIcons_MatchFunctions()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var xaml = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml"));

        // Bindings + ToolTips must remain
        Assert.Contains("CrossingSelect", xaml);
        Assert.Contains("Sel.Crossing.Tip", xaml);
        Assert.Contains("SelectAllCommand", xaml);
        Assert.Contains("Sel.All.Tip", xaml);
        Assert.Contains("ClearSelectionCommand", xaml);
        Assert.Contains("Sel.Clear.Tip", xaml);
        Assert.Contains("CommandParameter=\"Measure\"", xaml);
        Assert.Contains("Sel.Measure.Tip", xaml);
        Assert.Contains("ShowGrid", xaml);
        Assert.Contains("Sel.Grid.Tip", xaml);
        Assert.Contains("ShowOrigin", xaml);
        Assert.Contains("Sel.Origin.Tip", xaml);
        Assert.Contains("ShowNodeNumbers", xaml);
        Assert.Contains("Sel.NodeNum.Tip", xaml);
        Assert.Contains("ShowElementNumbers", xaml);
        Assert.Contains("Sel.ElemNum.Tip", xaml);
        Assert.Contains("MeshSearchOpen", xaml);
        Assert.Contains("Sel.Search.Tip", xaml);

        // Function-matching Path sketches for CAD-specific toggles
        Assert.Contains("StrokeDashArray=\"2 1.2\"", xaml); // crossing dashed frame
        Assert.Contains("Data=\"M2,3.5 V12.5 M14,3.5 V12.5 M2,8 H14\"", xaml); // measure dimension
        Assert.Contains("M1.5,1.5 H14.5 V14.5 H1.5 Z M1.5,5.8 H14.5", xaml); // grid
        Assert.Contains("M1.5,12 H14 M14,12 L11.2,10.2 M14,12 L11.2,13.8", xaml); // origin X arrow
        Assert.Contains("M4,14.5 V2 M4,2 L2.2,4.8 M4,2 L5.8,4.8", xaml); // origin Y arrow
        Assert.Contains("Text=\"N#\"", xaml);
        Assert.Contains("Text=\"E#\"", xaml);

        // Keep correct Segoe glyphs where they already match the function
        Assert.Contains("&#xE8B3;", xaml); // SelectAll
        Assert.Contains("&#xE894;", xaml); // ClearSelection
        Assert.Contains("&#xE721;", xaml); // Find
        Assert.Contains("&#xE72A;", xaml); // Go

        // Must not reuse misleading placeholders
        Assert.DoesNotContain("&#xE8B5;", xaml); // Switch — was crossing
        Assert.DoesNotContain("&#xE924;", xaml); // Calculator — was measure
        Assert.DoesNotContain("&#xE80A;", xaml); // ViewAll — was grid
        Assert.DoesNotContain("&#xE7B3;", xaml); // MapPin — was origin
        Assert.DoesNotContain("&#xE179;", xaml); // List — was node#
        Assert.DoesNotContain("&#xE15A;", xaml); // Font — was elem#
    }

    [Fact]
    public void Assign1D_MapsKind_OntoExistingTemplates()
    {
        var (c, p) = Ctl();
        var id = c.Service.AddCurve(p, new Curve(new(0, 0), new(4, 0)));
        c.Selection.Add(id);
        Assert.True(c.Assign1D("truss", "T", null, 0.01, 0, 0, 1, 200e9));
        var truss = Assert.Single(p.StructTemplates);
        Assert.Equal("strut", truss.Type);
        Assert.Equal("truss", truss.Element);
        Assert.Equal(0.01, truss.A);
        Assert.Equal("T", truss.Name);
        var member = Assert.Single(p.StructMembers);
        Assert.Contains(id.ToString(), member.EdgesJson);
        Assert.Equal("[]", member.BondEdgesJson);
        Assert.Empty(c.Selection);

        c.Selection.Add(id);
        Assert.True(c.Assign1D("embtruss", "", null, 0.002, 0, 0, 1.5, 195e9));
        var emb = p.StructTemplates.Last();
        Assert.Equal("anchor", emb.Type);
        Assert.Equal(0, emb.FreeLength);
        Assert.Equal(1.5, emb.Spacing);
        Assert.Contains(id.ToString(), p.StructMembers.Last().BondEdgesJson);

        c.Selection.Add(id);
        Assert.True(c.Assign1D("beam", "B", null, 0.02, 1e-4, 0, 1, 30e9));
        var beam = p.StructTemplates.Last();
        Assert.Equal("beam", beam.Type);
        Assert.Equal(1e-4, beam.I);
        Assert.True(StructService.Equivalent(p, beam).Shared);

        c.Selection.Add(id);
        Assert.True(c.Assign1D("embbeam", "EB", null, 0.02, 2e-4, 0, 1, 30e9));
        Assert.Equal("beam", p.StructTemplates.Last().Type);
        Assert.True(StructService.Equivalent(p, p.StructTemplates.Last()).Shared);

        c.Selection.Add(id);
        Assert.True(c.Assign1D("pile", "P", null, 0, 0, 0.8, 1.2, 30e9));
        var pile = p.StructTemplates.Last();
        Assert.Equal("pile", pile.Type);
        Assert.Equal(0.8, pile.D);
        var eq = StructService.Equivalent(p, pile);
        Assert.Equal(Math.PI * 0.64 / 4 / 1.2, eq.A, 6);

        c.Selection.Clear();
        Assert.False(c.Assign1D("truss", "X", null, 0.01, 0, 0, 1, 200e9));
        Assert.DoesNotContain(p.StructTemplates, t => t.Name == "X");
    
    }

    private static MeshGeometryData TinyMesh()
    {
        var m = new MeshGeometryData();
        m.Nodes[1] = (0, 0, 0);
        m.Nodes[2] = (4, 0, 0);
        m.Nodes[3] = (4, 4, 0);
        m.Nodes[4] = (0, 4, 0);
        m.Elements.Add((1, 2, 3, 4));
        m.ElementEntities.Add(1);
        return m;
    }

    [Fact]
    public void SelectionFilter_Node_Pick_And_Box_Is_MeshNode()
    {
        var (c, p) = Ctl();
        var mesh = TinyMesh();
        c.MeshProvider = () => mesh;
        c.Tool = DrawTool.Select;
        c.SelectionFilter = SelectionFilterKind.Box;
        c.LeftDown(new(0.05, 0.05)); c.LeftUp(new(0.05, 0.05));
        Assert.Contains(1, c.SelectedMeshNodes);
        Assert.Empty(c.SelectedPoints);
        Assert.Empty(c.Selection);
        c.ClearSelectionCommand.Execute(null);
        c.CrossingSelect = true;
        c.LeftDown(new(-1, -1)); c.LeftUp(new(5, 5));
        Assert.Equal(4, c.SelectedMeshNodes.Count);
        Assert.NotNull(c.LastSelectBox);
    }

    [Fact]
    public void SelectionFilter_Mesh_Pick_Element()
    {
        var (c, p) = Ctl();
        c.MeshProvider = () => TinyMesh();
        c.Tool = DrawTool.Select;
        c.SelectionFilter = SelectionFilterKind.Mesh;
        c.LeftDown(new(2, 2)); c.LeftUp(new(2, 2));
        Assert.Single(c.SelectedElements);
        Assert.Contains(0, c.SelectedElements);
        Assert.Empty(c.SelectedRegions);
        Assert.Empty(c.Selection);
    }

    [Fact]
    public void SelectionFilter_MeshGroup_Pick_By_Face()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 4, 4);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);
        Assert.NotEmpty(p.Regions);
        p.Regions[0].MeshGroup = "soil";
        c.Tool = DrawTool.Select;
        c.SelectionFilter = SelectionFilterKind.MeshGroup;
        c.LeftDown(new(2, 2)); c.LeftUp(new(2, 2));
        Assert.Contains("soil", c.SelectedMeshGroups);
        Assert.Contains(p.Regions[0].Id, c.SelectedRegions);
        Assert.Empty(c.Selection);
    }

    [Fact]
    public void SelectionFilterChoices_Order_Has_Mesh_MeshGroup_Node()
    {
        var (c, _) = Ctl();
        var list = c.SelectionFilterChoices.ToList();
        Assert.Contains(SelectionFilterKind.Mesh, list);
        Assert.Contains(SelectionFilterKind.MeshGroup, list);
        Assert.Contains(SelectionFilterKind.Box, list);
        Assert.True(list.IndexOf(SelectionFilterKind.Face) < list.IndexOf(SelectionFilterKind.Mesh));
        Assert.True(list.IndexOf(SelectionFilterKind.Mesh) < list.IndexOf(SelectionFilterKind.MeshGroup));
        Assert.True(list.IndexOf(SelectionFilterKind.MeshGroup) < list.IndexOf(SelectionFilterKind.Box));
    }

}
