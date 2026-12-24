using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>属性列表中的一行。Dim 为 1d 或 2d。</summary>
public sealed class PropListItem
{
    public string Dim { get; init; } = "";
    public long Id { get; init; }
    /// <summary>类型列：1D / 2D。</summary>
    public string TypeText { get; init; } = "";
    /// <summary>子类型列：桁架 / 梁 / 平面应变。</summary>
    public string SubtypeText { get; init; } = "";
    /// <summary>兼容旧绑定（种类合并文案）。</summary>
    public string KindText { get; init; } = "";
    public string Name { get; init; } = "";
    public string MaterialName { get; init; } = "";
    public string Detail { get; init; } = "";
}

public partial class MainViewModel
{
    public ObservableCollection<PropListItem> PropItems { get; } = new();
    [ObservableProperty] private PropListItem? _selectedProp;

    /// <summary>模态一维属性对话框。</summary>
    public Func<LinePropEditorViewModel, bool?>? AskLineProp { get; set; }
    /// <summary>模态二维属性对话框。</summary>
    public Func<FacePropEditorViewModel, bool?>? AskFaceProp { get; set; }
    public Func<SizeControlEditorViewModel, bool?>? AskSizeControl { get; set; }

    /// <summary>按桁架、梁和二维属性重建列表。</summary>
    public void RefreshPropItems()
    {
        var keepDim = SelectedProp?.Dim;
        var keepId = SelectedProp?.Id;
        PropItems.Clear();
        if (Project == null) return;
        foreach (var t in StructTemplates.Where(t => t.Type is "strut" or "beam").OrderBy(t => t.Id))
        {
            var sec = Sections.FirstOrDefault(s => s.Id == t.SectionId);
            var mat = Materials.FirstOrDefault(m => m.Id == t.MaterialId);
            var detail = sec == null
                ? $"A={t.A:G4}  s={t.Spacing:G4}"
                : $"{sec.SpecText}   A={sec.A:G4} m²   I={sec.I:G4} m⁴   s={t.Spacing:G4} m";
            var subtype = t.Type == "beam" ? Loc.Get("Prop.Subtype.Beam") : Loc.Get("Prop.Subtype.Truss");
            var type1d = Loc.Get("Prop.Type.1D");
            PropItems.Add(new PropListItem
            {
                Dim = "1d",
                Id = t.Id,
                TypeText = type1d,
                SubtypeText = subtype,
                KindText = t.Type == "beam" ? Loc.Get("Prop.Dim.Beam") : Loc.Get("Prop.Dim.Truss"),
                Name = t.Name,
                MaterialName = mat?.Name ?? "",
                Detail = detail
            });
        }
        foreach (var f in FaceProps.OrderBy(f => f.Id))
        {
            var mat = Materials.FirstOrDefault(m => m.Id == f.MaterialId);
            var type2d = Loc.Get("Prop.Type.2D");
            var subtype = Loc.Get("Prop.Subtype.PlaneStrain");
            PropItems.Add(new PropListItem
            {
                Dim = "2d",
                Id = f.Id,
                TypeText = type2d,
                SubtypeText = subtype,
                KindText = Loc.Get("Prop.Dim.Face"),
                Name = f.Name,
                MaterialName = mat?.Name ?? "",
                Detail = mat == null ? "" : mat.Name
            });
        }
        SelectedProp = PropItems.FirstOrDefault(x => x.Dim == keepDim && x.Id == keepId) ?? PropItems.FirstOrDefault();
    }

