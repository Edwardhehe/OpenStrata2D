using System.Windows;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>MIDAS 式紧凑几何绘制对话框：坐标输入 + 视口点选；非模态、不挡主视口。</summary>
public partial class DrawGeomWindow : Window
{
    public DrawGeomWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private GeometryToolViewModel? Vm => DataContext as GeometryToolViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        Vm.RequestClose = () => Close();
        Vm.BeginInteractive();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (Vm == null) return;
        Vm.EndInteractive();
        Vm.RequestClose = null;
    }
}
