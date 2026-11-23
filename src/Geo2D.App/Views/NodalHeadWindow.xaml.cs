using System.Windows;

namespace Geo2D.App.Views;

/// <summary>非模态「节点水头」窗：渗流总水头/压力水头，写入渗流边界组。</summary>
public partial class NodalHeadWindow : Window
{
    public NodalHeadWindow()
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
