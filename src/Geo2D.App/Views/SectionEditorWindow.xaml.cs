using System.Windows;

namespace Geo2D.App.Views;

/// <summary>截面规格对话框。只负责开关窗口，计算与写回在 ViewModel。</summary>
public partial class SectionEditorWindow : Window
{
    public SectionEditorWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.SectionEditorViewModel vm)
                vm.CloseRequested += ok => DialogResult = ok;
        };
    }
}
