using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>
/// MIDAS 式「生成面」对话框：仅「选择线」路径——选择线按钮、误差、几何组、适用/确认/取消。
/// 框选大矩形含小矩形/圆时由 FaceFinder 自动挖孔；生成结果走 Drawing.FacesFromSelection。
/// </summary>
public partial class FaceToolViewModel : ToolViewModel
{
    public sealed record MethodOption(string Key, string LabelKey)
    {
        public override string ToString() => Loc.Get(LabelKey);
    }

    public IReadOnlyList<MethodOption> Methods { get; } = new MethodOption[]
    {
        new("select-lines", "Face.Dlg.Method.SelectLines")
    };

    [ObservableProperty] private MethodOption _method;
    [ObservableProperty] private string _tolerance = "0.000001";
    [ObservableProperty] private string _geomGroup = GeomGroups.Default;
    [ObservableProperty] private string _message = "";
    public List<string> GeomGroupChoices { get; } = new() { GeomGroups.Default };

    public Action? RequestClose { get; set; }

    public string WindowTitle => Loc.Get("Face.Dlg.Title");

    /// <summary>当前已选线数（绑定刷新）。</summary>
    public int SelectedLineCount => Drawing.Selection.Count;

    public string SelectionSummary => Loc.Get("Face.Dlg.SelCount", SelectedLineCount);

    public FaceToolViewModel(MainViewModel main) : base(main)
    {
        _method = Methods[0];
        Message = Loc.Get("Face.Dlg.Hint");
    }

    public void BeginInteractive()
    {
        EnsureGeomGroup();
        Drawing.FaceDeferGenerate = true;
        ApplyToleranceToDrawing();
        Drawing.FaceGeomGroup = string.IsNullOrWhiteSpace(GeomGroup) ? null : GeomGroup.Trim();
        RefreshSelection();
    }

    public void EndInteractive()
    {
        Drawing.FaceDeferGenerate = false;
        if (Drawing.Tool == DrawTool.Face)
            Drawing.Tool = DrawTool.Select;
    }

    private void EnsureGeomGroup()
    {
        GeomGroupChoices.Clear();
        if (Main.Project != null)
            foreach (var n in GeomGroups.Names(Main.Project))
                GeomGroupChoices.Add(n);
        if (GeomGroupChoices.Count == 0) GeomGroupChoices.Add(GeomGroups.Default);
        if (string.IsNullOrWhiteSpace(GeomGroup) || !GeomGroupChoices.Contains(GeomGroup))
            GeomGroup = GeomGroupChoices[0];
        OnPropertyChanged(nameof(GeomGroupChoices));
    }

    private void ApplyToleranceToDrawing()
    {
        if (double.TryParse(Tolerance.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && t >= 0)
        {
            Drawing.FaceTolerance = t;
            return;
        }
        Drawing.FaceTolerance = 1e-6;
        // 非法/负数：回退默认并提示（不再静默）
        Message = Loc.Get("Face.Dlg.ToleranceInvalid", Tolerance);
    }

    public void RefreshSelection()
    {
        OnPropertyChanged(nameof(SelectedLineCount));
        OnPropertyChanged(nameof(SelectionSummary));
    }

    /// <summary>选择线：进入 Face 工具，框选/点选只积累选择。</summary>
    [RelayCommand]
    private void SelectLines()
    {
        Drawing.FaceDeferGenerate = true;
        Drawing.SelectionFilter = SelectionFilterKind.Line;
        Drawing.Tool = DrawTool.Face;
        ApplyToleranceToDrawing();
        Drawing.FaceGeomGroup = string.IsNullOrWhiteSpace(GeomGroup) ? null : GeomGroup.Trim();
        Message = Loc.Get("Face.Dlg.SelectPrompt");
        RefreshSelection();
    }

    [RelayCommand]
    private void Apply()
    {
        if (TryGenerate())
            RefreshSelection();
    }

    [RelayCommand]
    private void Confirm()
    {
        if (TryGenerate())
            RequestClose?.Invoke();
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke();

    private bool TryGenerate()
    {
        RefreshSelection();
        if (Drawing.Selection.Count == 0)
        {
            Message = Loc.Get("Face.NoSel");
            return false;
        }
        ApplyToleranceToDrawing();
        Drawing.FaceGeomGroup = string.IsNullOrWhiteSpace(GeomGroup) ? null : GeomGroup.Trim();
        if (!string.IsNullOrWhiteSpace(GeomGroup) && !GeomGroupChoices.Contains(GeomGroup.Trim()))
        {
            GeomGroupChoices.Add(GeomGroup.Trim());
            OnPropertyChanged(nameof(GeomGroupChoices));
        }
        Drawing.FacesFromSelection();
        Message = string.IsNullOrEmpty(Drawing.LastMessage) ? Loc.Get("Face.Dlg.Hint") : Drawing.LastMessage;
        var ok = Drawing.LastFaceReport is { } r && (r.Created > 0 || r.HolesAdded > 0 || r.SplitEdges > 0);
        RefreshSelection();
        return ok;
    }
}
