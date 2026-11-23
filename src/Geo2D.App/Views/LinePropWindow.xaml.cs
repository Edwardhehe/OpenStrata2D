using System.Windows;

namespace Geo2D.App.Views;

/// <summary>一维属性对话框。桁架和梁分页，截面在图上拖拽绘制。</summary>
public partial class LinePropWindow : Window
{
    public LinePropWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.LinePropEditorViewModel vm)
                vm.CloseRequested += ok => DialogResult = ok;
        };
    }
}
