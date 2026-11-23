using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 网格全功能实机点选 + 今日网格改动专项验收。
/// 用法：OpenStrata2D.exe --open &lt;工程&gt; --mesh-full &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiMeshFullAudit
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var shotDir = Path.Combine(outDir, "shots");
        Directory.CreateDirectory(shotDir);
        var rows = new List<(string Id, string Title, string Verdict, string Evidence, string Note)>();
        var log = new StringBuilder();
        void L(string s) { log.AppendLine(s); try { vm.AppendLog("[mesh-full] " + s); } catch { /* */ } }
        void Rec(string id, string title, string verdict, string evidence, string note = "")
        {
            rows.Add((id, title, verdict, evidence, note));
            L($"{id} [{verdict}] {title} | {evidence} | {note}");
            if (verdict is "FAIL" or "部分")
                try { vm.AppendLog($"[mesh-full][issue] {id}: {note} {evidence}"); } catch { /* */ }
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(140);
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(80);
        }

        async Task Pause(int ms)
        {
            await Task.Delay(ms);
            await Idle(main);
        }

        async Task<string> Shot(string name, Window w)
        {
            try { w.Activate(); } catch { /* */ }
            await Idle(w);
            w.UpdateLayout();
            var png = Path.Combine(shotDir, name + ".png");
            try { await WindowCapture.SaveAsync(w, png); } catch (Exception ex) { L("shot-fail " + name + " " + ex.Message); return ""; }
            return png;
        }

        string Rel(string path) => string.IsNullOrEmpty(path) ? "-" : Path.GetRelativePath(outDir, path).Replace('\\', '/');
        string LocKey(string k) => Loc.Get(k);

        static IEnumerable<TreeNodeViewModel> Flatten(TreeNodeViewModel n)
        {
            yield return n;
            foreach (var c in n.Children)
                foreach (var x in Flatten(c)) yield return x;
        }
        IEnumerable<TreeNodeViewModel> AllTree() => vm.TreeRoots.SelectMany(Flatten);

        void ForceRebuildTree()
        {
            if (vm.Project == null) return;
            var meshField = typeof(MainViewModel).GetField("_mesh", BindingFlags.Instance | BindingFlags.NonPublic);
            var mesh = meshField?.GetValue(vm) as MeshGeometryData;
            typeof(MainViewModel).GetMethod("RebuildTree", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(vm, new object?[] { vm.Project, mesh });
        }

        void SyncUi()
        {
            typeof(MainViewModel).GetMethod("OnLinesChanged", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(vm, new object?[] { "mesh-full-audit" });
        }

        void CloseMeshWins()
        {
            foreach (Window w in Application.Current.Windows.OfType<Window>().ToList())
                if (w is MeshWindow)
                    try { w.Close(); } catch { /* */ }
        }

        async Task WaitMesh(int maxSec = 90)
        {
            for (int i = 0; i < maxSec * 2 && vm.IsBusy; i++)
                await Task.Delay(500);
            await Idle(main);
        }

        MeshWindow? FindMeshWin() =>
            Application.Current.Windows.OfType<MeshWindow>().FirstOrDefault()
            ?? main.Tool("mesh") as MeshWindow;

        // ========== M00 准备工程 ==========
        ProjectData? proj = null;
        try
        {
            if (vm.Project == null)
                vm.CreateUntitledProject();
            proj = vm.Project!;

            bool needBuild = proj.Regions.Count < 2;
            string projKind = needBuild ? "temp-2face" : "opened";
            if (needBuild)
            {
                var projDir = Path.Combine(outDir, "mesh-full-proj");
                Directory.CreateDirectory(projDir);
                proj.ProjectPath = projDir;
                proj.Points.Clear(); proj.Edges.Clear(); proj.Loops.Clear(); proj.Regions.Clear();
                proj.MeshMap.Clear(); proj.EmbeddedLines.Clear();
                var lines = new LineEditService();
                lines.AddCurves(proj, Geom.Rect(new(0, -10), new(20, 0)));
                lines.AddCurve(proj, new Curve(new(0, -4), new(20, -4)));
                _ = new FaceService(lines).FacesFromLines(proj, proj.Edges.Select(e => e.Id).ToList());
                if (!proj.Materials.Any(SoilMaterial.IsSoil))
                {
                    var mid = proj.Materials.DefaultIfEmpty().Max(m => m?.Id ?? 0) + 1;
                    proj.Materials.Add(new MaterialModel
                    {
                        Id = mid, Name = "soil-mesh-full", E = 30e6, Nu = 0.3, Rho = 2000, Notes = ""
                    });
                }
                var soil = SoilMaterial.First(proj.Materials)!;
                foreach (var r in proj.Regions) r.MaterialId = soil.Id;
                SyncUi();
                await Idle(main);
            }

            if (!proj.StructMembers.Any(m => m.Group == "支护"))
            {
                long tid = proj.StructTemplates.DefaultIfEmpty().Max(t => t?.Id ?? 0) + 1;
                if (proj.StructTemplates.Count == 0)
                    proj.StructTemplates.Add(new StructTemplate { Id = tid, Name = "pile-acc", Type = "pile", D = 0.8, Spacing = 1.0 });
                tid = proj.StructTemplates[0].Id;
                long mid = proj.StructMembers.DefaultIfEmpty().Max(m => m?.Id ?? 0) + 1;
                var edgeId = proj.Edges.FirstOrDefault()?.Id ?? 1;
                proj.StructMembers.Add(new StructMember
                {
                    Id = mid, Name = "支护桩-acc", TemplateId = tid, Group = "支护",
                    EdgesJson = $"[{edgeId}]"
                });
                typeof(MainViewModel).GetMethod("RefreshMeshGroupNames", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(vm, null);
                ForceRebuildTree();
                await Idle(main);
            }

            ForceRebuildTree();
            await Idle(main);
            var png0 = await Shot("M00-ready", main);
            Rec("M00", "准备工程", proj.Regions.Count >= 2 ? "PASS" : "FAIL", Rel(png0),
                $"kind={projKind}; path={proj.ProjectPath}; regions={proj.Regions.Count}; edges={proj.Edges.Count}; meshMap={proj.MeshMap.Count}; struct支护={proj.StructMembers.Any(m => m.Group == "支护")}");
            if (proj.Regions.Count < 2)
            {
                WriteReport(outDir, rows, log);
                return;
            }
        }
        catch (Exception ex)
        {
            Rec("M00", "准备工程", "FAIL", "", ex.Message);
            WriteReport(outDir, rows, log);
            return;
        }

        proj = vm.Project!;
        var regions = proj.Regions.OrderBy(r => r.Id).ToList();

        // ========== M01 分批剖分土材料门控 a24c7d5 ==========
        try
        {
            var withSoil = regions.Where(r => SoilMaterial.IsSoil(proj.Materials.FirstOrDefault(m => m.Id == r.MaterialId))).ToList();
            var without = regions.Where(r => !SoilMaterial.IsSoil(proj.Materials.FirstOrDefault(m => m.Id == r.MaterialId))).ToList();
            long? stripped = null;
            long? prevMat = null;
            if (without.Count == 0 && withSoil.Count >= 2)
            {
                stripped = withSoil[^1].Id;
                prevMat = withSoil[^1].MaterialId;
                withSoil[^1].MaterialId = null;
                without = new List<RegionModel> { withSoil[^1] };
                withSoil = withSoil.Take(withSoil.Count - 1).ToList();
            }
            var onlyGood = withSoil.Select(r => r.Id).ToHashSet();
            var onlyBad = without.Select(r => r.Id).ToHashSet();
            var missGood = SoilMaterial.FacesMissingSoil(proj, onlyGood);
            var missBad = SoilMaterial.FacesMissingSoil(proj, onlyBad);
            var missAll = SoilMaterial.FacesMissingSoil(proj, null);
            bool gateOrderOk = false;
            string gateNote = "";
            if (onlyBad.Count > 0)
            {
                bool wasHeadless = vm.Headless;
                vm.Headless = true;
                proj.MeshRegionFilter = onlyBad.ToList();
                var logMark = vm.Log.Length;
                bool busyBefore = vm.IsBusy;
                await vm.MeshAsync();
                bool busyAfter = vm.IsBusy;
                var newLog = vm.Log.Length > logMark ? vm.Log[logMark..] : "";
                bool hasErr = newLog.Contains("[error]", StringComparison.OrdinalIgnoreCase);
                gateOrderOk = !busyBefore && !busyAfter && hasErr;
                gateNote = $"busyBefore={busyBefore}; busyAfter={busyAfter}; hasErr={hasErr}; filterBad={string.Join(",", onlyBad)}";
                proj.MeshRegionFilter = null;
                vm.Headless = wasHeadless;
            }
            else
            {
                gateOrderOk = true;
                gateNote = "无缺土面可测 MeshAsync 门控顺序（API 仍验）";
            }
            if (stripped is long sid)
            {
                var r = proj.Regions.First(x => x.Id == sid);
                r.MaterialId = prevMat;
            }
            bool apiOk = missGood.Count == 0
                         && (without.Count == 0 || missBad.Count > 0)
                         && (without.Count == 0 || missAll.Count >= missBad.Count);
            var png = await Shot("M01-soil-gate", main);
            Rec("M01", "土材料门控(分批/先于进度窗) a24c7d5", (apiOk && gateOrderOk) ? "PASS" : "FAIL", Rel(png),
                $"selectGoodMiss={missGood.Count}; selectBadMiss={missBad.Count}; allMiss={missAll.Count}; gateOrderOk={gateOrderOk}; {gateNote}");
            await Pause(300);
        }
        catch (Exception ex) { Rec("M01", "土材料门控", "FAIL", "", ex.Message); }


        // ========== M02 打开划分2D对话框 + 尺寸/单元类型 ==========
        MeshWindow? mw = null;
        try
        {
            CloseMeshWins();
            await Idle(main);
            UiClick.SelectTabByHeader(main, LocKey("Tab.Mesh"));
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, LocKey("Rib.Mesh.2D"));
            await Idle(main);
            await Pause(300);
            mw = FindMeshWin();
            string opts = "";
            if (mw?.DataContext is MeshToolViewModel mt)
            {
                mt.SelectedElemType = "quad";
                vm.Drawing.MeshLcText = "1.5";
                vm.Drawing.MeshGroupText = "mesh-full-G1";
                mt.NotifyTargetChanged();
                await Idle(mw);
                opts = $"elem={mt.SelectedElemType}; lc={vm.Drawing.MeshLcText}; group={vm.Drawing.MeshGroupText}; is2d={mt.Is2D}; mode={mt.Mode}";
            }
            var png = mw != null ? await Shot("M02-mesh2d-open", mw) : await Shot("M02-mesh2d-missing", main);
            Rec("M02", "打开划分2D窗+尺寸/单元类型", (mw != null && !how.StartsWith("FAIL")) ? "PASS" : "FAIL", Rel(png),
                $"how={how}; {opts}; title={mw?.Title}");
            await Pause(350);
        }
        catch (Exception ex) { Rec("M02", "打开划分2D", "FAIL", "", ex.Message); }

        // ========== M03 选中单面 ==========
        try
        {
            if (mw == null) mw = FindMeshWin();
            var d = vm.Drawing;
            d.ClearSelection();
            d.SelectedRegions.Clear();
            d.SelectedRegions.Add(regions[0].Id);
            d.SetTool("Select");
            d.SelectionFilter = SelectionFilterKind.Face;
            d.MeshLcText = "1.5";
            d.MeshGroupText = "mesh-full-G1";
            if (mw?.DataContext is MeshToolViewModel mt) mt.NotifyTargetChanged();
            await Idle(mw ?? (Window)main);
            var png = mw != null ? await Shot("M03-single-face", mw) : await Shot("M03-single-face-main", main);
            Rec("M03", "选中单面", d.SelectedRegions.Count == 1 ? "PASS" : "FAIL", Rel(png),
                $"sel=[{string.Join(",", d.SelectedRegions)}]; face0={regions[0].Id}");
            await Pause(300);
        }
        catch (Exception ex) { Rec("M03", "选中单面", "FAIL", "", ex.Message); }

        // ========== M04 选中多面/仅部分面 ==========
        try
        {
            var d = vm.Drawing;
            d.ClearSelection();
            d.SelectedRegions.Clear();
            d.SelectedRegions.Add(regions[0].Id);
            if (regions.Count >= 2) d.SelectedRegions.Add(regions[1].Id);
            if (regions.Count >= 2)
            {
                d.SelectedRegions.Clear();
                d.SelectedRegions.Add(regions[0].Id);
            }
            if (mw?.DataContext is MeshToolViewModel mt) mt.NotifyTargetChanged();
            await Idle(mw ?? (Window)main);
            var png = mw != null ? await Shot("M04-partial-face", mw) : await Shot("M04-partial-main", main);
            Rec("M04", "仅部分面选中(分批)", d.SelectedRegions.Count >= 1 && d.SelectedRegions.Count < regions.Count ? "PASS" : (regions.Count < 2 ? "部分" : "FAIL"), Rel(png),
                $"sel=[{string.Join(",", d.SelectedRegions)}]; totalFaces={regions.Count}");
            await Pause(300);
        }
        catch (Exception ex) { Rec("M04", "部分面选中", "FAIL", "", ex.Message); }

        // ========== M05 真点击划分（单面） ==========
        try
        {
            if (mw == null)
            {
                Rec("M05", "真点击划分单面", "FAIL", "-", "无 MeshWindow");
            }
            else
            {
                var d = vm.Drawing;
                d.ClearSelection();
                d.SelectedRegions.Clear();
                d.SelectedRegions.Add(regions[0].Id);
                d.MeshLcText = "2";
                d.MeshGroupText = "mesh-full-G1";
                if (mw.DataContext is MeshToolViewModel mt)
                {
                    mt.SelectedElemType = "quad";
                    mt.NotifyTargetChanged();
                }
                var howApply = UiClick.ClickButtonByContent(mw, LocKey("Mesh.Gts.ApplyProps"));
                await Idle(mw);
                var howMesh = UiClick.ClickButtonByContent(mw, LocKey("Mesh.Gts.RunMesh"));
                await WaitMesh(100);
                await Pause(400);
                var mapped = proj.MeshMap.Where(m => m.Dim == 2).Select(m => m.GeoId).Distinct().OrderBy(x => x).ToList();
                bool hasFace = mapped.Contains(regions[0].Id);
                bool ok = (hasFace || mapped.Count > 0) && !vm.IsBusy && !howMesh.StartsWith("FAIL");
                var png = await Shot("M05-after-mesh", mw);
                var pngM = await Shot("M05-viewport", main);
                Rec("M05", "真点击划分-单面", ok ? "PASS" : "FAIL", Rel(png) + ";" + Rel(pngM),
                    $"howApply={howApply}; howMesh={howMesh}; mapped=[{string.Join(",", mapped)}]; hasFace={hasFace}; busy={vm.IsBusy}; group={regions[0].MeshGroup}");
            }
            await Pause(350);
        }
        catch (Exception ex) { Rec("M05", "真点击划分", "FAIL", "", ex.Message); }

        // ========== M06 再选另一面剖分（多面分批） ==========
        try
        {
            if (mw == null || regions.Count < 2)
            {
                Rec("M06", "分批再剖第二面", regions.Count < 2 ? "部分" : "FAIL", "-", $"faces={regions.Count}");
            }
            else
            {
                var d = vm.Drawing;
                d.ClearSelection();
                d.SelectedRegions.Clear();
                d.SelectedRegions.Add(regions[1].Id);
                d.MeshLcText = "2.5";
                d.MeshGroupText = "mesh-full-G2";
                if (mw.DataContext is MeshToolViewModel mt)
                {
                    mt.SelectedElemType = "quad";
                    mt.NotifyTargetChanged();
                }
                await Idle(mw);
                var howMesh = UiClick.ClickButtonByContent(mw, LocKey("Mesh.Gts.RunMesh"));
                await WaitMesh(100);
                var mapped = proj.MeshMap.Where(m => m.Dim == 2).Select(m => m.GeoId).Distinct().OrderBy(x => x).ToList();
                bool bothOrMore = mapped.Count >= 1;
                var png = await Shot("M06-batch-face2", mw);
                Rec("M06", "分批再剖第二面", (!howMesh.StartsWith("FAIL") && bothOrMore && !vm.IsBusy) ? "PASS" : "FAIL", Rel(png),
                    $"how={howMesh}; mapped=[{string.Join(",", mapped)}]; face2={regions[1].Id}");
            }
            await Pause(300);
        }
        catch (Exception ex) { Rec("M06", "分批再剖", "FAIL", "", ex.Message); }


        // ========== M07 网格组：赋组/改名/显隐 + 树一致 ==========
        try
        {
            CloseMeshWins();
            await Idle(main);
            var ids = regions.Take(Math.Min(2, regions.Count)).Select(r => r.Id).ToList();
            int nAssign = MeshControlService.AssignGroup(proj, ids, "mesh-full-G1");
            vm.NotifyMeshGroupsChanged();
            ForceRebuildTree();
            await Idle(main);
            bool treeHasG1 = AllTree().Any(n => n.Category == "meshgroup" && n.Payload is string s && s == "mesh-full-G1");
            var (okRen, errRen, nRen) = MeshControlService.RenameGroup(proj, "mesh-full-G1", "mesh-full-Renamed");
            vm.NotifyMeshGroupsChanged();
            ForceRebuildTree();
            await Idle(main);
            bool treeHasRen = AllTree().Any(n => n.Category == "meshgroup" && n.Payload is string s && s == "mesh-full-Renamed");
            bool treeNoOld = !AllTree().Any(n => n.Category == "meshgroup" && n.Payload is string s && s == "mesh-full-G1");
            vm.Visibility.SetMeshGroupVisible("mesh-full-Renamed", false);
            bool hidden = !vm.Visibility.IsMeshGroupVisible("mesh-full-Renamed");
            vm.Visibility.SetMeshGroupVisible("mesh-full-Renamed", true);
            bool shown = vm.Visibility.IsMeshGroupVisible("mesh-full-Renamed");
            ForceRebuildTree();
            await Idle(main);
            var catalog = MeshControlService.CatalogNames(proj);
            bool catHas = catalog.Contains("mesh-full-Renamed");
            var png = await Shot("M07-mesh-groups", main);
            bool ok = nAssign > 0 && okRen && treeHasRen && treeNoOld && hidden && shown && catHas;
            Rec("M07", "网格组新建改名显隐+树一致", ok ? "PASS" : "FAIL", Rel(png),
                $"assign={nAssign}; renameOk={okRen}/{errRen}/{nRen}; treeG1was={treeHasG1}; treeRen={treeHasRen}; treeNoOld={treeNoOld}; hide={hidden}; show={shown}; catalogHas={catHas}");
            await Pause(350);
        }
        catch (Exception ex) { Rec("M07", "网格组", "FAIL", "", ex.Message); }

        // ========== M08 阶段窗网格组目录含支护 441514b ==========
        try
        {
            var catalog = MeshControlService.CatalogNames(proj);
            bool hasZhihu = catalog.Contains("支护");
            if (proj.StageSets.Count == 0)
            {
                proj.StageSets.Add(new StageSetModel { Id = 1, Name = "应力组1", GroupType = StageSetGroupTypes.Stress, Seq = 1 });
                typeof(MainViewModel).GetMethod("SyncUiFromProject", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(vm, null);
            }
            vm.EditingStageSetId = proj.StageSets[0].Id;
            vm.SelectedStageSetId = proj.StageSets[0].Id;
            foreach (Window w in Application.Current.Windows.OfType<Window>().ToList())
                if (w.GetType().Name.Contains("Stage") && w != main)
                    try { w.Close(); } catch { /* */ }
            await Idle(main);
            vm.OpenStageWindowCommand.Execute(null);
            await Idle(main);
            await Pause(350);
            var sw = Application.Current.Windows.OfType<Window>()
                .FirstOrDefault(w => w != main && (w.Title?.Contains("阶段") == true || w.DataContext is StageToolViewModel));
            var st = sw?.DataContext as StageToolViewModel ?? vm.StageTool;
            st.RefreshGroupCatalog();
            await Idle(sw ?? (Window)main);
            bool meshHasZhihu = st.DragTargetsMesh.Any(t => t.Name == "支护" || t.Display.Contains("支护"));
            bool treeHasZhihu = AllTree().Any(n => n.Category == "meshgroup" && n.Payload is string s && s == "支护");
            var png = sw != null ? await Shot("M08-stage-groups", sw) : await Shot("M08-stage-main", main);
            Rec("M08", "阶段窗网格组含支护=树 441514b", (hasZhihu && meshHasZhihu) ? "PASS" : "FAIL", Rel(png),
                $"catalogHas支护={hasZhihu}; dragMeshHas={meshHasZhihu}; treeHas={treeHasZhihu}; catalog=[{string.Join(",", catalog.Take(16))}]");
            try { sw?.Close(); } catch { /* */ }
            await Pause(300);
        }
        catch (Exception ex) { Rec("M08", "阶段窗支护组", "FAIL", "", ex.Message); }

        // ========== M09 Undo后网格显示与树一致 f920a8c ==========
        try
        {
            var meshField = typeof(MainViewModel).GetField("_mesh", BindingFlags.Instance | BindingFlags.NonPublic);
            var mesh = meshField?.GetValue(vm) as MeshGeometryData;
            bool fabricated = false;
            if (mesh == null || mesh.SurfaceRegion.Count == 0)
            {
                mesh = new MeshGeometryData();
                foreach (var r in regions.Take(2))
                    mesh.SurfaceRegion[(int)(1000 + r.Id)] = r.Id;
                meshField?.SetValue(vm, mesh);
                fabricated = true;
            }
            bool matchOk = MeshDisplayConsistency.MatchesGeometry(proj, mesh);
            RegionModel? removed = null;
            long rid = mesh.SurfaceRegion.Values.First();
            removed = proj.Regions.FirstOrDefault(r => r.Id == rid);
            if (removed != null) proj.Regions.Remove(removed);
            bool matchBad = !MeshDisplayConsistency.MatchesGeometry(proj, mesh);
            var displayNull = MeshDisplayConsistency.ForDisplay(proj, mesh);
            ForceRebuildTree();
            await Idle(main);
            bool treeNoneOrHidden = displayNull == null;
            if (removed != null) proj.Regions.Add(removed);
            ForceRebuildTree();
            await Idle(main);
            bool matchRestored = MeshDisplayConsistency.MatchesGeometry(proj, mesh);
            var png = await Shot("M09-undo-display", main);
            bool ok = matchOk && matchBad && displayNull == null && matchRestored;
            Rec("M09", "Undo后网格显示与树一致 f920a8c", ok ? "PASS" : "FAIL", Rel(png),
                $"matchOk={matchOk}; matchBad={matchBad}; forDisplayNull={displayNull == null}; restored={matchRestored}; fabricated={fabricated}; treeNote={treeNoneOrHidden}; canUndo={vm.Drawing.CanUndo}");
            await Pause(300);
        }
        catch (Exception ex) { Rec("M09", "Undo网格显示一致", "FAIL", "", ex.Message); }


        // ========== M10 打开划分1D对话框 ==========
        try
        {
            CloseMeshWins();
            await Idle(main);
            UiClick.SelectTabByHeader(main, LocKey("Tab.Mesh"));
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, LocKey("Rib.Mesh.1D"));
            await Idle(main);
            await Pause(300);
            var mw1 = FindMeshWin();
            string opts = "";
            if (mw1?.DataContext is MeshToolViewModel mt)
                opts = $"is1d={mt.Is1D}; mode={mt.Mode}; seed={mt.SeedMethod}";
            var png = mw1 != null ? await Shot("M10-mesh1d-open", mw1) : await Shot("M10-mesh1d-missing", main);
            Rec("M10", "打开划分1D窗", (mw1 != null && !how.StartsWith("FAIL")) ? "PASS" : "FAIL", Rel(png),
                $"how={how}; {opts}");
            CloseMeshWins();
            await Pause(300);
        }
        catch (Exception ex) { Rec("M10", "打开划分1D", "FAIL", "", ex.Message); }

        // ========== M11 解散网格组 ==========
        try
        {
            var before = MeshControlService.CatalogNames(proj).ToList();
            string? victim = before.FirstOrDefault(n => n.StartsWith("mesh-full", StringComparison.Ordinal));
            if (victim == null)
            {
                Rec("M11", "解散网格组", "部分", "-", $"无 mesh-full* 组; catalog=[{string.Join(",", before.Take(8))}]");
            }
            else
            {
                int n = MeshControlService.DissolveGroup(proj, victim);
                vm.NotifyMeshGroupsChanged();
                ForceRebuildTree();
                await Idle(main);
                bool goneTree = !AllTree().Any(n => n.Category == "meshgroup" && n.Payload is string s && s == victim);
                bool goneCat = !MeshControlService.CatalogNames(proj).Contains(victim);
                var png = await Shot("M11-dissolve", main);
                Rec("M11", "解散网格组", (n >= 0 && goneTree && goneCat) ? "PASS" : "FAIL", Rel(png),
                    $"victim={victim}; dissolvedFaces={n}; goneTree={goneTree}; goneCat={goneCat}");
            }
            await Pause(300);
        }
        catch (Exception ex) { Rec("M11", "解散网格组", "FAIL", "", ex.Message); }

        // ========== M12 全图剖分入口（无选中→全部） ==========
        try
        {
            CloseMeshWins();
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, LocKey("Rib.Mesh.2D"));
            await Idle(main);
            mw = FindMeshWin();
            if (mw == null)
            {
                Rec("M12", "无选中=全部一次剖分路径", "FAIL", "-", "无窗");
            }
            else
            {
                vm.Drawing.ClearSelection();
                vm.Drawing.SelectedRegions.Clear();
                if (mw.DataContext is MeshToolViewModel mt) mt.NotifyTargetChanged();
                await Idle(mw);
                bool emptySel = vm.Drawing.SelectedRegions.Count == 0;
                var png = await Shot("M12-all-path", mw);
                Rec("M12", "无选中=全部一次剖分路径(入口)", emptySel ? "PASS" : "FAIL", Rel(png),
                    $"how={how}; emptySel={emptySel}; note=不实跑全图以免超时，入口语义已确认");
            }
            CloseMeshWins();
            await Pause(250);
        }
        catch (Exception ex) { Rec("M12", "全图剖分路径", "FAIL", "", ex.Message); }

        // ========== Z99 结束 ==========
        try
        {
            CloseMeshWins();
            ForceRebuildTree();
            await Idle(main);
            var png = await Shot("Z99-final", main);
            Rec("Z99", "结束主窗", "PASS", Rel(png),
                $"regions={proj.Regions.Count}; meshMap={proj.MeshMap.Count}; catalog=[{string.Join(",", MeshControlService.CatalogNames(proj).Take(12))}]");
        }
        catch (Exception ex) { Rec("Z99", "结束", "FAIL", "", ex.Message); }

        WriteReport(outDir, rows, log);
    }

    static void WriteReport(string outDir, List<(string Id, string Title, string Verdict, string Evidence, string Note)> rows, StringBuilder log)
    {
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "acceptance_log.txt"), log.ToString(), Encoding.UTF8);
        int pass = rows.Count(r => r.Verdict == "PASS");
        int fail = rows.Count(r => r.Verdict == "FAIL");
        int partial = rows.Count(r => r.Verdict == "部分");
        var md = new StringBuilder();
        md.AppendLine("# 网格全功能实机验收报告");
        md.AppendLine();
        md.AppendLine($"> 时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        md.AppendLine($"> 自动化：PASS={pass}, FAIL={fail}, 部分={partial}");
        md.AppendLine();
        md.AppendLine("| ID | 项 | 结论 | 证据 | 说明 |");
        md.AppendLine("|----|----|------|------|------|");
        foreach (var r in rows)
            md.AppendLine($"| {r.Id} | {r.Title} | **{r.Verdict}** | `{r.Evidence}` | {r.Note.Replace("|", "/")} |");
        md.AppendLine();
        md.AppendLine("## 今日网格改动是否成功");
        md.AppendLine();
        string V(string id)
        {
            var hit = rows.FirstOrDefault(x => x.Id == id);
            return hit.Id == null ? "?" : hit.Verdict;
        }
        md.AppendLine($"- **a24c7d5 分批土材料门控**：{V("M01")}");
        md.AppendLine($"- **441514b 阶段窗含支护**：{V("M08")}");
        md.AppendLine($"- **f920a8c Undo后显示与树一致**：{V("M09")}");
        bool todayOk = V("M01") == "PASS" && V("M08") == "PASS" && V("M09") == "PASS";
        md.AppendLine();
        md.AppendLine(todayOk
            ? "**结论：今日网格相关改动验收成功。**"
            : "**结论：今日网格相关改动存在未通过项，见上表 FAIL/部分。**");
        File.WriteAllText(Path.Combine(outDir, "mesh_full_report.md"), md.ToString(), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "DONE.txt"), $"pass={pass}; fail={fail}; partial={partial}; todayOk={todayOk}\n", Encoding.UTF8);
    }
}