    [RelayCommand]
    private void NewLineProp()
    {
        if (!EnsureProject()) return;
        var colorIndex = StructTemplates.Count(t => t.Type is "strut" or "beam");
        var editor = LinePropEditorViewModel.Create(Materials.ToList(), colorIndex);
        StructSection? sec = null;
        StructTemplate? tpl = null;
        void Commit(string verb)
        {
            if (!editor.TryExport(out var draftedSec, out var draftedTpl, out var error))
            {
                if (!Headless) MessageBox.Show(error, Loc.Get("App.Name"));
                return;
            }
            if (tpl == null)
            {
                sec = draftedSec;
                tpl = draftedTpl;
                sec.Id = NextId(Sections.Select(s => s.Id));
                tpl.Id = NextId(StructTemplates.Select(t => t.Id));
                tpl.SectionId = sec.Id;
                tpl.ColorHex = string.IsNullOrWhiteSpace(editor.ColorHex) ? ColorAssign.ToHex(ColorAssign.ByIndex(colorIndex)) : editor.ColorHex;
                tpl.Name = UniqueName(tpl.Name, StructTemplates.Select(t => t.Name));
                sec.Name = tpl.Name;
                Sections.Add(sec);
                StructTemplates.Add(tpl);
                editor.NotifyAssignedId(tpl.Id, colorIndex);
            }
            else
            {
                CopySection(sec!, draftedSec);
                sec!.Name = draftedTpl.Name;
                tpl.Name = draftedTpl.Name;
                tpl.Type = draftedTpl.Type;
                tpl.Element = draftedTpl.Element;
                tpl.A = draftedTpl.A;
                tpl.I = draftedTpl.I;
                tpl.Spacing = draftedTpl.Spacing;
                tpl.MaterialId = draftedTpl.MaterialId;
                tpl.E = draftedTpl.E;
                tpl.D = null;
                tpl.Interface = draftedTpl.Interface;
                if (draftedTpl.K is double springK) tpl.K = springK;
                tpl.ContactMu = draftedTpl.ContactMu;
                tpl.ContactKn = draftedTpl.ContactKn;
                tpl.ContactKt = draftedTpl.ContactKt;
                tpl.ContactIgnoreFrictionInit = draftedTpl.ContactIgnoreFrictionInit;
                tpl.ColorHex = string.IsNullOrWhiteSpace(editor.ColorHex) ? tpl.ColorHex : editor.ColorHex;
                PropertyListService.SyncLinePropMaterial(tpl, Materials);
            }
            ApplyEdits();
            RefreshPropItems();
            SelectedProp = PropItems.FirstOrDefault(x => x.Dim == "1d" && x.Id == tpl.Id);
            StatusText = Loc.Get("Prop.Apply.Done", verb, tpl.Name);
        }
        editor.ApplyRequested += () => Commit(Loc.Get("LineProp.Apply"));
        if (!LinePropEditorViewModel.ShouldCommit(AskLinePropDialog(editor), editor)) return;
        Commit(Loc.Get("Prop.Create1D"));
    }

    [RelayCommand]
    private void NewFaceProp()
    {
        if (!EnsureProject()) return;
        var soils = Materials.Where(SoilMaterial.IsSoil).ToList();
        var colorIndex = FaceProps.Count;
        var editor = FacePropEditorViewModel.Create(soils, FaceProps.Count + 1, colorIndex);
        FaceProp? prop = null;
        void Commit(string verb)
        {
            if (!editor.TryExport(out var name, out var mid, out var error))
            {
                if (!Headless) MessageBox.Show(error, Loc.Get("App.Name"));
                return;
            }
            if (prop == null)
            {
                prop = new FaceProp
                {
                    Id = NextId(FaceProps.Select(f => f.Id)),
                    Name = UniqueName(name, FaceProps.Select(f => f.Name)),
                    MaterialId = mid,
                    ColorHex = string.IsNullOrWhiteSpace(editor.ColorHex) ? ColorAssign.ToHex(ColorAssign.ByIndex(colorIndex)) : editor.ColorHex
                };
                FaceProps.Add(prop);
                editor.NotifyAssignedId(prop.Id, colorIndex);
            }
            else
            {
                prop.Name = UniqueName(name, FaceProps.Where(f => f.Id != prop.Id).Select(f => f.Name));
                prop.MaterialId = mid;
                if (!string.IsNullOrWhiteSpace(editor.ColorHex)) prop.ColorHex = editor.ColorHex;
                PropertyListService.CascadeFacePropMaterial(Regions, prop.Id, mid);
                if (Project != null)
                    PropertyListService.CascadeFacePropMaterial(Project, prop.Id, mid);
            }
            ApplyEdits();
            RefreshPropItems();
            SelectedProp = PropItems.FirstOrDefault(x => x.Dim == "2d" && x.Id == prop.Id);
            StatusText = Loc.Get("Prop.Apply.Done", verb, prop.Name);
        }
        editor.ApplyRequested += () => Commit(Loc.Get("FaceProp.Apply"));
        if (!FacePropEditorViewModel.ShouldCommit(AskFacePropDialog(editor), editor)) return;
        Commit(Loc.Get("Prop.Create2D"));
    }

