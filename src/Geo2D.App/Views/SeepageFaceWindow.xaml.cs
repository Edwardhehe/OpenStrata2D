using System.Windows;

namespace Geo2D.App.Views;

/// <summary>非模态「渗流面」窗：seepage face（压力水头=0），与节点水头分窗。</summary>
public partial class SeepageFaceWindow : Window
{
    public SeepageFaceWindow()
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
