using System.Windows;

namespace Geo2D.App.Views;

/// <summary>后处理窗口（非模态，DataContext = PostViewModel；无业务代码）。</summary>
public partial class PostWindow : Window
{
    public PostWindow() => InitializeComponent();
}
