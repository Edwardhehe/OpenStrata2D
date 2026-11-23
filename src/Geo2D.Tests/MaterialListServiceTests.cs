using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

public class MaterialListServiceTests
{
    [Fact]
    public void Renumber_Remaps_Region_FaceProp_And_Template_Ids()
    {
        var mats = new List<MaterialModel>
        {
            new() { Id = 10, Name = "a", Type = "ElasticIsotropic" },
            new() { Id = 30, Name = "b", Type = "MohrCoulomb" },
        };
        var regions = new List<RegionModel> { new() { Id = 1, MaterialId = 30 }, new() { Id = 2, MaterialId = 10 } };
        var faces = new List<FaceProp> { new() { Id = 1, MaterialId = 10 } };
        var tpls = new List<StructTemplate> { new() { Id = 1, MaterialId = 30 } };

        var n = MaterialListService.Renumber(mats, regions, faces, tpls);
        Assert.Equal(2, n);
        Assert.Equal(1, mats[0].Id);
        Assert.Equal(2, mats[1].Id);
        Assert.Equal(2, regions[0].MaterialId);
        Assert.Equal(1, regions[1].MaterialId);
        Assert.Equal(1, faces[0].MaterialId);
        Assert.Equal(2, tpls[0].MaterialId);
    }

    [Fact]
    public void ExportImport_Xlsx_RoundTrip_Merges_By_Name()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_mat_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "materials.xlsx");
            var src = new List<MaterialModel>
            {
                new() { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 },
                new() { Id = 2, Name = "clay", Type = "MohrCoulomb", E = 20e6, Nu = 0.35, Rho = 1900, C = 12e3, Phi = 25 },
            };
            MaterialListService.ExportXlsx(path, src);
            Assert.True(File.Exists(path));

            var target = new List<MaterialModel>
            {
                new() { Id = 5, Name = "soil", Type = "ElasticIsotropic", E = 1 },
            };
            var rows = MaterialListService.ReadExcel(path);
            Assert.Equal(2, rows.Count);
            var n = MaterialListService.Merge(target, rows);
            Assert.Equal(2, n);
            Assert.Equal(2, target.Count);
            Assert.Equal(30e6, target.First(m => m.Name == "soil").E);
            Assert.Contains(target, m => m.Name == "clay" && m.Type == "MohrCoulomb");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ExportCsv_And_Read_Works()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_matcsv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "m.csv");
            MaterialListService.ExportCsv(path, new[]
            {
                new MaterialModel { Id = 1, Name = "sand", Type = "ElasticIsotropic", E = 4e7, Nu = 0.25, Rho = 2000 }
            });
            var rows = MaterialListService.ReadExcel(path);
            Assert.Single(rows);
            Assert.Equal("sand", rows[0].Name);
            Assert.Equal(4e7, rows[0].E);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
