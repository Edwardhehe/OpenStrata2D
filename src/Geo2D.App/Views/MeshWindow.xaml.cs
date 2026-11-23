using System.Windows;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>非模态网格窗口；DataContext = MeshToolViewModel。打开时挂接目标刷新，关闭时拆钩。</summary>
public partial class MeshWindow : Window
{
    public MeshWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is MeshToolViewModel vm)
                vm.AttachTargetWatch();
        };
        Closed += (_, _) =>
        {
            if (DataContext is MeshToolViewModel vm)
                vm.DetachTargetWatch();
        };
    }
}
