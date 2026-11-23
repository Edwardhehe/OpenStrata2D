using System.Windows;
using System.Windows.Input;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

public partial class StageSetWindow : Window
{
    public StageSetWindow() => InitializeComponent();
    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();
    private void SetsGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is StageSetToolViewModel vm && vm.HasSelection)
            vm.DefineStagesCommand.Execute(null);
    }
}
