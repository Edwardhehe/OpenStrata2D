using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>位移约束：空 ux/uy=该向不限制；落库与单位文案。</summary>
public class DisplacementConstraintTests
{
    static string Tmp() => Path.Combine(Path.GetTempPath(), "geo2d_disp_" + System.Guid.NewGuid().ToString("N"));

    [Fact]
    public void Db_RoundTrip_NullUxUy_NotZero()
    {
        var dir = Tmp();
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Constraints.Add(new ConstraintModel
            {
                Id = 1, Name = "only-x", Target = "E1", Type = "disp", Ux = 0.01, Uy = null
            });
            p.Constraints.Add(new ConstraintModel
            {
                Id = 2, Name = "only-y", Target = "E2", Type = "disp", Ux = null, Uy = -0.005
            });
            p.Constraints.Add(new ConstraintModel
            {
                Id = 3, Name = "empty", Target = "E3", Type = "disp"
            });
            p.Constraints.Add(new ConstraintModel
            {
                Id = 4, Name = "zero-x", Target = "E4", Type = "disp", Ux = 0.0, Uy = null
            });
            db.Save(p);
            var q = db.Load(dir);
            var onlyX = Assert.Single(q.Constraints, c => c.Name == "only-x");
            Assert.Equal(0.01, onlyX.Ux);
            Assert.Null(onlyX.Uy);
            var onlyY = Assert.Single(q.Constraints, c => c.Name == "only-y");
            Assert.Null(onlyY.Ux);
            Assert.Equal(-0.005, onlyY.Uy);
            var empty = Assert.Single(q.Constraints, c => c.Name == "empty");
            Assert.Null(empty.Ux);
            Assert.Null(empty.Uy);
            var zeroX = Assert.Single(q.Constraints, c => c.Name == "zero-x");
            Assert.Equal(0.0, zeroX.Ux);
            Assert.Null(zeroX.Uy);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
