using CommunityToolkit.Mvvm.ComponentModel;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

public partial class DxfLayerViewModel : ObservableObject
{
    public string Name { get; init; } = "";
    public string Summary { get; init; } = "";

    [ObservableProperty]
    private string _role = DxfImportService.RoleIgnore;
}
