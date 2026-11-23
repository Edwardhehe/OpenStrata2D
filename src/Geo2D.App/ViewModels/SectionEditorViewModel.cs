using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

public sealed record SectionKindChoice(string Id, string Label);

/// <summary>
/// 截面规格对话框。确定前只改草稿；<see cref="TryWrite"/> 成功才写回截面，并按规格重算 A、I。取消不写。
/// </summary>
public partial class SectionEditorViewModel : ObservableObject
{
    public bool IsNew { get; }
    public string Title { get; }
    public IReadOnlyList<SectionKindChoice> Kinds { get; }

    [ObservableProperty] private SectionKindChoice? _kind;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _diameter = "";
    [ObservableProperty] private string _thickness = "";
    [ObservableProperty] private string _spacing = "";
    [ObservableProperty] private string _width = "";
    [ObservableProperty] private string _height = "";
    [ObservableProperty] private string _areaInput = "";
    [ObservableProperty] private string _areaText = "—";
    [ObservableProperty] private string _inertiaText = "—";
    [ObservableProperty] private string _singleText = "";
    [ObservableProperty] private string _error = "";

    public SectionLibrary.SectionProps? Preview { get; private set; }

    /// <summary>校验通过并请求关闭后为 true。取消保持 false，调用方不得写入。</summary>
    public bool Accepted { get; private set; }

    public event Action<bool>? CloseRequested;

    private double _keptInertia;

    public bool ShowDiameter => Kind?.Id is SectionLibrary.Pile or SectionLibrary.Pipe or SectionLibrary.Circle;
    public bool ShowThickness => Kind?.Id is SectionLibrary.Wall or SectionLibrary.Pipe;
    public bool ShowSpacing => Kind?.Id is SectionLibrary.Pile or SectionLibrary.Pipe;
    public bool ShowRect => Kind?.Id == SectionLibrary.Rect;
    public bool ShowArea => Kind?.Id == SectionLibrary.Area;
    public string DiameterLabel => Kind?.Id == SectionLibrary.Pipe ? Loc.Get("Sec.DOut") : Loc.Get("Sec.D");
    public string ThicknessLabel => Kind?.Id == SectionLibrary.Pipe ? Loc.Get("Sec.TWall") : Loc.Get("Sec.T");
    public string AreaCaption => Kind?.Id is SectionLibrary.Rect or SectionLibrary.Area or SectionLibrary.Circle ? Loc.Get("Sec.ASect") : Loc.Get("Sec.APerM");
    public string InertiaCaption => Kind?.Id is SectionLibrary.Rect or SectionLibrary.Area or SectionLibrary.Circle ? Loc.Get("Sec.ISect") : Loc.Get("Sec.IPerM");
    public string Formula => SectionLibrary.Formula(Kind?.Id ?? "");

    private SectionEditorViewModel(bool isNew, bool includeArea, string title)
    {
        IsNew = isNew;
        Title = title;
        var kinds = new List<SectionKindChoice>
        {
            new(SectionLibrary.Pile, Loc.Get("Sec.Pile")),
            new(SectionLibrary.Wall, Loc.Get("Sec.Wall")),
            new(SectionLibrary.Pipe, Loc.Get("Sec.Pipe")),
            new(SectionLibrary.Rect, Loc.Get("Sec.Rect")),
            new(SectionLibrary.Circle, Loc.Get("Sec.Circle"))
        };
        if (includeArea) kinds.Add(new(SectionLibrary.Area, Loc.Get("Sec.AreaExisting")));
        Kinds = kinds;
    }

    public static SectionEditorViewModel Create(int ordinal)
    {
        var vm = new SectionEditorViewModel(true, false, Loc.Get("Sec.New"));
        vm.Kind = vm.Kinds[0];
        vm.Name = Loc.Get("Sec.NewPileName", ordinal);
        vm.Diameter = "0.8";
        vm.Thickness = "0.8";
        vm.Spacing = "1.2";
        vm.Width = "0.4";
        vm.Height = "0.6";
        vm.Recalc();
        return vm;
    }

    public static SectionEditorViewModel Edit(StructSection s)
    {
        var vm = new SectionEditorViewModel(false, s.Type == SectionLibrary.Area, Loc.Get("Sec.Edit"))
        {
            Name = s.Name,
            Diameter = Fmt(s.D),
            Thickness = Fmt(s.T),
            Spacing = Fmt(s.Spacing),
            Width = Fmt(s.B),
            Height = Fmt(s.H),
            AreaInput = Fmt(s.A),
            _keptInertia = s.I
        };
        vm.Kind = vm.Kinds.FirstOrDefault(k => k.Id == s.Type) ?? vm.Kinds[0];
        vm.Recalc();
        return vm;
    }

    public static bool ShouldCommit(bool? dialogResult, SectionEditorViewModel editor) =>
        dialogResult == true && editor.Accepted;

