using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    public MainWindow(MainViewModel vm) : this()
    {
        DataContext = vm;
        vm.ShowWindow = n => ShowTool(n);
        vm.CloseWindow = CloseTool;
        vm.ShowSolveProgress = ShowSolveProgress;
        vm.HideSolveProgress = HideSolveProgress;
        vm.AskMaterial = ShowMaterialEditor;
        vm.AskSection = ShowSectionEditor;
        vm.AskLineProp = ShowLineProp;
        vm.AskFaceProp = ShowFaceProp;
        vm.AskSizeControl = ShowSizeControl;
        vm.AskAnalysisCase = ShowAnalysisCase;
        vm.AskNewProject = ShowNewProject;
        vm.Post.CaptureViewport = path => WindowCapture.SaveElement(ViewportView, path);
    }

    private readonly Dictionary<string, Window> _tools = new();
    private SolveProgressWindow? _solveProgress;


    /// <summary>关闭主窗：有未保存改动时提示保存/放弃/取消。</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm && !vm.ConfirmClose())
            e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.ReleaseProjectLock();
        base.OnClosed(e);
    }


    /// <summary>已下线的工具窗键：脚本/--open-windows 只记日志，不创建窗口。</summary>
    private static bool IsRemovedTool(string name) => name is "geom" or "dxf" or "struct";

    /// <summary>非模态工具窗口（每种一个实例，关闭后再开重建；记住位置）。</summary>
    public Window? ShowTool(string name)
    {
        if (IsRemovedTool(name))
        {
            if (DataContext is MainViewModel vm)
            {
                var msg = name switch
                {
                    "geom" => Loc.Get("Geom.Info.NoFullWindow"),
                    "dxf" => Loc.Get("Dxf.Info.NoLayerWindow"),
                    _ => Loc.Get("Struct.Info.NoWorkbench"),
                };
                vm.AppendLog($"[tool] {name}: {msg}");
            }
            return null;
        }
        if (!_tools.TryGetValue(name, out var w) || !w.IsLoaded && w.Tag is "closed")
        {
            var vm = (MainViewModel)DataContext;
            w = name switch
            {
                "post" => new PostWindow { DataContext = vm.Post },
                "mesh" => new MeshWindow { DataContext = vm.MeshTool },
                "stage" => new StageWindow { DataContext = vm.StageTool },
            "stage-set" => new StageSetWindow { DataContext = vm.StageSetTool },
                "analysis" => new AnalysisWindow { DataContext = vm.AnalysisTool },
                "material" => new MaterialWindow { DataContext = vm },
                "props" => new PropertyWindow { DataContext = vm },
                "boundary" => new BoundaryWindow { DataContext = vm },
                "bound-disp" => new DisplacementWindow { DataContext = vm },
                "bound-spring" => new NodeSpringWindow { DataContext = vm },
                "bound-line-spring" => new LineSpringWindow { DataContext = vm },
                "bound-nodal-head" => new NodalHeadWindow { DataContext = vm },
                "bound-seepage-face" => new SeepageFaceWindow { DataContext = vm },
                "load" => new LoadWindow { DataContext = vm },
                "draw-geom" => new DrawGeomWindow { DataContext = vm.GeometryTool },
                "face" => new FaceWindow { DataContext = vm.FaceTool },
                "split-face" => new SplitFaceWindow { DataContext = vm.SplitFaceTool },
                _ => throw new ArgumentException(name)
            };
            w.Owner = this;
            PlaceTool(w, name);
            _tools[name] = w;
            w.Show();
        }
        // 六种边界小窗互斥：打开其一则关闭其余，避免共用 BoundDialogMode 串窗
        if (MainViewModel.IsBoundToolKey(name))
        {
            foreach (var other in MainViewModel.BoundToolKeys)
            {
                if (other == name) continue;
                if (_tools.TryGetValue(other, out var ow) && ow is { IsLoaded: true })
                {
                    try { ow.Close(); } catch { /* ignore */ }
                }
            }
        }
        // 脚本/直接 ShowWindow("stage") 也进入编辑上下文（OpenStageWindow 已先 Enter）
        if (name == "stage" && DataContext is MainViewModel enterStageVm)
            enterStageVm.EnterStageEditContext();
        w.Activate();
        return w;
    }

    /// <summary>关闭已登记的非模态工具窗（若不存在则忽略）。</summary>
    public void CloseTool(string name)
    {
        if (!_tools.TryGetValue(name, out var w)) return;
        try { if (w.IsLoaded) w.Close(); } catch { /* ignore */ }
        _tools.Remove(name);
    }

    /// <summary>求解/剖分进度弹窗（非模态，可点「结束计算」）。</summary>
    private void ShowSolveProgress()
    {
        if (_solveProgress is { IsLoaded: true })
        {
            _solveProgress.Activate();
            return;
        }
        _solveProgress = new SolveProgressWindow
        {
            Owner = this,
            DataContext = DataContext
        };
        _solveProgress.Closed += (_, _) => _solveProgress = null;
        _solveProgress.Show();
    }

    private void HideSolveProgress()
    {
        var w = _solveProgress;
        _solveProgress = null;
        if (w == null) return;
        // IsBusy 已在 finally 中置 false，Closing 不会再次 Cancel
        try { if (w.IsLoaded) w.Close(); } catch { /* ignore */ }
    }

    /// <summary>贴主窗左上角的水平内边距。边界小窗与几何小窗共用。</summary>
    internal const double SideToolMargin = 8;

    /// <summary>贴主窗左上角时让开标题栏的下移。边界小窗与几何小窗共用。</summary>
    internal const double SideToolTop = 72;

    /// <summary>几何生成类、属性列表、尺寸控制与边界/荷载小窗：默认贴主窗左上角，避免挡视口中央。</summary>
    private static bool IsGeomSideTool(string name) =>
        MainViewModel.IsBoundToolKey(name)
        || name is "draw-geom" or "face" or "split-face" or "props" or "size-ctrl" or "load" or "material" or "mesh";

    /// <summary>紧凑参数/列表小窗：只恢复位置，不恢复宽高（避免 RecentStore 把 MIDAS 小窗拉到 700-1000）。</summary>
    private static bool IsCompactTool(string name) =>
        MainViewModel.IsBoundToolKey(name)
        || name is "material" or "props" or "load" or "mesh" or "size-ctrl"
            or "draw-geom" or "face" or "split-face" or "analysis";

    /// <summary>边界小窗一律贴左上角；其它窗恢复已记位置，无记忆时几何窗靠左。关闭时写入 recent.json。</summary>
    private void PlaceTool(Window w, string name)
    {
        // 六种边界小窗不读上次记住的位置，避免总页时期留下的居中坐标。
        if (MainViewModel.IsBoundToolKey(name))
            PlaceGeomLeft(w);
        else if (RecentStore.TryWindow(name, out var l, out var t, out var wd, out var h))
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = l;
            w.Top = t;
            if (!IsCompactTool(name))
            {
                w.Width = wd;
                w.Height = h;
            }
        }
        else if (IsGeomSideTool(name))
            PlaceGeomLeft(w);
        w.Closed += (_, _) =>
        {
            var r = w.RestoreBounds;
            if (r.Width >= 80 && r.Height >= 80)
                RecentStore.SaveWindow(name, r.Left, r.Top, r.Width, r.Height);
            else
                RecentStore.SaveWindow(name, w.Left, w.Top, w.Width, w.Height);
            w.Tag = "closed";
            _tools.Remove(name);
            // 关窗即结束该窗发起的视口拾取，避免残留回调在之后的点选中改写约束/荷载目标
            if ((MainViewModel.IsBoundToolKey(name) || name is "load" or "material" or "props") && DataContext is MainViewModel mvm)
            {
                // 边界窗按工具键认领会话：认领到就丢弃工作副本（不合并、不删已入库行）；
                // 工具键对不上（刚换了窗）不动新会话。必须先于清 mode 完成。
                mvm.DiscardDialogSessionOnClose(name);
                mvm.EndPick();
                // 清除粘滞对话框模式，避免之后模型树删材料等走 ApplyEdits 误判 boundOrLoad
                if (MainViewModel.ClosedBoundToolOwnsMode(name, mvm.BoundDialogMode))
                    mvm.BoundDialogMode = null;
                if (name == "load")
                    mvm.LoadDialogMode = null;
            }
            // 关闭施工阶段编辑窗：清除 StageActive* 粘滞过滤，其它界面只受树 Hidden* 控制
            if (name == "stage" && DataContext is MainViewModel stageVm)
            {
                stageVm.CommitStageEdits();
                stageVm.LeaveStageEditContext();
            }
        };
    }

    /// <summary>贴主窗左侧（左缘内侧），Owner 已设；避免偏右挡视口中央。</summary>
    private void PlaceGeomLeft(Window w)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        // 原先 Left+288+8 偏右；几何小窗与边界小窗改为贴主窗左上角（与左栏重叠亦可）
        if (IsLoaded)
        {
            w.Left = Left + SideToolMargin;
            w.Top = Top + SideToolTop;
        }
        else
        {
            w.Left = SideToolMargin;
            w.Top = SideToolTop;
        }
        if (w.Width <= 0 || double.IsNaN(w.Width)) w.Width = 340;
    }

    public Window? Tool(string name) => _tools.GetValueOrDefault(name);

    private bool? ShowNewProject(NewProjectViewModel editor)
    {
        var dlg = new NewProjectWindow { DataContext = editor, Owner = this };
        return dlg.ShowDialog();
    }

    private bool? ShowMaterialEditor(MaterialEditorViewModel editor)
    {
        var dlg = new MaterialEditorWindow { DataContext = editor, Owner = this };
        return dlg.ShowDialog();
    }

    private bool? ShowSectionEditor(SectionEditorViewModel editor)
    {
        var dlg = new SectionEditorWindow { DataContext = editor, Owner = this };
        return dlg.ShowDialog();
    }

    private bool? ShowLineProp(LinePropEditorViewModel editor)
    {
        var dlg = new LinePropWindow { DataContext = editor, Owner = this };
        return dlg.ShowDialog();
    }

    private bool? ShowFaceProp(FacePropEditorViewModel editor)
    {
        var dlg = new FacePropWindow { DataContext = editor, Owner = this };
        return dlg.ShowDialog();
    }

    private bool? ShowSizeControl(SizeControlEditorViewModel editor)
    {
        // 非模态：与生成面/分割面一致，避免 ShowDialog 禁用主窗导致无法在视口选线
        if (_tools.TryGetValue("size-ctrl", out var existing) && existing.IsLoaded)
            existing.Close();
        var dlg = new SizeControlWindow { DataContext = editor, Owner = this };
        PlaceTool(dlg, "size-ctrl");
        _tools["size-ctrl"] = dlg;
        dlg.Show();
        return null;
    }

    /// <summary>添加/修改分析工况（模态）。靠主窗右侧，左侧模型区能看到激活组预览。适用在对话框内写回，确认关闭。</summary>
    private bool? ShowAnalysisCase(AnalysisCaseEditorViewModel editor)
    {
        var dlg = new AnalysisCaseWindow { DataContext = editor, Owner = this };
        PlaceBesideModel(dlg);
        return dlg.ShowDialog();
    }

    /// <summary>把分析工况窗放在主窗右侧，避免挡住正在按激活组刷新的模型。</summary>
    private void PlaceBesideModel(Window dlg)
    {
        dlg.WindowStartupLocation = WindowStartupLocation.Manual;
        var w = double.IsNaN(dlg.Width) || dlg.Width <= 0 ? 880 : dlg.Width;
        dlg.Left = Left + Math.Max(0, ActualWidth - w - 16);
        dlg.Top = Top + 36;
        if (dlg.Top < 0) dlg.Top = 0;
    }

    /// <summary>命令行空格 = 回车（重复上一条或结束当前绘制）。其它输入框仍插入空格。</summary>
    private void CommandBox_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space) return;
        if (DataContext is MainViewModel vm)
            vm.Drawing.EnterCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>视口有焦点时，空格同样重复上一条命令。</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && ProjectSaveHotkey.IsSaveGesture(e) && ProjectSaveHotkey.TrySave())
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F2 && DataContext is MainViewModel vmF2
            && vmF2.SelectedNode is { } sn
            && sn.Category is "geomgroup" or "meshgroup"
            && sn.Payload is string)
        {
            vmF2.RenameGroupFromTreeCommand.Execute(sn);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Space && Keyboard.FocusedElement is not TextBox
            && DataContext is MainViewModel vm)
        {
            vm.Drawing.EnterCommand.Execute(null);
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    // TreeView.SelectedItem 不可双向绑定：最小连接代码
    private void TreeView_OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MainViewModel vm && e.NewValue is TreeNodeViewModel node)
            vm.SelectedNode = node;
    }

    /// <summary>工程树双击：转发给 VM，由类别决定打开哪个编辑窗口。</summary>
    private void TreeItem_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TreeViewItem item || item.DataContext is not TreeNodeViewModel node) return;
        if (!IsHitOnThisItem(item, e.OriginalSource as DependencyObject)) return;
        if (DataContext is not MainViewModel vm) return;
        vm.EditNodeCommand.Execute(node);
        e.Handled = true;
    }

    /// <summary>工程树右键：显隐、重命名、赋材料/组、退出组、解散组、删除。</summary>
    private void TreeItem_OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TreeViewItem item || item.DataContext is not TreeNodeViewModel node) return;
        if (!IsHitOnThisItem(item, e.OriginalSource as DependencyObject)) return;
        if (DataContext is not MainViewModel vm) return;
        item.IsSelected = true;
        var menu = new ContextMenu();
        if (node.CanToggleVisibility)
        {
            var mi = new MenuItem { Header = node.VisibilityMenuHeader };
            mi.Click += (_, _) => vm.ToggleNodeVisibilityCommand.Execute(node);
            menu.Items.Add(mi);
        }
        if (node.Category is ("geomgroup" or "meshgroup") && node.Payload is string)
        {
            var rename = new MenuItem { Header = Loc.Get("Tree.Rename") };
            rename.Click += (_, _) => vm.RenameGroupFromTreeCommand.Execute(node);
            menu.Items.Add(rename);
        }
        if (node.Category == "meshgroup" && node.Payload is string)
        {
            var assign = new MenuItem { Header = Loc.Get("Tree.AssignGroup") };
            assign.Click += (_, _) => vm.AssignGroupFromTreeCommand.Execute(node);
            menu.Items.Add(assign);
            var dissolve = new MenuItem { Header = Loc.Get("Tree.DissolveGroup") };
            dissolve.Click += (_, _) => vm.DissolveGroupFromTreeCommand.Execute(node);
            menu.Items.Add(dissolve);
        }
        if (node.Category == "region" && node.Payload is RegionModel r && !string.IsNullOrWhiteSpace(r.MeshGroup))
        {
            var mi = new MenuItem { Header = Loc.Get("Tree.RemoveGroup") };
            mi.Click += (_, _) => vm.RemoveGroupFromTreeCommand.Execute(node);
            menu.Items.Add(mi);
        }
        if (vm.Drawing.SelectedRegions.Count > 0 && node.Category is "meshgroup" or "region")
        {
            var mi = new MenuItem { Header = Loc.Get("Tree.UngroupSel") };
            mi.Click += (_, _) => vm.Drawing.UngroupFacesCommand.Execute(null);
            menu.Items.Add(mi);
        }
        if (node.Payload is StageSetModel)
        {
            var modifyStages = new MenuItem { Header = Loc.Get("Tree.ModifyStages") };
            modifyStages.Click += (_, _) => vm.EditNodeCommand.Execute(node);
            menu.Items.Insert(0, modifyStages);
        }
        if (vm.SideTreeTabIndex == SideTreeLayers.Analysis || node.Category == "acase")
        {
            var addCase = new MenuItem { Header = Loc.Get("AnalysisCase.New") };
            addCase.Click += (_, _) => vm.NewAnalysisCaseCommand.Execute(null);
            menu.Items.Insert(0, addCase);
            if (node.Payload is AnalysisCaseModel)
            {
                var editCase = new MenuItem { Header = Loc.Get("AnalysisCase.Edit") };
                editCase.Click += (_, _) => vm.EditAnalysisCaseCommand.Execute(node);
                menu.Items.Insert(1, editCase);
                var solveCase = new MenuItem { Header = Loc.Get("Tree.SolveCase") };
                solveCase.Click += async (_, _) => await vm.SolveTreeCaseCommand.ExecuteAsync(node);
                menu.Items.Insert(0, solveCase);
            }
        }
        if (MainViewModel.CanDeleteFromTree(node))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var del = new MenuItem { Header = Loc.Get("Common.Delete") };
            del.Click += (_, _) => vm.DeleteFromTreeCommand.Execute(node);
            menu.Items.Add(del);
        }
        if (menu.Items.Count == 0) return;
        item.ContextMenu = menu;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static bool IsHitOnThisItem(TreeViewItem item, DependencyObject? src)
    {
        while (src != null && src != item)
        {
            if (src is TreeViewItem) return false;
            src = VisualTreeHelper.GetParent(src);
        }
        return src == item;
    }

    private void Log_TextChanged(object sender, TextChangedEventArgs e) => ((TextBox)sender).ScrollToEnd();

    private void Props_OnBeginningEdit(object sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.Item is PropertyItemViewModel { IsReadOnly: true }) e.Cancel = true;
    }

    private void Props_OnCellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || e.Row.Item is not PropertyItemViewModel p || p.IsReadOnly) return;
        if (FindVisualChild<TextBox>(e.EditingElement) is { } tb) p.Value = tb.Text;
        else if (FindVisualChild<ComboBox>(e.EditingElement) is { } cb && cb.SelectedValue is string s) p.Value = s;
        if (p.Key is string key) p.Commit?.Invoke(key, p.Value);
    }

    private static T? FindVisualChild<T>(DependencyObject? parent) where T : DependencyObject
    {
        if (parent == null) return null;
        if (parent is T hit) return hit;
        var n = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < n; i++)
        {
            var found = FindVisualChild<T>(VisualTreeHelper.GetChild(parent, i));
            if (found != null) return found;
        }
        return null;
    }
}

