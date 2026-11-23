using System.Windows;

namespace Geo2D.App.Views;

public partial class AnalysisWindow : Window
{
    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();

    public AnalysisWindow() => InitializeComponent();
}