    partial void OnKindChanged(SectionKindChoice? value)
    {
        NotifyChrome();
        if (IsNew && value?.Id == SectionLibrary.Pipe)
        {
            if (Thickness is "0.8" or "") Thickness = "0.016";
            if (Diameter is "" or "0.8") Diameter = "0.609";
            if (Spacing is "1.2" or "") Spacing = "6";
        }
        Recalc();
    }

    partial void OnNameChanged(string value) => Recalc();
    partial void OnDiameterChanged(string value) => Recalc();
    partial void OnThicknessChanged(string value) => Recalc();
    partial void OnSpacingChanged(string value) => Recalc();
    partial void OnWidthChanged(string value) => Recalc();
    partial void OnHeightChanged(string value) => Recalc();
    partial void OnAreaInputChanged(string value) => Recalc();

    [RelayCommand]
    private void Accept()
    {
        if (!Validate(out var error))
        {
            Error = error;
            return;
        }
        Error = "";
        Accepted = true;
        CloseRequested?.Invoke(true);
    }

    /// <summary>把已通过校验的草稿写入截面，并重算 A、I。失败时不改 <paramref name="target"/>。</summary>
    public bool TryWrite(StructSection target)
    {
        if (!Validate(out var error) || Preview is not { } props || Kind == null)
        {
            Error = error;
            return false;
        }
        var type = Kind.Id;
        target.Name = Name.Trim();
        target.Type = type;
        target.D = type is SectionLibrary.Pile or SectionLibrary.Pipe or SectionLibrary.Circle ? Num(Diameter) : null;
        target.T = type is SectionLibrary.Wall or SectionLibrary.Pipe ? Num(Thickness) : null;
        target.B = type == SectionLibrary.Rect ? Num(Width) : null;
        target.H = type == SectionLibrary.Rect ? Num(Height) : null;
        target.Spacing = type is SectionLibrary.Pile or SectionLibrary.Pipe ? Num(Spacing) : 1;
        if (type == SectionLibrary.Area)
        {
            target.A = props.ASingle;
            target.I = _keptInertia;
            target.PerMeter = false;
        }
        else
            SectionLibrary.Apply(target, props);
        return true;
    }

    public bool Validate(out string error)
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            error = Loc.Get("Sec.NeedName");
            return false;
        }
        if (Kind == null)
        {
            error = Loc.Get("Sec.NeedKind");
            return false;
        }
        if (!SectionLibrary.TryCompute(Kind.Id, Opt(Diameter), Opt(Thickness), Opt(Width), Opt(Height),
                Opt(Spacing) ?? 0, Opt(AreaInput), Kind.Id == SectionLibrary.Area ? _keptInertia : null, out _, out error))
            return false;
        error = "";
        return true;
    }

    private void Recalc()
    {
        NotifyChrome();
        if (Kind == null || !SectionLibrary.TryCompute(Kind.Id, Opt(Diameter), Opt(Thickness), Opt(Width), Opt(Height),
                Opt(Spacing) ?? 0, Opt(AreaInput), Kind.Id == SectionLibrary.Area ? _keptInertia : null, out var props, out _))
        {
            Preview = null;
            AreaText = "—";
            InertiaText = "—";
            SingleText = "";
            return;
        }
        Preview = props;
        var showPer = Kind.Id is SectionLibrary.Pile or SectionLibrary.Wall or SectionLibrary.Pipe;
        AreaText = (showPer ? props.APerMeter : props.ASingle).ToString("0.########", CultureInfo.InvariantCulture);
        InertiaText = (showPer ? props.IPerMeter : props.ISingle).ToString("0.########", CultureInfo.InvariantCulture);
        SingleText = showPer
            ? Loc.Get("Sec.Single", props.ASingle.ToString("0.########", CultureInfo.InvariantCulture), props.ISingle.ToString("0.########", CultureInfo.InvariantCulture))
            : Loc.Get("Sec.Single.Rect");
        if (Kind.Id == SectionLibrary.Area)
            SingleText = Loc.Get("Sec.Single.Area", _keptInertia.ToString("0.########", CultureInfo.InvariantCulture));
        else if (Kind.Id == SectionLibrary.Circle)
            SingleText = Loc.Get("Sec.Formula.Circle");
    }

    private void NotifyChrome()
    {
        OnPropertyChanged(nameof(ShowDiameter));
        OnPropertyChanged(nameof(ShowThickness));
        OnPropertyChanged(nameof(ShowSpacing));
        OnPropertyChanged(nameof(ShowRect));
        OnPropertyChanged(nameof(ShowArea));
        OnPropertyChanged(nameof(DiameterLabel));
        OnPropertyChanged(nameof(ThicknessLabel));
        OnPropertyChanged(nameof(AreaCaption));
        OnPropertyChanged(nameof(InertiaCaption));
        OnPropertyChanged(nameof(Formula));
    }

    private static string Fmt(double? v) => v is double x ? NumericText.Fmt(x) : "";
    private static double Num(string text) => Opt(text) ?? 0;
    private static double? Opt(string text) =>
        NumericText.TryParse(text, out var x) ? x : null;
}