    [RelayCommand]
    private void EditProp()
    {
        if (!EnsureProject() || !Pick(out var item)) return;
        if (item.Dim == "2d") EditFace(item.Id);
        else EditLine(item.Id);
    }

    [RelayCommand]
    private void CopyProp()
    {
        if (!EnsureProject() || !Pick(out var item)) return;
        if (item.Dim == "2d")
        {
            var f = FaceProps.FirstOrDefault(x => x.Id == item.Id);
            if (f == null) return;
            var copy = PropertyListService.CloneFaceProp(f);
            copy.Id = NextId(FaceProps.Select(x => x.Id));
            copy.Name = UniqueName(f.Name, FaceProps.Select(x => x.Name));
            FaceProps.Add(copy);
            ApplyEdits();
            RefreshPropItems();
            SelectedProp = PropItems.FirstOrDefault(x => x.Dim == "2d" && x.Id == copy.Id);
            StatusText = Loc.Get("Prop.Copy.Done", copy.Name);
            return;
        }

        var t = StructTemplates.FirstOrDefault(x => x.Id == item.Id);
        if (t == null) return;
        var srcSec = t.SectionId is long sid ? Sections.FirstOrDefault(s => s.Id == sid) : null;
        StructSection? newSec = null;
        if (srcSec != null)
        {
            newSec = PropertyListService.CloneSection(srcSec);
            newSec.Id = NextId(Sections.Select(s => s.Id));
            Sections.Add(newSec);
        }
        var tpl = PropertyListService.CloneTemplate(t);
        tpl.Id = NextId(StructTemplates.Select(x => x.Id));
        tpl.Name = UniqueName(t.Name, StructTemplates.Select(x => x.Name));
        if (newSec != null)
        {
            newSec.Name = tpl.Name;
            tpl.SectionId = newSec.Id;
        }
        StructTemplates.Add(tpl);
        ApplyEdits();
        RefreshPropItems();
        SelectedProp = PropItems.FirstOrDefault(x => x.Dim == "1d" && x.Id == tpl.Id);
        StatusText = Loc.Get("Prop.Copy.Done", tpl.Name);
    }

    [RelayCommand]
    private void DeleteProp()
    {
        if (!EnsureProject() || !Pick(out var item)) return;
        if (item.Dim == "2d")
        {
            var f = FaceProps.FirstOrDefault(x => x.Id == item.Id);
            if (f != null)
            {
                FaceProps.Remove(f);
                foreach (var r in Regions)
                    if (r.FacePropId == f.Id) r.FacePropId = null;
                foreach (var r in Project!.Regions)
                    if (r.FacePropId == f.Id) r.FacePropId = null;
            }
        }
        else
        {
            if (Project!.StructMembers.Any(m => m.TemplateId == item.Id))
            {
                if (!Headless) MessageBox.Show(Loc.Get("Prop.InUse"), Loc.Get("App.Name"));
                return;
            }
            var t = StructTemplates.FirstOrDefault(x => x.Id == item.Id);
            if (t == null) return;
            StructTemplates.Remove(t);
            if (t.SectionId is long sid && StructTemplates.All(x => x.SectionId != sid))
            {
                var sec = Sections.FirstOrDefault(s => s.Id == sid);
                if (sec != null) Sections.Remove(sec);
            }
        }
        ApplyEdits();
        RefreshPropItems();
    }



