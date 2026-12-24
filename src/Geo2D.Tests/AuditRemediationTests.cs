using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 全面审计修复回归测试：覆盖渗流/SRM/接触/施工阶段/Tcl/脚本注入/几何拓扑/后处理/本地化/Undo 等关键修复点。
/// </summary>
public class AuditRemediationTests
{
    [Fact]
    public void StagedSeepage_ActivePointsOnly_AndExplicitBcPreservesStageWater()
    {
        var p = new ProjectData
        {
            Materials = { new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 1e7, Nu = 0.3, Rho = 1800, Permeability = 1e-5 } },
            Regions =
            {
                new RegionModel { Id = 1, Name = "left", MaterialId = 1, WaterTableY = 10.0 },
                new RegionModel { Id = 2, Name = "right", MaterialId = 1, WaterTableY = 10.0 },
            },
            SeepageBcs =
            {
                new SeepageBcModel { Id = 1, Name = "bc1", Kind = "nodal_head", Target = "E1", Value = 8.0, HeadType = "total" }
            }
        };
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                new MeshNodeRow { Id = 5, X = 2, Y = 0 },
                new MeshNodeRow { Id = 6, X = 2, Y = 1 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, EntityTag = 1, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, EntityTag = 2, RegionId = 2 },
            },
            EdgeSegs =
            {
                new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 4, GeoEdgeId = 1, Seq = 0 },
            }
        };

        // 仅激活单元 1（节点 1..4），并将阶段水位降至 2.0；节点 5、6 已开挖
        var waterReg = new Dictionary<long, RegionWater>
        {
            [1] = new RegionWater(2.0, null),
        };
        var seepIn = StagedSeepageCoupling.TryBuildSeepageInput(p, mesh, new HashSet<int> { 1 }, waterReg);
        Assert.NotNull(seepIn);
        // 仅保留激活节点 1..4，不含已开挖节点 5、6
        Assert.Equal(4, seepIn!.Points.Count);
        Assert.DoesNotContain(5, seepIn.Points.Keys);
        Assert.DoesNotContain(6, seepIn.Points.Keys);
        // 显式 BC (E1 -> 节点 1,4) 为 8.0；节点 2,3 仍保持阶段水位 2.0（不被初始区域水位 10.0 覆盖）
        Assert.Equal(8.0, seepIn.Heads[1], 6);
        Assert.Equal(8.0, seepIn.Heads[4], 6);
        Assert.Equal(2.0, seepIn.Heads[2], 6);
        Assert.Equal(2.0, seepIn.Heads[3], 6);
    }

    [Fact]
    public void StagedSrm_MaterializeBoxBoundaries_DoesNotFixExcavatedFace()
    {
        var fullMesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 10, Y = 0 },
                new MeshNodeRow { Id = 3, X = 10, Y = 5 },
                new MeshNodeRow { Id = 4, X = 0, Y = 5 },
                new MeshNodeRow { Id = 5, X = 10, Y = 10 },
                new MeshNodeRow { Id = 6, X = 0, Y = 10 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, EntityTag = 1, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "quad", N1 = 4, N2 = 3, N3 = 5, N4 = 6, EntityTag = 2, RegionId = 2 },
            }
        };
        // 开挖掉上半单元 2 后，仅剩节点 1..4（y in [0, 5]），新暴露顶面 y=5 不是原始外边界
        var subMesh = new MeshTablesData
        {
            Nodes = fullMesh.Nodes.Where(n => n.Id <= 4).ToList(),
            Elements = fullMesh.Elements.Where(e => e.Id == 1).ToList(),
        };
        var trial = new ProjectData
        {
            Boundaries =
            {
                new BoundaryModel { Id = 1, Name = "bot", Edge = "bottom", FixUx = 1, FixUy = 1 },
                new BoundaryModel { Id = 2, Name = "top", Edge = "top", FixUx = 1, FixUy = 1 },
            }
        };

        StagedSrmCoupling.MaterializeBoxBoundaries(trial, fullMesh, subMesh);

        Assert.Empty(trial.Boundaries);
        // 底边节点 1,2 保留固定；原顶边节点 5,6 已开挖，新暴露面节点 3,4 不应被固定
        var fixedTargets = trial.Constraints.Select(c => c.Target).ToHashSet();
        Assert.Contains("N1", fixedTargets);
        Assert.Contains("N2", fixedTargets);
        Assert.DoesNotContain("N3", fixedTargets);
        Assert.DoesNotContain("N4", fixedTargets);
    }

    [Fact]
    public void TclGeostatic_StressByElement_VerticalSeamAboveCentroidNoDoubleCount()
    {
        // 下层单元形心在 x=5, y=2；上层由两块相邻单元在 x=5 处竖缝相接（y in [4, 14]）
        var pts = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (10, 0), [3] = (10, 4), [4] = (0, 4),
            [5] = (5, 4), [6] = (0, 14), [7] = (5, 14), [8] = (10, 14),
        };
        var cells = new List<(int Tag, IReadOnlyList<int> Conn, long RegionId)>
        {
            (1, new[] { 1, 2, 3, 4 }, 1), // 形心 (5, 2)
            (2, new[] { 4, 5, 7, 6 }, 1), // 上层左块 [0,5] x [4,14]
            (3, new[] { 5, 3, 8, 7 }, 1), // 上层右块 [5,10] x [4,14]
        };

        var field = TclGeostatic.StressByElement(
            cells, pts,
            (_, _) => (Rho: 2000.0, K0: 0.5, C: 0.0, PhiDeg: 0.0, WaterY: null),
            g: 10.0);

        // 形心 y=2 上方总覆土厚 12m（本单元 2m + 上层 10m），σv = 2000 * 10 * 12 = 240,000 Pa（不能因竖缝双算成 440,000 Pa）
        Assert.Equal(240_000.0, field[1].Syy, 1);
    }

    [Fact]
    public void TclNodalLoads_TargetRegions_SupportsPlusSeparator()
    {
        var regs = TclNodalLoads.TargetRegions(new LoadModel { Type = "gravity", Target = "R1+R2, R3" });
        Assert.NotNull(regs);
        Assert.Equal(3, regs!.Count);
        Assert.Contains(1L, regs);
        Assert.Contains(2L, regs);
        Assert.Contains(3L, regs);
    }

    [Fact]
    public void TclMech_ReadGravity_UsesMetaFallback()
    {
        var p = new ProjectData();
        Assert.Equal(9.81, TclMech.ReadGravity(p), 9);
        p.Meta.Add(new MetaEntry { Key = "g", Value = "10.0" });
        Assert.Equal(10.0, TclMech.ReadGravity(p), 9);
    }

    [Fact]
    public void ScriptGenerator_GenerateMeshOnly_SafeWithTripleQuotesInName()
    {
        var p = new ProjectData
        {
            Regions = { new RegionModel { Id = 1, Name = "bad'''name\\test", GeomType = "rectangle", X0 = 0, Y0 = 0, Width = 10, Height = 10 } }
        };
        var gen = new ScriptGenerator();
        var script = gen.GenerateMeshOnly(p);
        Assert.DoesNotContain("__MESH_PARAMS__", script);
        Assert.Contains("MESH_PARAMS = json.loads", script);
        Assert.DoesNotContain("bad'''name", script);
    }

    [Fact]
    public void PythonRunner_FindPython_IgnoresUntrustedProjectDir()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "geo2d_pysec_" + Guid.NewGuid().ToString("N"));
        try
        {
            var fakeVenv = Path.Combine(tmp, ".venv", "Scripts");
            Directory.CreateDirectory(fakeVenv);
            var fakePy = Path.Combine(fakeVenv, "python.exe");
            File.WriteAllText(fakePy, "not a real python");

            var found = PythonRunner.FindPython(tmp);
            Assert.NotEqual(fakePy, found, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public void GeometryService_UniqueName_DeduplicatesWithSuffix()
    {
        var existing = new[] { "Face", "Face_1", "Face_2" };
        Assert.Equal("Face_3", GeometryService.UniqueName("Face", existing));
        Assert.Equal("Other", GeometryService.UniqueName("Other", existing));
    }

    [Fact]
    public void WaterService_Format_UsesInvariantCulture()
    {
        var orig = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var formatted = WaterService.Format(new List<(double, double)> { (1.5, 2.25), (3.75, 4.5) });
            Assert.Equal("1.5,2.25; 3.75,4.5", formatted);
        }
        finally
        {
            CultureInfo.CurrentCulture = orig;
        }
    }

    [Fact]
    public void PostSection_Column_UsesPhysicalUnitsForSeepageAndMechanics()
    {
        Assert.Equal("Uy_mm", PostSection.Column(PostQuantity.Uy));
        Assert.Equal("Syy_kPa", PostSection.Column(PostQuantity.Syy));
        Assert.Equal("TotalHead_m", PostSection.Column(PostQuantity.TotalHead));
        Assert.Equal("PressureHead_m", PostSection.Column(PostQuantity.PressureHead));
        Assert.Equal("HydraulicGradient", PostSection.Column(PostQuantity.HydraulicGradient));
        Assert.Equal("DarcyVelocity_m_s", PostSection.Column(PostQuantity.DarcyVelocity));
    }

    [Fact]
    public void UndoService_RoundTripsEigenSettings()
    {
        var p = new ProjectData { EigenNumModes = 9, EigenMassModel = "lumped" };
        var snap = UndoService.Capture(p);
        p.EigenNumModes = 3;
        p.EigenMassModel = "consistent";
        UndoService.Restore(p, snap);
        Assert.Equal(9, p.EigenNumModes);
        Assert.Equal("lumped", p.EigenMassModel);
    }

    [Fact]
    public void GeomWrap_HandlesHugeAndNonFiniteAnglesWithoutHanging()
    {
        Assert.Equal(0.0, Geom.Wrap(double.NaN));
        Assert.Equal(0.0, Geom.Wrap(double.PositiveInfinity));
        Assert.Equal(0.0, Geom.Wrap(double.NegativeInfinity));
        var r = Geom.Wrap(1e12);
        Assert.InRange(r, -Math.PI, Math.PI);
    }

    [Fact]
    public void PropertyAndMaterialRenumber_RemapFacePropsAndChangeMatStageItems()
    {
        var fp = new List<FaceProp> { new() { Id = 10, Name = "fp1", MaterialId = 20 } };
        var regs = new List<RegionModel> { new() { Id = 1, Name = "r1", FacePropId = 10, MaterialId = 20 } };
        PropertyListService.Renumber(new List<StructTemplate>(), fp, null, regs);
        Assert.Equal(1, fp[0].Id);
        Assert.Equal(1, regs[0].FacePropId);

        var mats = new List<MaterialModel> { new() { Id = 20, Name = "m1", ColorHex = "#112233" } };
        var stages = new List<StageModel>
        {
            new() { Id = 1, Items = { new StageItemModel { Kind = "change_mat", TargetId = 1, Action = "set", Value = 20 } } }
        };
        MaterialListService.Renumber(mats, regs, fp, null, stages);
        Assert.Equal(1, mats[0].Id);
        Assert.Equal(1, regs[0].MaterialId);
        Assert.Equal(1, fp[0].MaterialId);
        Assert.Equal(1.0, stages[0].Items[0].Value);
        Assert.Equal("#112233", MaterialListService.Clone(mats[0]).ColorHex);
    }

    [Fact]
    public void Localization_AllLocGetKeysExistInZhAndEnResourceDictionaries()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var appDir = Path.Combine(repoRoot, "src", "Geo2D.App");
        var zhPath = Path.Combine(appDir, "Resources", "Strings.zh-CN.xaml");
        var enPath = Path.Combine(appDir, "Resources", "Strings.en-US.xaml");
        Assert.True(File.Exists(zhPath));
        Assert.True(File.Exists(enPath));

        static HashSet<string> ReadKeys(string path)
        {
            var doc = XDocument.Load(path);
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            return doc.Descendants()
                .Select(e => (string?)e.Attribute(x + "Key"))
                .Where(k => !string.IsNullOrEmpty(k))
                .Select(k => k!)
                .ToHashSet(StringComparer.Ordinal);
        }

        var zhKeys = ReadKeys(zhPath);
        var enKeys = ReadKeys(enPath);
        Assert.Empty(zhKeys.Except(enKeys));
        Assert.Empty(enKeys.Except(zhKeys));

        var rx = new Regex(@"Loc\.Get\(\s*""([^""]+)""\s*[,)]", RegexOptions.Compiled);
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match m in rx.Matches(File.ReadAllText(file)))
            {
                var key = m.Groups[1].Value;
                if (!zhKeys.Contains(key))
                    missing.Add($"{Path.GetFileName(file)}:{key}");
            }
        }
        Assert.Empty(missing);
    }
}
