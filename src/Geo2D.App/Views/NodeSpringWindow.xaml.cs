using System.Windows;

namespace Geo2D.App.Views;

/// <summary>非模态「节点弹簧」窗：Kx/Ky（N/m），与线弹性和约束分窗。</summary>
public partial class NodeSpringWindow : Window
{
    public NodeSpringWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.MainViewModel vm)
                vm.BoundaryCloseRequested += OnBoundaryCloseRequested;
        };
        Closed += (_, _) =>
        {
            if (DataContext is ViewModels.MainViewModel vm)
            {
                vm.BoundaryCloseRequested -= OnBoundaryCloseRequested;
                vm.DetachBoundaryCloseHandler();
            }
        };
    }

    void OnBoundaryCloseRequested() => Dispatcher.Invoke(Close);
}
