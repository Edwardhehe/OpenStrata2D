using System.Windows;

namespace Geo2D.App.Views;

/// <summary>新建尺寸控制（线页签）：选线、方法、网格尺寸参数、名称；确定/取消/适用。非模态，便于视口点选/框选线。</summary>
public partial class SizeControlWindow : Window
{
    public SizeControlWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.SizeControlEditorViewModel vm)
                vm.CloseRequested += _ => Close();
        };
        Closed += (_, _) =>
        {
            if (DataContext is ViewModels.SizeControlEditorViewModel vm)
                vm.NotifyWindowClosed();
        };
    }
}
