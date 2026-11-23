using System.Windows;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>MIDAS 式「用线分割面」对话框：选面→选切割线，非模态，可与视口交互。</summary>
public partial class SplitFaceWindow : Window
{
    public SplitFaceWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private SplitFaceToolViewModel? Vm => DataContext as SplitFaceToolViewModel;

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