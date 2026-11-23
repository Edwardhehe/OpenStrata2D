using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>
/// MIDAS 式「用线分割面」对话框：①选面 ②选切割线，适用/确认/取消。
/// 选择过滤器切换会清空另一类选择，故面/线 ID 在本 VM 内快照，Apply 时再写回 Drawing。
/// 实际切割走 Drawing.SplitFacesByLines / FaceService.SplitFacesByLines，不重复造轮子。
/// </summary>
public partial class SplitFaceToolViewModel : ToolViewModel
{
    private readonly HashSet<long> _faces = new();
    private readonly HashSet<long> _lines = new();
    private enum PickMode { Idle, Faces, Lines }
    private PickMode _mode = PickMode.Idle;

    [ObservableProperty] private string _message = "";
    public Action? RequestClose { get; set; }

    public string WindowTitle => Loc.Get("SplitFace.Dlg.Title");
    public int SelectedFaceCount => _faces.Count;
    public int SelectedLineCount => _lines.Count;
    public string FaceSummary => Loc.Get("SplitFace.Dlg.FaceCount", SelectedFaceCount);
    public string LineSummary => Loc.Get("SplitFace.Dlg.LineCount", SelectedLineCount);

    public SplitFaceToolViewModel(MainViewModel main) : base(main)
    {
        Message = Loc.Get("SplitFace.Dlg.Hint");
    }

    public void BeginInteractive()
    {
        // 打开时若视口已有选择，一并纳入（不破坏现有选择语义）
        SyncFromDrawing();
        Message = Loc.Get("SplitFace.Dlg.Hint");
        RefreshSummaries();
    }

    public void EndInteractive()
    {
        _mode = PickMode.Idle;
        if (Drawing.Tool == DrawTool.Select &&
            Drawing.SelectionFilter is SelectionFilterKind.Face or SelectionFilterKind.Line)
        {
            Drawing.SelectionFilter = SelectionFilterKind.All;
        }
    }

    /// <summary>视口点选/框选后可由外部调用，刷新当前步骤的快照。</summary>
    public void RefreshSelection()
    {
        if (_mode == PickMode.Faces)
        {
            _faces.Clear();
            foreach (var id in Drawing.SelectedRegions) _faces.Add(id);
        }
        else if (_mode == PickMode.Lines)
        {
            _lines.Clear();
            foreach (var id in Drawing.Selection) _lines.Add(id);
        }
        else
            SyncFromDrawing();
        RefreshSummaries();
    }

    private void SyncFromDrawing()
    {
        if (Drawing.SelectedRegions.Count > 0)
        {
            _faces.Clear();
            foreach (var id in Drawing.SelectedRegions) _faces.Add(id);
        }
        if (Drawing.Selection.Count > 0)
        {
            _lines.Clear();
            foreach (var id in Drawing.Selection) _lines.Add(id);
        }
    }

    private void RefreshSummaries()
    {
        OnPropertyChanged(nameof(SelectedFaceCount));
        OnPropertyChanged(nameof(SelectedLineCount));
        OnPropertyChanged(nameof(FaceSummary));
        OnPropertyChanged(nameof(LineSummary));
    }

    /// <summary>步骤①：选面（过滤器=面；快照已选线以免被过滤器清掉）。</summary>
    [RelayCommand]
    private void SelectFaces()
    {
        // 过滤器切换会清另一类选择 → 先把当前视口选择并入快照
        if (Drawing.Selection.Count > 0)
        {
            _lines.Clear();
            foreach (var id in Drawing.Selection) _lines.Add(id);
        }
        if (Drawing.SelectedRegions.Count > 0)
        {
            _faces.Clear();
            foreach (var id in Drawing.SelectedRegions) _faces.Add(id);
        }
        _mode = PickMode.Faces;
        Drawing.Tool = DrawTool.Select;
        Drawing.SelectionFilter = SelectionFilterKind.Face;
        Drawing.SelectedRegions.Clear();
        foreach (var id in _faces) Drawing.SelectedRegions.Add(id);
        Message = Loc.Get("SplitFace.Dlg.SelectFaces.Prompt");
        RefreshSummaries();
        Drawing.Invalidate();
    }

    /// <summary>步骤②：选切割线（过滤器=线；快照已选面以免被过滤器清掉）。</summary>
    [RelayCommand]
    private void SelectLines()
    {
        if (Drawing.SelectedRegions.Count > 0)
        {
            _faces.Clear();
            foreach (var id in Drawing.SelectedRegions) _faces.Add(id);
        }
        if (Drawing.Selection.Count > 0)
        {
            _lines.Clear();
            foreach (var id in Drawing.Selection) _lines.Add(id);
        }
        _mode = PickMode.Lines;
        Drawing.Tool = DrawTool.Select;
        Drawing.SelectionFilter = SelectionFilterKind.Line;
        Drawing.Selection.Clear();
        foreach (var id in _lines) Drawing.Selection.Add(id);
        Message = Loc.Get("SplitFace.Dlg.SelectLines.Prompt");
        RefreshSummaries();
        Drawing.Invalidate();
    }

    [RelayCommand]
    private void Apply()
    {
        if (TrySplit())
            RefreshSelection();
    }

    [RelayCommand]
    private void Confirm()
    {
        if (TrySplit())
            RequestClose?.Invoke();
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke();

    private bool TrySplit()
    {
        RefreshSelection();
        if (_lines.Count == 0)
        {
            Message = Loc.Get("Draw.NeedSplit");
            return false;
        }

        // 写回选择集后调用现有 SplitFacesByLines（面可选：有则只切这些面）
        Drawing.SelectionFilter = SelectionFilterKind.All;
        Drawing.Selection.Clear();
        foreach (var id in _lines) Drawing.Selection.Add(id);
        Drawing.SelectedRegions.Clear();
        foreach (var id in _faces) Drawing.SelectedRegions.Add(id);

        Drawing.SplitFacesByLines();
        Message = string.IsNullOrEmpty(Drawing.LastMessage) ? Loc.Get("SplitFace.Dlg.Hint") : Drawing.LastMessage;

        var ok = Drawing.LastFaceReport is { } r && r.Created > 0;
        if (ok)
        {
            _lines.Clear();
            _faces.Clear();
            // SplitFacesByLines 已清空选择；保持 Idle
            _mode = PickMode.Idle;
        }
        RefreshSummaries();
        return ok;
    }
}