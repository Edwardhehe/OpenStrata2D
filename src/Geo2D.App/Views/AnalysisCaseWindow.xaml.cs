using System.Windows;
using System.Windows.Controls;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>添加/修改分析工况。</summary>
public partial class AnalysisCaseWindow : Window
{
    public AnalysisCaseWindow() => InitializeComponent();

    AnalysisCaseEditorViewModel Vm => (AnalysisCaseEditorViewModel)DataContext;

    private void Ok_OnClick(object sender, RoutedEventArgs e)
    {
        if (!Vm.Validate()) return;
        Vm.ApplyAction?.Invoke();
        DialogResult = true;
    }

    private void Apply_OnClick(object sender, RoutedEventArgs e)
    {
        if (!Vm.Validate()) return;
        Vm.ApplyAction?.Invoke();
    }

    private void AnalysisCtrl_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new AnalysisControlWindow { Owner = this, DataContext = Vm };
        dlg.ShowDialog();
    }

    private void AllTree_OnSelected(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        Vm.SelectedAll = e.NewValue as AnalysisSetNode;

    private void ActiveTree_OnSelected(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        Vm.SelectedActive = e.NewValue as AnalysisSetNode;
}
