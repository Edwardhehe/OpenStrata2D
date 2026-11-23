using System.Windows;

namespace Geo2D.App.Views;

/// <summary>New project / analysis-settings dialog. Validation lives in the ViewModel.</summary>
public partial class NewProjectWindow : Window
{
    public NewProjectWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.NewProjectViewModel vm)
                vm.CloseRequested += ok => DialogResult = ok;
        };
    }
}