    private void EditLine(long id)
    {
        var t = StructTemplates.FirstOrDefault(x => x.Id == id);
        if (t == null) return;
        var sec = t.SectionId is long sid ? Sections.FirstOrDefault(s => s.Id == sid) : null;
        var colorIndex = Math.Max(0, StructTemplates.Where(x => x.Type is "strut" or "beam").ToList().FindIndex(x => x.Id == id));
        var editor = LinePropEditorViewModel.Edit(t, sec, Materials.ToList(), colorIndex);
        void Commit(string verb)
        {
            if (!editor.TryExport(out var drafted, out var tpl, out var error))
            {
                if (!Headless) MessageBox.Show(error, Loc.Get("App.Name"));
                return;
            }
            if (sec == null)
            {
                sec = drafted;
                sec.Id = NextId(Sections.Select(s => s.Id));
                Sections.Add(sec);
                t.SectionId = sec.Id;
            }
            else
                CopySection(sec, drafted);
            sec.Name = tpl.Name;
            t.Name = tpl.Name;
            t.Type = tpl.Type;
            t.Element = tpl.Element;
            t.A = tpl.A;
            t.I = tpl.I;
            t.Spacing = tpl.Spacing;
            t.MaterialId = tpl.MaterialId;
            t.E = tpl.E;
            t.D = null;
            t.Interface = tpl.Interface;
            if (tpl.K is double springK) t.K = springK;
            t.ContactMu = tpl.ContactMu;
            t.ContactKn = tpl.ContactKn;
            t.ContactKt = tpl.ContactKt;
            t.ContactIgnoreFrictionInit = tpl.ContactIgnoreFrictionInit;
            if (!string.IsNullOrWhiteSpace(editor.ColorHex)) t.ColorHex = editor.ColorHex;
            // 1D 构件经 TemplateId 实时读模板；同步模板 E 快照，保证 Equivalent/导出立即用新材料
            PropertyListService.SyncLinePropMaterial(t, Materials);
            ApplyEdits();
            RefreshPropItems();
            SelectedProp = PropItems.FirstOrDefault(x => x.Dim == "1d" && x.Id == t.Id);
            StatusText = Loc.Get("Prop.Apply.Done", verb, t.Name);
        }
        editor.ApplyRequested += () => Commit(Loc.Get("LineProp.Apply"));
        if (!LinePropEditorViewModel.ShouldCommit(AskLinePropDialog(editor), editor)) return;
        Commit(Loc.Get("Prop.Edit"));
    }

    private void EditFace(long id)
    {
        var f = FaceProps.FirstOrDefault(x => x.Id == id);
        if (f == null) return;
        var colorIndex = Math.Max(0, FaceProps.ToList().FindIndex(x => x.Id == id));
        var editor = FacePropEditorViewModel.Edit(f, Materials.Where(SoilMaterial.IsSoil).ToList(), colorIndex);
        void Commit(string verb)
        {
            if (!editor.TryExport(out var name, out var mid, out var error))
            {
                if (!Headless) MessageBox.Show(error, Loc.Get("App.Name"));
                return;
            }
            f.Name = UniqueName(name, FaceProps.Where(x => x.Id != f.Id).Select(x => x.Name));
            if (!string.IsNullOrWhiteSpace(editor.ColorHex)) f.ColorHex = editor.ColorHex;
            f.MaterialId = mid;
            // 属性↔材料挂钩：已挂该二维属性的面材料快照级联更新（导出/着色立即用新材料）
            PropertyListService.CascadeFacePropMaterial(Regions, f.Id, mid);
            if (Project != null)
                PropertyListService.CascadeFacePropMaterial(Project, f.Id, mid);
            ApplyEdits();
            RefreshPropItems();
            SelectedProp = PropItems.FirstOrDefault(x => x.Dim == "2d" && x.Id == f.Id);
            StatusText = Loc.Get("Prop.Apply.Done", verb, f.Name);
        }
        editor.ApplyRequested += () => Commit(Loc.Get("FaceProp.Apply"));
        if (!FacePropEditorViewModel.ShouldCommit(AskFacePropDialog(editor), editor)) return;
        Commit(Loc.Get("Prop.Edit"));
    }


