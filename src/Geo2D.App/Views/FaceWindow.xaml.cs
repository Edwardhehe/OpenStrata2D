using System.Windows;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>MIDAS 式「生成面」对话框：选择线路径，非模态，可与视口交互。</summary>
public partial class FaceWindow : Window
{
    public FaceWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private FaceToolViewModel? Vm => DataContext as FaceToolViewModel;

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
