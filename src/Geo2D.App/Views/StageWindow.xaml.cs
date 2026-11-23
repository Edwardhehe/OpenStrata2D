using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

public partial class StageWindow : Window
{
    private Point _dragStart;
    private bool _keepMultiOnClick;
    private ListBoxItem? _clickedItem;

    public StageWindow() => InitializeComponent();

    private StageToolViewModel? Vm => DataContext as StageToolViewModel;

    private void DragSource_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _keepMultiOnClick = false;
        _clickedItem = null;
        if (sender is not ListBox lb) return;
        // Ctrl/Shift：交给 ListBox 做点选加减 / 范围选
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0) return;
        var item = FindListBoxItem(e.OriginalSource as DependencyObject, lb);
        if (item == null) return;
        // 已多选且点在已选项上：先保留选择以便拖拽，单击抬起且未拖时再收成单选
        if (item.IsSelected && lb.SelectedItems.Count > 1)
        {
            _keepMultiOnClick = true;
            _clickedItem = item;
            e.Handled = true;
        }
    }

    private void DragSource_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_keepMultiOnClick || _clickedItem == null || sender is not ListBox lb) return;
        _keepMultiOnClick = false;
        var item = _clickedItem;
        _clickedItem = null;
        lb.SelectedItems.Clear();
        item.IsSelected = true;
    }

    private void DragSource_OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not ListBox lb) return;
        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var selected = lb.SelectedItems.Cast<StageTarget>().ToArray();
        if (selected.Length == 0) return;
        // 开始拖拽：不再在 MouseUp 时折叠多选
        _keepMultiOnClick = false;
        _clickedItem = null;
        DragDrop.DoDragDrop(lb, selected, DragDropEffects.Copy);
    }

    private void DropList_OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasStageTargets(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void ActivateList_OnDrop(object sender, DragEventArgs e)
    {
        var targets = GetStageTargets(e.Data);
        if (targets is { Length: > 0 })
            Vm?.DropTargets(targets, true);
    }

    private void DeactivateList_OnDrop(object sender, DragEventArgs e)
    {
        var targets = GetStageTargets(e.Data);
        if (targets is { Length: > 0 })
            Vm?.DropTargets(targets, false);
    }

    private void DelItem_OnClick(object sender, RoutedEventArgs e)
    {
        var items = ActivateList.SelectedItems.Cast<StageItemModel>()
            .Concat(DeactivateList.SelectedItems.Cast<StageItemModel>())
            .Distinct()
            .ToList();
        Vm?.DeleteSelectedItems(items);
    }

    private void SubSteps_OnClick(object sender, RoutedEventArgs e)
    {
        if (Vm?.SelectedStage == null) return;
        // 简易：聚焦 Steps 语义；内核已消费 Steps
        MessageBox.Show(Loc.Get("Stage.SubSteps.Hint"), Loc.Get("Stage.SubSteps"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static bool HasStageTargets(IDataObject data) =>
        data.GetDataPresent(typeof(StageTarget[])) || data.GetDataPresent(typeof(StageTarget));

    private static StageTarget[]? GetStageTargets(IDataObject data)
    {
        if (data.GetDataPresent(typeof(StageTarget[]))
            && data.GetData(typeof(StageTarget[])) is StageTarget[] arr)
            return arr;
        if (data.GetDataPresent(typeof(StageTarget))
            && data.GetData(typeof(StageTarget)) is StageTarget one)
            return new[] { one };
        return null;
    }

    private static ListBoxItem? FindListBoxItem(DependencyObject? src, ListBox lb)
    {
        while (src != null && src is not ListBoxItem && src != lb)
            src = VisualTreeHelper.GetParent(src);
        return src as ListBoxItem;
    }
}
