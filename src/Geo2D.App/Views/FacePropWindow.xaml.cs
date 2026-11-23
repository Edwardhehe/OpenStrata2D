using System.Windows;

namespace Geo2D.App.Views;

/// <summary>二维属性对话框（平面应变）：号/名称/颜色、土材料、坐标系（灰显）、确定/取消/适用。</summary>
public partial class FacePropWindow : Window
{
    public FacePropWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.FacePropEditorViewModel vm)
                vm.CloseRequested += ok => DialogResult = ok;
        };
    }
}
