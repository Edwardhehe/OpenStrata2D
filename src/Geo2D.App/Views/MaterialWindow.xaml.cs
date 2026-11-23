using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>材料列表：左表号/名称/类型；右侧建立(弹性/MC/HS)/修改/复制/删除。关窗用标题栏 X。</summary>
public partial class MaterialWindow : Window
{
    public MaterialWindow() => InitializeComponent();

    private void CreateMenu_OnClick(object sender, RoutedEventArgs e)
    {
        if (CreateMenu == null) return;
        CreateMenu.PlacementTarget = CreateArrowBtn;
        CreateMenu.Placement = PlacementMode.Bottom;
        CreateMenu.DataContext = DataContext;
        CreateMenu.IsOpen = true;
    }

    /// <summary>双击材料行，打开与「修改」相同的参数编辑窗（已有）。</summary>
    private void MaterialsGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject src) return;
        while (src != null && src is not DataGridRow)
            src = VisualTreeHelper.GetParent(src);
        if (src == null) return;
        if (DataContext is MainViewModel vm)
            vm.EditSelectedMaterialCommand.Execute(null);
    }
}