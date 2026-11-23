using System.Windows;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

/// <summary>非模态工具窗口。确定=应用并关闭；适用=只应用不关。</summary>
public partial class LoadWindow : Window
{
    public LoadWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => WireClose();
        Loaded += (_, _) => WireClose();
        Closed += (_, _) => UnwireClose();
    }

    MainViewModel? _vm;

    void WireClose()
    {
        if (DataContext is not MainViewModel vm || ReferenceEquals(vm, _vm)) return;
        UnwireClose();
        _vm = vm;
        vm.LoadCloseRequested += OnLoadCloseRequested;
    }

    void UnwireClose()
    {
        if (_vm == null) return;
        _vm.LoadCloseRequested -= OnLoadCloseRequested;
        _vm = null;
    }

    void OnLoadCloseRequested() => Dispatcher.Invoke(Close);
}
