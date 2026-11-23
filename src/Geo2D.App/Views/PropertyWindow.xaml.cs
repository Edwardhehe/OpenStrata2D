using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>属性列表（MIDAS 式）：号/名称/类型/子类型；右侧建立(1D/2D)/修改/复制/删除/关闭。</summary>
public partial class PropertyWindow : Window
{
    public PropertyWindow() => InitializeComponent();

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();

    private void CreateMenu_OnClick(object sender, RoutedEventArgs e)
    {
        if (CreateMenu == null) return;
        CreateMenu.PlacementTarget = CreateArrowBtn;
        CreateMenu.Placement = PlacementMode.Bottom;
        CreateMenu.DataContext = DataContext;
        CreateMenu.IsOpen = true;
    }

    private void PropsGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject src) return;
        for (var n = src; n != null; n = VisualTreeHelper.GetParent(n))
        {
            if (n is DataGridRow)
            {
                if (DataContext is MainViewModel vm)
                    vm.EditPropCommand.Execute(null);
                return;
            }
        }
    }
}
