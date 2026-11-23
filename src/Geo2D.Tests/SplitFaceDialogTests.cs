using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>MIDAS「用线分割面」对话框：选面→选切割线、适用/确认、区域过滤。</summary>
public class SplitFaceDialogTests
{
    private static MainViewModel ReadyVm()
    {
        var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
        return vm;
    }

    /// <summary>矩形面 + 水平切割线（尚未执行分割）。</summary>
    private static (MainViewModel vm, long regionId, long cutId) RectWithCut()
    {
        var vm = ReadyVm();
        var p = vm.Project!;
        var lines = vm.Drawing.Service;
        lines.AddCurves(p, Geom.Rect(new(0, 0), new(20, 10)));
        // 走 Drawing 生成面，Notify 会同步 VM.Regions，避免 Commit→SyncBack 用空列表覆盖
        foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
        vm.Drawing.FacesFromSelection();
        Assert.Single(p.Regions);
        Assert.Single(vm.Regions);
        vm.Drawing.Selection.Clear();
        var cut = lines.AddCurve(p, new Curve(new(0, 5), new(20, 5)));
        return (vm, p.Regions[0].Id, cut);
    }

    [Fact]
    public void OpenSplitFaceWindow_ShowsDialog()
    {
        var vm = ReadyVm();
        string? shown = null;
        vm.ShowWindow = n => shown = n;
        vm.OpenSplitFaceWindowCommand.Execute(null);
        Assert.Equal("split-face", shown);
        Assert.Equal(Loc.Get("SplitFace.Dlg.Title"), vm.SplitFaceTool.WindowTitle);
    }

    [Fact]
    public void SelectFacesThenLines_PreservesBothAcrossFilterSwitch()
    {
        var (vm, rid, cut) = RectWithCut();
        var sf = vm.SplitFaceTool;
        sf.BeginInteractive();

        sf.SelectFacesCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Face, vm.Drawing.SelectionFilter);
        vm.Drawing.SelectedRegions.Add(rid);
        sf.RefreshSelection();
        Assert.Equal(1, sf.SelectedFaceCount);

        sf.SelectLinesCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
        // 切到线过滤器会清 SelectedRegions，但 VM 快照保留面
        Assert.Equal(1, sf.SelectedFaceCount);
        vm.Drawing.Selection.Add(cut);
        sf.RefreshSelection();
        Assert.Equal(1, sf.SelectedLineCount);
        Assert.Equal(1, sf.SelectedFaceCount);
    }

    [Fact]
    public void Apply_SplitsFace_KeepsDialog()
    {
        var (vm, rid, cut) = RectWithCut();
        var sf = vm.SplitFaceTool;
        sf.BeginInteractive();
        vm.Drawing.SelectedRegions.Add(rid);
        vm.Drawing.Selection.Add(cut);
        sf.RefreshSelection();

        bool closed = false;
        sf.RequestClose = () => closed = true;
        sf.ApplyCommand.Execute(null);

        Assert.False(closed);
        Assert.Equal(2, vm.Project!.Regions.Count);
        Assert.Contains("分割", sf.Message);
    }

    [Fact]
    public void Confirm_SplitsAndCloses()
    {
        var (vm, _, cut) = RectWithCut();
        var sf = vm.SplitFaceTool;
        sf.BeginInteractive();
        vm.Drawing.Selection.Add(cut); // 可不选面：切所有穿过的面
        sf.RefreshSelection();

        bool closed = false;
        sf.RequestClose = () => closed = true;
        sf.ConfirmCommand.Execute(null);

        Assert.True(closed);
        Assert.Equal(2, vm.Project!.Regions.Count);
    }

    [Fact]
    public void Apply_WithoutLines_ShowsNeedSplit()
    {
        var (vm, rid, _) = RectWithCut();
        var sf = vm.SplitFaceTool;
        sf.BeginInteractive();
        vm.Drawing.SelectedRegions.Add(rid);
        sf.RefreshSelection();
        sf.ApplyCommand.Execute(null);
        Assert.Equal(Loc.Get("Draw.NeedSplit"), sf.Message);
        Assert.Single(vm.Project!.Regions);
    }

    [Fact]
    public void RegionFilter_OnlySplitsSelectedFace()
    {
        var p = new ProjectData();
        var lines = new LineEditService();
        var face = new FaceService(lines);
        // 左右两个相邻矩形
        lines.AddCurves(p, Geom.Rect(new(0, 0), new(10, 10)));
        lines.AddCurves(p, Geom.Rect(new(10, 0), new(20, 10)));
        face.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        Assert.Equal(2, p.Regions.Count);
        var leftId = MeshControlService.RegionAt(p, new V2(5, 5));
        var rightId = MeshControlService.RegionAt(p, new V2(15, 5));
        Assert.NotNull(leftId);
        Assert.NotNull(rightId);
        Assert.NotEqual(leftId, rightId);
        // 一条横贯两面的切割线
        var cut = lines.AddCurve(p, new Curve(new(0, 5), new(20, 5)));

        var r = face.SplitFacesByLines(p, new[] { cut }, new[] { leftId!.Value });
        Assert.Equal(1, r.SplitRegions);
        Assert.Equal(2, r.NewFaces);
        Assert.Equal(3, p.Regions.Count); // 左切成 2 + 右 1
        Assert.NotNull(MeshControlService.RegionAt(p, new V2(15, 7))); // 右面仍在
        Assert.NotNull(MeshControlService.RegionAt(p, new V2(5, 2)));  // 左下
        Assert.NotNull(MeshControlService.RegionAt(p, new V2(5, 8)));  // 左上
    }

    [Fact]
    public void Cancel_ClosesWithoutSplit()
    {
        var (vm, _, cut) = RectWithCut();
        var sf = vm.SplitFaceTool;
        sf.BeginInteractive();
        vm.Drawing.Selection.Add(cut);
        sf.RefreshSelection();
        bool closed = false;
        sf.RequestClose = () => closed = true;
        sf.CancelCommand.Execute(null);
        Assert.True(closed);
        Assert.Single(vm.Project!.Regions);
    }
}