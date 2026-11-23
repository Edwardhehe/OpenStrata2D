using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Media.Media3D;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 回归：施工阶段视口过滤粘滞时，勾选 1D「显示截面」不画带宽（中心线仍在）。
/// </summary>
public class SectionStageFilterTests
{
    static ProjectData BeamProj()
    {
        var p = new ProjectData();
        p.Meta.Add(new MetaEntry { Key = "units", Value = "SI" });
        p.Sections.Add(new StructSection { Id = 1, Type = SectionLibrary.Circle, D = 1.0 });
        p.StructTemplates.Add(new StructTemplate { Id = 10, Type = "pile", Name = "pile1m", SectionId = 1, D = 1.0 });
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 10, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 1, StartId = 1, EndId = 2 });
        p.StructMembers.Add(new StructMember { Id = 100, TemplateId = 10, EdgesJson = "[1]", Group = "pile" });
        return p;
    }

    static bool HasSectionBand(SceneModel sc) =>
        sc.FillGroups.Any(g => g.Triangles.Count > 0 && g.Triangles.All(t => Math.Abs(t.Z - SceneBuilder.SectionZ) < 1e-9));

    static double BandDepth(SceneModel sc)
    {
        var band = sc.FillGroups.Single(g => g.Triangles.Count > 0 && g.Triangles.All(t => Math.Abs(t.Z - SceneBuilder.SectionZ) < 1e-9));
        return band.Triangles.Max(t => t.Y) - band.Triangles.Min(t => t.Y);
    }

    [Fact]
    public void SectionBand_HiddenWhenStageFilterExcludesMember()
    {
        var p = BeamProj();
        SectionDisplay.Set(p, 10, true);
        var vis = new ViewportVisibility();
        Assert.True(HasSectionBand(new SceneBuilder().Build(p, null, null, vis)));

        // 阶段过滤激活但未含该构件（常见：阶段只激活土体区域、Structs 为空）
        vis.SetStageFilter(new StageState(
            new HashSet<long>(),
            new HashSet<long>(),
            new HashSet<long>(),
            new HashSet<long>(),
            null,
            new Dictionary<long, double>()));
        Assert.True(vis.HasStageFilter);
        Assert.False(vis.IsMeshOfMemberVisible(p.StructMembers[0]));
        Assert.False(HasSectionBand(new SceneBuilder().Build(p, null, null, vis)));

        vis.ClearStageFilter();
        Assert.True(HasSectionBand(new SceneBuilder().Build(p, null, null, vis)));
    }

    [Fact]
    public void CheckShowSection_ClearsStickyStageFilter_AndDrawsActualDepth()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = BeamProj();
                var vm = new MainViewModel { Headless = true, Project = p };
                // 粘滞阶段过滤（切到分析页选过阶段后留在 Visibility 上）
                vm.Visibility.SetStageFilter(new StageState(
                    new HashSet<long>(),
                    new HashSet<long>(),
                    new HashSet<long>(),
                    new HashSet<long>(),
                    null,
                    new Dictionary<long, double>()));
                Assert.True(vm.Visibility.HasStageFilter);

                typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, new object?[] { p, null });
                var one = vm.TreeRoots.Single(r => r.Category == "prop")
                    .Children.First(c => c.Category == "stemplate").Children.First();
                Assert.False(one.ShowSection);

                // 勾选 → 应清除阶段过滤并按实际截面（D=1 → 带宽 1）画带
                one.ShowSection = true;
                Assert.False(vm.Visibility.HasStageFilter);
                Assert.True(SectionDisplay.IsOn(p, 10));
                Assert.True(HasSectionBand(vm.Scene));
                Assert.Equal(1.0, BandDepth(vm.Scene), 6);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void SwitchToModelTab_ClearsStickyStageFilter()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = BeamProj();
                var vm = new MainViewModel { Headless = true, Project = p };
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.Visibility.SetStageFilter(new StageState(
                    new HashSet<long> { 1 },
                    new HashSet<long>(),
                    new HashSet<long>(),
                    new HashSet<long>(),
                    null,
                    new Dictionary<long, double>()));
                Assert.True(vm.Visibility.HasStageFilter);
                vm.SideTreeTabIndex = SideTreeLayers.Model;
                Assert.False(vm.Visibility.HasStageFilter);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
}
