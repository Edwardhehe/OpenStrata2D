using System.Windows;

namespace Geo2D.App.Views;

/// <summary>材料参数对话框。只负责开关窗口，校验与写回在 ViewModel。</summary>
public partial class MaterialEditorWindow : Window
{
    public MaterialEditorWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.MaterialEditorViewModel vm)
                vm.CloseRequested += ok => DialogResult = ok;
        };
    }
}
