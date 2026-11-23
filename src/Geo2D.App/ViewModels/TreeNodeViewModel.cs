using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Media;
using System.Collections.ObjectModel;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

public partial class TreeNodeViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    private string _title = "";

    [ObservableProperty]
    private string _category = "";

    [ObservableProperty]
    private object? _payload;

    /// <summary>是否可右键显示/隐藏（几何、网格组、边界、荷载）。</summary>
    [ObservableProperty]
    private bool _canToggleVisibility;

    /// <summary>当前是否在视口中显示。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    [NotifyPropertyChangedFor(nameof(VisibilityMenuHeader))]
    private bool _isVisible = true;

    /// <summary>工程树是否展开。点/边默认收起，避免一打开就铺满。</summary>
    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>几何分支：单击只在视口选定，不打开编辑窗口。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TipText))]
    private bool _selectOnly;

    /// <summary>树节点标题（隐藏时加标记）。</summary>
    public string DisplayTitle => IsVisible ? Title : Title + Loc.Get("Common.Hidden");

    /// <summary>悬停说明：几何只选定，其余类别双击打开编辑窗口。</summary>
    public string TipText => SelectOnly ? Loc.Get("Main.Tree.SelectTip") : Loc.Get("Main.Tree.EditTip");

    /// <summary>右键菜单文案。</summary>
    public string VisibilityMenuHeader => IsVisible ? Loc.Get("Common.Hide") : Loc.Get("Common.Show");

    /// <summary>一维属性节点：是否显示“显示截面”勾选框。</summary>
    [ObservableProperty]
    private bool _canShowSection;

    /// <summary>一维属性节点：视口中按实际截面尺寸显示。</summary>
    [ObservableProperty]
    private bool _showSection;

    /// <summary>用户切换“显示截面”（节点, 新值）。</summary>
    public event Action<TreeNodeViewModel, bool>? SectionToggled;

    private bool _silentSection;

    /// <summary>程序回写勾选状态（如缺截面参数时撤销），不触发 SectionToggled。</summary>
    public void SetShowSectionSilently(bool value)
    {
        _silentSection = true;
        try { ShowSection = value; } finally { _silentSection = false; }
    }

    partial void OnShowSectionChanged(bool value)
    {
        if (!_silentSection) SectionToggled?.Invoke(this, value);
    }


    /// <summary>模型树色块（材料/属性/网格组）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSwatch))]
    private SolidColorBrush? _swatchBrush;

    public bool HasSwatch => SwatchBrush != null;

    /// <summary>几何组/网格组前显隐复选框。</summary>
    [ObservableProperty]
    private bool _showVisibilityCheck;

    private bool _silentVis;

    /// <summary>重建树时静默同步勾选，不触发显隐。</summary>
    public void SetVisibleSilently(bool value)
    {
        _silentVis = true;
        try { IsVisible = value; } finally { _silentVis = false; }
    }

    /// <summary>用户勾选/取消显隐。</summary>
    public event Action<TreeNodeViewModel, bool>? VisibilityCheckChanged;

    partial void OnIsVisibleChanged(bool value)
    {
        if (!_silentVis && ShowVisibilityCheck)
            VisibilityCheckChanged?.Invoke(this, value);
    }

    public string SectionTip => Loc.Get("Tree.ShowSection.Tip");

    public ObservableCollection<TreeNodeViewModel> Children { get; } = new();

    public TreeNodeViewModel() { }

    public TreeNodeViewModel(string title, string category, object? payload = null)
    {
        Title = title;
        Category = category;
        Payload = payload;
    }
}
