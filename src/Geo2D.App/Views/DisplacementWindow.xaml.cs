using System.Windows;

namespace Geo2D.App.Views;

/// <summary>非模态「位移」窗：指定非零位移边界（ux/uy），与约束窗独立。</summary>
public partial class DisplacementWindow : Window
{
    public DisplacementWindow()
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