    /// <summary>新建尺寸控制（线）：属性之后、划分网格之前；对接边播种。</summary>
    [RelayCommand]
    private void OpenSizeControl()
    {
        if (Project == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject"), Loc.Get("App.Name"));
            return;
        }
        var editor = SizeControlEditorViewModel.Create();
        editor.SetTargets(Drawing.Selection.ToList());

        void SyncFromSelection()
        {
            if (Drawing.Selection.Count > 0)
                editor.SetTargets(Drawing.Selection.ToList());
        }

        // 非模态窗打开期间：使用多播事件订阅，避免与其他非模态工具窗交错关闭时破坏拾取或内存泄漏
        void OnGeomPicked() => SyncFromSelection();
        void RestoreGeom() => Drawing.GeomPicked -= OnGeomPicked;
        Drawing.GeomPicked += OnGeomPicked;

        editor.SyncTargetsRequested += SyncFromSelection;
        editor.PickRequested += () =>
        {
            Drawing.SetTool("Select");
            Drawing.SelectionFilter = SelectionFilterKind.Line;
            StatusText = Loc.Get("SizeCtrl.PickHint");
        };
        editor.WindowClosed += RestoreGeom;

        void Commit(string verb)
        {
            if (editor.Method == SizeControlLineMethod.LinearGradLength)
            {
                if (!editor.TryExportGradLength(out var s0, out var s1, out var error))
                {
                    if (!Headless) MessageBox.Show(error, Loc.Get("App.Name"));
                    return;
                }
                Drawing.ApplySeedGradLength(editor.TargetEdgeIds, s0, s1);
            }
            else
            {
                if (!editor.TryExport(out var count, out var size, out var bias, out var error))
                {
                    if (!Headless) MessageBox.Show(error, Loc.Get("App.Name"));
                    return;
                }
                Drawing.ApplySeedParams(editor.TargetEdgeIds, count, size, bias);
            }
            ApplyEdits();
            var nameNote = string.IsNullOrWhiteSpace(editor.Name) ? "" : $" [{editor.Name}]";
            StatusText = Loc.Get("SizeCtrl.Apply.Done", verb, Drawing.LastMessage) + nameNote;
            if (editor.Method == SizeControlLineMethod.Tanh)
                StatusText += " " + Loc.Get("SizeCtrl.Gap.Tanh");
        }
        editor.ApplyRequested += () => Commit(Loc.Get("SizeCtrl.Apply"));
        editor.CloseRequested += ok =>
        {
            if (ok) Commit(Loc.Get("SizeCtrl.Ok"));
        };

        // 非模态：Show 立即返回 null；无界面（单测）同步 Accept 时返回非 null，需还原 GeomPicked
        var result = AskSizeControlDialog(editor);
        // 非模态 Show 返回 null：靠 WindowClosed 还原 GeomPicked，勿在 Headless 下立刻拆钩（否则选线不同步 TargetText）
        // 模态若返回非 null：此处还原；WindowClosed 内也会再还原（幂等）
        if (result != null)
            RestoreGeom();
    }

    private bool? AskSizeControlDialog(SizeControlEditorViewModel editor)
    {
        if (AskSizeControl == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NoSizeCtrlDlg"), Loc.Get("App.Name"));
            return null;
        }
        return AskSizeControl(editor);
    }

    private bool? AskLinePropDialog(LinePropEditorViewModel editor)
    {
        if (AskLineProp == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NoSecDlg"), Loc.Get("App.Name"));
            return null;
        }
        return AskLineProp(editor);
    }

    private bool CommitLineDialog(LinePropEditorViewModel editor) =>
        LinePropEditorViewModel.ShouldCommit(AskLinePropDialog(editor), editor);

    private bool? AskFacePropDialog(FacePropEditorViewModel editor)
    {
        if (AskFaceProp == null)
        {
            if (!Headless) MessageBox.Show(Loc.Get("Dlg.NoMatDlg"), Loc.Get("App.Name"));
            return null;
        }
        return AskFaceProp(editor);
    }

    private bool CommitFaceDialog(FacePropEditorViewModel editor) =>
        FacePropEditorViewModel.ShouldCommit(AskFacePropDialog(editor), editor);

    private bool EnsureProject()
    {
        if (Project != null) return true;
        if (!Headless) MessageBox.Show(Loc.Get("Dlg.NeedProject"), Loc.Get("App.Name"));
        return false;
    }

    private bool Pick(out PropListItem item)
    {
        if (SelectedProp != null) { item = SelectedProp; return true; }
        item = null!;
        if (!Headless) MessageBox.Show(Loc.Get("Prop.NeedPick"), Loc.Get("App.Name"));
        return false;
    }

    private static void CopySection(StructSection dst, StructSection src)
    {
        dst.Name = src.Name;
        dst.Type = src.Type;
        dst.D = src.D;
        dst.T = src.T;
        dst.B = src.B;
        dst.H = src.H;
        dst.Spacing = src.Spacing;
        dst.A = src.A;
        dst.I = src.I;
        dst.PerMeter = src.PerMeter;
    }

    private static string UniqueName(string name, IEnumerable<string> used)
    {
        var set = used.ToHashSet();
        if (!set.Contains(name)) return name;
        var n = 2;
        while (set.Contains(name + " " + n)) n++;
        return name + " " + n;
    }
}
