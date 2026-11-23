using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>
/// New-project dialog (analysis-settings style). Project name / user / description are all optional.
/// Model type is 2D only (no 3D; axisymmetric disabled). Force+length compose meta.units.
/// </summary>
public partial class NewProjectViewModel : ObservableObject
{
    public IReadOnlyList<string> ForceUnits { get; } = new[] { "N", "kN" };
    public IReadOnlyList<string> LengthUnits { get; } = new[] { "m", "mm" };

    [ObservableProperty] private string _projectName = "";
    [ObservableProperty] private string _userName = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private bool _model2D = true;
    [ObservableProperty] private bool _gravityY = true;
    [ObservableProperty] private string _forceUnit = "kN";
    [ObservableProperty] private string _lengthUnit = "m";
    [ObservableProperty] private string _gravity = "9.81";
    [ObservableProperty] private string _thickness = "1";
    [ObservableProperty] private string _gammaW = "9.81";
    [ObservableProperty] private string _error = "";

    public bool Accepted { get; private set; }
    public event Action<bool>? CloseRequested;

    public string StressUnit => UnitDisplay.StressOf(ForceUnit, LengthUnit);
    public string GravityUnitLabel => $"{LengthUnit}/s\u00b2";
    public string ThicknessUnitLabel => LengthUnit;
    public string GammaWUnitLabel => ForceUnit == "kN" ? "kN/m\u00b3" : "N/m\u00b3";
    public string UnitsKey => UnitDisplay.Compose(ForceUnit, LengthUnit);

    partial void OnForceUnitChanged(string value)
    {
        OnPropertyChanged(nameof(StressUnit));
        OnPropertyChanged(nameof(GammaWUnitLabel));
        OnPropertyChanged(nameof(UnitsKey));
    }

    partial void OnLengthUnitChanged(string value)
    {
        OnPropertyChanged(nameof(StressUnit));
        OnPropertyChanged(nameof(GravityUnitLabel));
        OnPropertyChanged(nameof(ThicknessUnitLabel));
        OnPropertyChanged(nameof(UnitsKey));
    }

    public static NewProjectViewModel Create() => new();

    public static bool ShouldCommit(bool? dialogResult, NewProjectViewModel vm) =>
        dialogResult == true && vm.Accepted;

    public string SuggestedFolderName()
    {
        var raw = (ProjectName ?? "").Trim();
        if (raw.Length == 0) return "NewOpenStrata2DProject";
        foreach (var c in Path.GetInvalidFileNameChars())
            raw = raw.Replace(c, '_');
        raw = raw.Trim().TrimEnd('.', ' ');
        return raw.Length == 0 ? "NewOpenStrata2DProject" : raw;
    }

    public bool Validate(out string error)
    {
        error = "";
        if (!TryPositive(Gravity, out _))
        {
            error = Loc.Get("NewProj.Err.G");
            return false;
        }
        if (!TryPositive(Thickness, out _))
        {
            error = Loc.Get("NewProj.Err.Thickness");
            return false;
        }
        if (!TryPositive(GammaW, out _))
        {
            error = Loc.Get("NewProj.Err.GammaW");
            return false;
        }
        if (!ForceUnits.Contains(ForceUnit) || !LengthUnits.Contains(LengthUnit))
        {
            error = Loc.Get("NewProj.Err.Units");
            return false;
        }
        return true;
    }

    /// <summary>Write dialog fields into project meta (overwrites CreateNew defaults). Empty strings are stored.</summary>
    public void ApplyTo(ProjectData project)
    {
        if (!Validate(out var err))
            throw new InvalidOperationException(err);
        TryPositive(Gravity, out var g);
        TryPositive(Thickness, out var th);
        TryPositive(GammaW, out var gw);
        // UI gamma_w is force/m3; store N/m3 to match loads.GammaW.
        var gammaSi = ForceUnit == "kN" ? gw * 1000 : gw;
        SetMeta(project, "units", UnitsKey);
        SetMeta(project, "g", Fmt(g));
        SetMeta(project, "description", Description?.Trim() ?? "");
        SetMeta(project, "project_name", ProjectName?.Trim() ?? "");
        SetMeta(project, "user_name", UserName?.Trim() ?? "");
        SetMeta(project, "thickness", Fmt(th));
        SetMeta(project, "model_type", "2d");
        SetMeta(project, "gravity_dir", "Y");
        SetMeta(project, "gamma_w", Fmt(gammaSi));
    }

    [RelayCommand]
    private void Accept()
    {
        if (!Validate(out var err))
        {
            Error = err;
            Accepted = false;
            return;
        }
        Error = "";
        Accepted = true;
        CloseRequested?.Invoke(true);
    }

    private static void SetMeta(ProjectData p, string key, string value)
    {
        var e = p.Meta.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));
        if (e == null) p.Meta.Add(new MetaEntry { Key = key, Value = value });
        else e.Value = value;
    }

    private static bool TryPositive(string? text, out double v) =>
        NumericText.TryParse(text, out v) && v > 0;

    private static string Fmt(double v) => NumericText.Fmt(v);
}
