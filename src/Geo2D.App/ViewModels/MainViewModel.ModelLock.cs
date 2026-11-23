using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Post;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>
/// 求解中锁模型 + 可取消；结果态锁模型看后处理；解锁回建模并隐藏后处理。
/// 对齐常见岩土软件（如 MIDAS GTS）交互。
/// </summary>
public partial class MainViewModel
{
    private CancellationTokenSource? _runCts;
    /// <summary>用户点了「结束计算」：无论是否已有结果，收尾时都保持模型解锁。</summary>
    private bool _endSolveUnlock;

    /// <summary>结果查看锁：求解成功后为 true；解锁后为 false。忙碌中亦不可编辑模型。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModelEditable))]
    [NotifyPropertyChangedFor(nameof(ShowPostUi))]
    [NotifyPropertyChangedFor(nameof(ShowModelLockUi))]
    [NotifyCanExecuteChangedFor(nameof(UnlockModelCommand), nameof(LockModelCommand), nameof(CancelSolveCommand))]
    [NotifyCanExecuteChangedFor(nameof(MeshCommand), nameof(SolveCommand))]
    private bool _isResultsLocked;

    /// <summary>本会话已有可查看的后处理结果（用于显示解锁/锁定按钮）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowModelLockUi))]
    [NotifyPropertyChangedFor(nameof(ShowPostUi))]
    [NotifyCanExecuteChangedFor(nameof(UnlockModelCommand), nameof(LockModelCommand))]
    private bool _hasResultSession;

    /// <summary>工程已就绪且未忙碌、未处结果锁：可编辑模型（几何/网格/边界等）。</summary>
    public bool IsModelEditable => IsProjectReady && !IsBusy && !IsResultsLocked;

    /// <summary>结果态显示后处理入口与视口云图相关 UI。</summary>
    public bool ShowPostUi => IsProjectReady && HasResultSession && IsResultsLocked && !IsBusy;

    /// <summary>有结果会话时在结果页显示「模型解锁 / 模型锁定」。</summary>
    public bool ShowModelLockUi => IsProjectReady && HasResultSession && !IsBusy;

    /// <summary>UI：弹出求解进度窗（非 Headless）。</summary>
    public Action? ShowSolveProgress { get; set; }

    /// <summary>UI：关闭求解进度窗。</summary>
    public Action? HideSolveProgress { get; set; }

    /// <summary>UI：关闭已打开的工具窗（如 post）。</summary>
    public Action<string>? CloseWindow { get; set; }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsModelEditable));
        OnPropertyChanged(nameof(ShowPostUi));
        OnPropertyChanged(nameof(ShowModelLockUi));
        CancelSolveCommand.NotifyCanExecuteChanged();
        UnlockModelCommand.NotifyCanExecuteChanged();
        LockModelCommand.NotifyCanExecuteChanged();
        if (!value)
            HideSolveProgress?.Invoke();
        NotifyDrawingEditCommands();
    }

    partial void OnIsResultsLockedChanged(bool value) => NotifyDrawingEditCommands();

    private bool CanCancelSolve() => IsBusy;

    /// <summary>结束计算：取消当前剖分/求解，并立刻解锁模型。有无已有结果都解锁。</summary>
    [RelayCommand(CanExecute = nameof(CanCancelSolve))]
    private void CancelSolve()
    {
        _endSolveUnlock = true;
        try { _runCts?.Cancel(); }
        catch { /* ignore */ }
        UnlockModel();
        AppendLog(Loc.Get("Status.SolveCancelled"));
    }

    private bool CanUnlockModel() => HasResultSession && IsResultsLocked && !IsBusy;

    /// <summary>解锁模型：可编辑；隐藏后处理（视口云图与后处理窗）。</summary>
    [RelayCommand(CanExecute = nameof(CanUnlockModel))]
    private void UnlockModel()
    {
        IsResultsLocked = false;
        if (_post != null)
        {
            _post.Active = false;
            _post.Pick = PostPick.None;
        }
        try { CloseWindow?.Invoke("post"); } catch { /* ignore */ }
        SideTreeTabIndex = SideTreeLayers.Model;
        if (WorkTabIndex == WorkTabLayers.Result)
            WorkTabIndex = WorkTabLayers.Geom;
        RefreshScene(fit: false);
        AppendLog(Loc.Get("Status.ModelUnlocked"));
        StatusText = Loc.Get("Status.ModelUnlocked");
        OnPropertyChanged(nameof(IsModelEditable));
        OnPropertyChanged(nameof(ShowPostUi));
        UnlockModelCommand.NotifyCanExecuteChanged();
        LockModelCommand.NotifyCanExecuteChanged();
    }

    private bool CanLockModel() => HasResultSession && !IsResultsLocked && !IsBusy;

    /// <summary>锁定模型：回到结果查看，不可编辑；显示后处理。</summary>
    [RelayCommand(CanExecute = nameof(CanLockModel))]
    private void LockModel()
    {
        EnterResultsLocked(activatePost: true);
        AppendLog(Loc.Get("Status.ModelLocked"));
        StatusText = Loc.Get("Status.ModelLocked");
    }

    /// <summary>进入结果锁：切换到结果页签并可选激活后处理。</summary>
    private void EnterResultsLocked(bool activatePost)
    {
        HasResultSession = true;
        IsResultsLocked = true;
        SideTreeTabIndex = SideTreeLayers.Results;
        WorkTabIndex = WorkTabLayers.Result;
        if (activatePost && Project != null)
        {
            if (Post.Data == null)
                LoadPostResults();
            if (Post.Data != null)
                Post.Active = true;
            RefreshScene(fit: false);
        }
        OnPropertyChanged(nameof(IsModelEditable));
        OnPropertyChanged(nameof(ShowPostUi));
        OnPropertyChanged(nameof(ShowModelLockUi));
        UnlockModelCommand.NotifyCanExecuteChanged();
        LockModelCommand.NotifyCanExecuteChanged();
    }

    /// <summary>测试辅助：直接标记结果会话并锁定（无需真求解）。</summary>
    public void TestEnterResultsLocked(bool activatePost = true) => EnterResultsLocked(activatePost);
}

