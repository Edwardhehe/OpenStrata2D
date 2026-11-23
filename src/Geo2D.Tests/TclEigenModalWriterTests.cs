using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>特征/模态 Tcl 组装（对齐 tcl_mech/eigen_modal.py）。</summary>
public class TclEigenModalWriterTests
{
    private static (ProjectData Project, MeshTablesData Mesh) MiniColumn()
    {
        var p = new ProjectData { AnalysisMode = "eigen", EigenNumModes = 3, EigenMassModel = "consistent" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic",
            E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "bottom", Edge = "bottom", FixUx = 1, FixUy = 1 });

        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 1, Y = 2 },
                new MeshNodeRow { Id = 4, X = 0, Y = 2 },
            },
            Elements =
            {
                new MeshElementRow
                {
                    Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1
                }
            }
        };
        return (p, mesh);
    }

    [Fact]
    public void BuildAndWrite_Consistent_EmitsEnhancedQuadAndEigen()
    {
        var (p, mesh) = MiniColumn();
        var input = TclEigenModalWriter.BuildFromProject(p, mesh);
        Assert.Equal(3, input.NumModes);
        Assert.Equal(TclEigenModalWriter.MassConsistent, input.MassModel);
        Assert.Equal((1, 1), input.Fix[1]);
        Assert.Equal((1, 1), input.Fix[2]);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_eigen_w_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, TclEigenModalWriter.ScriptFileName);
            new TclEigenModalWriter().Write(input, tcl);
            var text = File.ReadAllText(tcl);
            Assert.Contains("nDMaterial ElasticIsotropic 1", text);
            Assert.Contains("element enhancedQuad 1", text);
            Assert.Contains("PlaneStrain 1", text);
            Assert.Contains("fix 1 1 1", text);
            Assert.Contains("set numModes 3", text);
            Assert.Contains("set lambda [eigen $numModes]", text);
            Assert.Contains("puts EIGEN_OK", text);
            Assert.Contains("puts EIGEN_FILE_OK", text);
            Assert.Contains("puts MODE_FILE_OK", text);
            Assert.DoesNotContain("ANALYZE_RC", text);
            Assert.Contains(TclEigenModalWriter.EigenValuesOutName, text);
            Assert.Contains(TclEigenModalWriter.EigenModesOutName, text);
            Assert.DoesNotContain("pattern", text);
            Assert.DoesNotContain("analyze", text);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Write_Lumped_UsesSSPquad()
    {
        var (p, mesh) = MiniColumn();
        p.EigenMassModel = "lumped";
        var input = TclEigenModalWriter.BuildFromProject(p, mesh);
        Assert.Equal(TclEigenModalWriter.MassLumped, input.MassModel);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_eigen_l_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, "e.tcl");
            new TclEigenModalWriter().Write(input, tcl);
            var text = File.ReadAllText(tcl);
            Assert.Contains("element SSPquad 1", text);
            Assert.DoesNotContain("enhancedQuad", text);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Write_Tri_UsesTri31()
    {
        var (p, mesh) = MiniColumn();
        mesh.Elements.Clear();
        mesh.Elements.Add(new MeshElementRow
        {
            Id = 1, ElemType = "tri", N1 = 1, N2 = 2, N3 = 4, N4 = null, RegionId = 1
        });
        var input = TclEigenModalWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_eigen_t_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, "e.tcl");
            new TclEigenModalWriter().Write(input, tcl);
            Assert.Contains("element tri31 1", File.ReadAllText(tcl));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ValidateDensity_ZeroRho_Throws()
    {
        var (p, mesh) = MiniColumn();
        p.Materials[0].Rho = 0;
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TclEigenModalWriter.BuildFromProject(p, mesh));
        Assert.Contains("ρ>0", ex.Message);
    }

    [Fact]
    public void MassModelTag_Normalizes()
    {
        Assert.Equal("material_rho_consistent", TclEigenModalWriter.MassModelTag("consistent"));
        Assert.Equal("material_rho_lumped", TclEigenModalWriter.MassModelTag("lumped"));
        Assert.Equal("material_rho_lumped", TclEigenModalWriter.MassModelTag("sspquad"));
    }
}
