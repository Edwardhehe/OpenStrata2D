using System.Windows;

namespace Geo2D.App.Views;

/// <summary>非模态「约束」窗（固定/滚轴等自由度）。与位移/节点水头/渗流面分窗。</summary>
public partial class BoundaryWindow : Window
{
    public BoundaryWindow()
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
