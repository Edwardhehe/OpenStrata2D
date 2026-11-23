using System.IO;
using System.Text.Json;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>算例参数 JSON 写入工程后，与界面同一套表结构可再读出。</summary>
public class ExampleParamsImporterTests
{
    [Fact]
    public void Apply_RoundTrip_Keeps_Geometry_Stages_And_Hs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d-example-params-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = new ProjectDbService();
            var project = db.CreateNew(dir);
            ExampleParamsImporter.Apply(project, """
            {
              "g": 9.81,
              "analysis": "staged",
              "solve_target": "all",
              "srm": {"initial_factor": 0.8, "factor_increment": 0.1, "resolution": 0.05, "max_factor": 1.6},
              "materials": [{
                "id": 1, "name": "sand", "type": "HardeningSoil",
                "nu": 0.2, "rho": 1800, "c": 1000, "phi": 32, "psi": 2, "k": 1e-4,
                "E50": 40000000, "Eoed": 40000000, "Eur": 120000000, "m": 0.5, "pref": 100000, "Rf": 0.9
              }],
              "points": [
                {"id": 1, "x": 0, "y": 0}, {"id": 2, "x": 1, "y": 0},
                {"id": 3, "x": 1, "y": 1}, {"id": 4, "x": 0, "y": 1}
              ],
              "edges": [
                {"id": 1, "kind": "line", "start": 1, "end": 2},
                {"id": 2, "kind": "line", "start": 2, "end": 3},
                {"id": 3, "kind": "line", "start": 3, "end": 4},
                {"id": 4, "kind": "line", "start": 4, "end": 1}
              ],
              "regions": [{
                "id": 1, "name": "soil", "outer": [1, 2, 3, 4], "holes": [],
                "material_id": 1, "mesh_group": "g1", "water_table_y": -1
              }],
              "constraints": [{"id": 1, "name": "base", "target": "BOX", "type": "fixed", "box": [0, -1, 1, 0]}],
              "loads": [{"id": 1, "name": "gravity", "type": "gravity", "gy": -9.81, "target": "*"}],
              "structs": [{
                "id": 7, "name": "wall", "type": "pile", "element": "beam",
                "E": 30000000000, "A": 0.5, "I": 0.01, "edges": [2],
                "interface": "bonded", "fix_start": "free", "fix_end": "free"
              }],
              "embedded_lines": [{"id": 1, "edge_id": 2, "region_id": 1, "kind": "beam"}],
              "stages": {
                "init": {"method": "gravity"},
                "list": [
                  {"id": 1, "name": "初始", "seq": 0, "reset_disp": true, "steps": 4, "items": []},
                  {"id": 2, "name": "挖", "seq": 1, "srm": 1, "items": [
                    {"kind": "group", "target_name": "exc", "action": "deactivate"}
                  ]}
                ]
              },
              "mesh": {"lc": 0.5, "nx": 4, "ny": 2, "element_type": "quad"}
            }
            """);
            db.Save(project);
            var loaded = db.Load(project.DbPath);

            Assert.Equal("staged", loaded.AnalysisMode);
            Assert.Equal("gravity", loaded.InitMethod);
            Assert.Equal(0.8, loaded.SrmInitialFactor, 6);
            Assert.Equal("9.81", loaded.Meta.First(m => m.Key == "g").Value);
            Assert.Equal(4, loaded.Points.Count);
            Assert.Equal("[1,2,3,4]", loaded.Loops.Single(l => l.Role == "outer").EdgesJson);
            Assert.Equal("g1", loaded.Regions.Single().MeshGroup);
            Assert.Equal(-1.0, loaded.Regions.Single().WaterTableY);
            Assert.Equal(0.0, loaded.Constraints.Single().BoxX0);
            Assert.Equal(0.0, loaded.Constraints.Single().BoxY1);
            Assert.Equal(7, loaded.StructMembers.Single().TemplateId);
            Assert.Equal("[2]", loaded.StructMembers.Single().EdgesJson);
            Assert.Equal(30e9, loaded.StructTemplates.Single().E, 0);
            Assert.True(loaded.Stages.Single(s => s.Id == 2).Srm);
            Assert.Equal("exc", loaded.Stages.Single(s => s.Id == 2).Items.Single().TargetName);
            Assert.Equal("gravity", loaded.InitMethod);
            Assert.Equal(4, loaded.MeshSettings.Single().Nx);
            Assert.Equal(1e-4, loaded.Materials.Single().Permeability);
            Assert.Equal("HardeningSoil", loaded.Materials.Single().Type);
            using var props = JsonDocument.Parse(loaded.Materials.Single().PropsJson!);
            Assert.Equal(40_000_000, props.RootElement.GetProperty("E50").GetDouble());
            Assert.Equal(2, loaded.EmbeddedLines.Single().EdgeId);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* 临时目录占用时忽略 */ }
        }
    }
}
