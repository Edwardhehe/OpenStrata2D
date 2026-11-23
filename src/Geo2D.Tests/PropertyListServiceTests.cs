using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

public class PropertyListServiceTests
{
    [Fact]
    public void Renumber_Remaps_Template_And_FaceProp_Ids()
    {
        var tpls = new List<StructTemplate>
        {
            new() { Id = 10, Name = "T1", Type = "strut" },
            new() { Id = 30, Name = "B1", Type = "beam" },
            new() { Id = 5, Name = "pile", Type = "pile" },
        };
        var faces = new List<FaceProp>
        {
            new() { Id = 7, Name = "soilA", MaterialId = 1 },
            new() { Id = 9, Name = "soilB", MaterialId = 2 },
        };
        var members = new List<StructMember>
        {
            new() { Id = 1, TemplateId = 30 },
            new() { Id = 2, TemplateId = 10 },
        };

        var n = PropertyListService.Renumber(tpls, faces, members);
        Assert.Equal(4, n); // 2 line props + 2 face
        Assert.Equal(1, tpls[0].Id);
        Assert.Equal(2, tpls[1].Id);
        Assert.Equal(3, tpls[2].Id);
        Assert.Equal(1, faces[0].Id);
        Assert.Equal(2, faces[1].Id);
        Assert.Equal(2, members[0].TemplateId); // was 30 -> index 1 -> id 2
        Assert.Equal(1, members[1].TemplateId); // was 10 -> index 0 -> id 1
    }

    [Fact]
    public void Clone_Helpers_Copy_Fields()
    {
        var sec = new StructSection { Name = "S", Type = "rect", B = 0.2, H = 0.4, A = 0.08, I = 0.001, Spacing = 1 };
        var csec = PropertyListService.CloneSection(sec);
        Assert.Equal(sec.A, csec.A);
        Assert.Equal(0, csec.Id);

        var tpl = new StructTemplate { Name = "T", Type = "beam", MaterialId = 3, Spacing = 2, Element = "beam", A = 0.1 };
        var ctpl = PropertyListService.CloneTemplate(tpl);
        Assert.Equal("beam", ctpl.Type);
        Assert.Equal(3, ctpl.MaterialId);
        Assert.Equal(0, ctpl.Id);

        var f = new FaceProp { Id = 4, Name = "F", MaterialId = 8 };
        var cf = PropertyListService.CloneFaceProp(f);
        Assert.Equal("F", cf.Name);
        Assert.Equal(8, cf.MaterialId);
        Assert.Equal(0, cf.Id);
    }
}
