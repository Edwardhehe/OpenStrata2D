using System.ComponentModel;
using System.Windows;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>求解/剖分进度窗：显示进度并可「结束计算」。</summary>
public partial class SolveProgressWindow : Window
{
    public SolveProgressWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is MainViewModel { IsBusy: true } vm)
        {
            // 关窗等同结束计算
            if (vm.CancelSolveCommand.CanExecute(null))
                vm.CancelSolveCommand.Execute(null);
        }
    }
}
