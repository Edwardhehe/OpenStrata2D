using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

public sealed record ChoiceItem(string Key, string Label)
{
    public override string ToString() => Label;
}

/// <summary>施工阶段管理窗口：阶段列表、组拖拽激活/钝化、边界/荷载编组、累计状态预览。
/// 数据即主 VM 的 Stages 集合（保存/求解时写入 SQLite stages / stage_items）。</summary>
public sealed partial class StageToolViewModel : ToolViewModel
{
    public StageToolViewModel(MainViewModel main) : base(main)
    {
        NewKind = KindChoices[0];
        GroupKind = GroupKindChoices[0];
        Refresh();
    }

    public ObservableCollection<StageModel> Stages => Main.Stages;
    public ObservableCollection<StageModel> VisibleStages { get; } = new();
    public ObservableCollection<StageTarget> DragTargetsMesh { get; } = new();
    public ObservableCollection<StageTarget> DragTargetsConstraint { get; } = new();
    public ObservableCollection<StageTarget> DragTargetsLoad { get; } = new();
    public ObservableCollection<StageItemModel> Items { get; } = new();
    public ObservableCollection<StageItemModel> ActivateItems { get; } = new();
    public ObservableCollection<StageItemModel> DeactivateItems { get; } = new();
    public ObservableCollection<StageTarget> TargetChoices { get; } = new();
    public ObservableCollection<StageTarget> DragTargets { get; } = new();
    /// <summary>接触模板只读清单。这是模板定义，不是本阶段是否还连着，也不能拖进激活/钝化。</summary>
    public ObservableCollection<string> ContactLines { get; } = new();
    public ObservableCollection<StageTarget> UngroupedItems { get; } = new();

    public IReadOnlyList<ChoiceItem> KindChoices => StageService.Kinds
        .Where(k => k is not "change_mat")
        .Select(k => new ChoiceItem(k, StageItemModel.KindName(k))).ToList();
    public IReadOnlyList<ChoiceItem> GroupKindChoices => new List<ChoiceItem>
    {
        new("constraint", Loc.Get("Stage.Kind.Constraint")), new("load", Loc.Get("Stage.Kind.Load"))
    };
    // Cache list instance: ComboBox SelectedItem is reference-equal to ItemsSource.
    // Recreating the list on every get made WPF drop/rebind selection and could overwrite StageInitMethod (e.g. to none).
    private IReadOnlyList<ChoiceItem>? _initChoices;
    public IReadOnlyList<ChoiceItem> InitChoices => _initChoices ??= new List<ChoiceItem>
    {
        new("k0", Loc.Get("Stage.Init.K0")),
        new("gravity", Loc.Get("Stage.Init.Gravity")),
        new("none", Loc.Get("Stage.Init.None"))
    };

    /// <summary>Language switch: rebuild labels while keeping Key.</summary>
    public void InvalidateChoiceCaches()
    {
        _initChoices = null;
        OnPropertyChanged(nameof(InitChoices));
        OnPropertyChanged(nameof(InitChoice));
    }

    [ObservableProperty] private StageModel? _selectedStage;
    [ObservableProperty] private StageItemModel? _selectedItem;
    [ObservableProperty] private ChoiceItem _newKind;
    [ObservableProperty] private StageTarget? _newTarget;
    [ObservableProperty] private bool _newActivate = true;

    /// <summary>「钝化」单选：与 NewActivate 互斥，供 StageWindow 双向绑定。</summary>
    public bool NewDeactivate
    {
        get => !NewActivate;
        set { if (value) NewActivate = false; else if (!NewActivate) NewActivate = true; }
    }
    partial void OnNewActivateChanged(bool value) => OnPropertyChanged(nameof(NewDeactivate));
    [ObservableProperty] private string _newValueText = "";
    [ObservableProperty] private string _newWaterText = "";
    [ObservableProperty] private string _newLineText = "";
    public bool IsWaterKind => NewKind?.Key == "water";
    public bool IsChangeMatKind => NewKind?.Key is "change_mat" or "mat";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _groupNameText = "";
    [ObservableProperty] private ChoiceItem _groupKind;
    [ObservableProperty] private StageTarget? _selectedUngrouped;

    public ChoiceItem InitChoice
    {
        get
        {
            var key = string.IsNullOrWhiteSpace(Main.StageInitMethod) ? "k0" : Main.StageInitMethod;
            return InitChoices.FirstOrDefault(c => c.Key == key) ?? InitChoices[0];
        }
        set
        {
            if (value == null) return;
            if (Main.StageInitMethod == value.Key) { OnPropertyChanged(); return; }
            Main.StageInitMethod = value.Key;
            OnPropertyChanged();
        }
    }


    public string CurrentSetName
    {
        get
        {
            var id = Main.EditingStageSetId ?? Main.SelectedStageSetId;
            var g = Main.StageSets.FirstOrDefault(s => s.Id == id);
            return g == null ? Loc.Get("StageSet.Current") : $"{g.Name} ({g.TypeLabel})";
        }
    }

    public string CurrentGroupType
    {
        get
        {
            var id = Main.EditingStageSetId ?? Main.SelectedStageSetId;
            return Main.StageSets.FirstOrDefault(s => s.Id == id)?.GroupType ?? StageSetGroupTypes.Stress;
        }
    }

    public IReadOnlyList<ChoiceItem> SubTypeChoices
    {
        get
        {
            var allowed = StageSubTypes.AllowedForGroup(CurrentGroupType);
            return allowed.Select(k => new ChoiceItem(k, StageSubTypes.Label(k))).ToList();
        }
    }

    public ChoiceItem? SubTypeChoice
    {
        get
        {
            if (SelectedStage == null) return SubTypeChoices.FirstOrDefault();
            var key = string.IsNullOrEmpty(SelectedStage.SubType) ? StageSubTypes.FromSeepage(SelectedStage.Seepage) : SelectedStage.SubType;
            return SubTypeChoices.FirstOrDefault(c => c.Key == key) ?? SubTypeChoices.FirstOrDefault();
        }
        set
        {
            if (SelectedStage == null || value == null) return;
            StageSubTypes.ApplyToStage(SelectedStage, value.Key);
            if (!StageSetService.CanResetDisp(CurrentGroupType, value.Key)) SelectedStage.ResetDisp = false;
            if (!StageSetService.CanSrm(CurrentGroupType, value.Key)) { SelectedStage.Srm = false; SelectedStage.Sam = false; }
            OnPropertyChanged();
            NotifyGray();
            UpdateSummary();
        }
    }

    public bool CanEditSubType => SelectedStage != null && SubTypeChoices.Count > 0;
    public bool CanResetDisp => SelectedStage != null && StageSetService.CanResetDisp(CurrentGroupType, SubTypeChoice?.Key ?? StageSubTypes.Stress);
    public bool CanSrm => SelectedStage != null && StageSetService.CanSrm(CurrentGroupType, SubTypeChoice?.Key ?? StageSubTypes.Stress);
    public bool CanSam => false;
    public bool CanEditSteps => SelectedStage != null;
    public bool HasSelectedStage => SelectedStage != null;

    private void NotifyGray()
    {
        OnPropertyChanged(nameof(CanEditSubType));
        OnPropertyChanged(nameof(CanResetDisp));
        OnPropertyChanged(nameof(CanSrm));
        OnPropertyChanged(nameof(CanSam));
        OnPropertyChanged(nameof(CanEditSteps));
        OnPropertyChanged(nameof(HasSelectedStage));
        OnPropertyChanged(nameof(SubTypeChoices));
        OnPropertyChanged(nameof(SubTypeChoice));
        OnPropertyChanged(nameof(CurrentSetName));
        OnPropertyChanged(nameof(CurrentGroupType));
    }

    public bool StagedAnalysis
    {
        get => Main.StagedAnalysis;
        set { Main.StagedAnalysis = value; OnPropertyChanged(); }
    }

    partial void OnSelectedStageChanged(StageModel? value)
    {
        RefreshItems();
        NotifyGray();
    }
    partial void OnNewKindChanged(ChoiceItem value)
    {
        RefreshTargets();
        OnPropertyChanged(nameof(IsWaterKind));
        OnPropertyChanged(nameof(IsChangeMatKind));
    }
    partial void OnGroupKindChanged(ChoiceItem value) => RefreshUngrouped();

    /// <summary>工程切换/脚本修改/语言切换后刷新（可指定选中阶段）。</summary>
    public void Refresh(StageModel? select = null)
    {
        var nk = NewKind?.Key; var gk = GroupKind?.Key;
        OnPropertyChanged(nameof(KindChoices));
        OnPropertyChanged(nameof(GroupKindChoices));
        OnPropertyChanged(nameof(InitChoices));
        if (nk != null) NewKind = KindChoices.FirstOrDefault(x => x.Key == nk) ?? KindChoices[0];
        if (gk != null) GroupKind = GroupKindChoices.FirstOrDefault(x => x.Key == gk) ?? GroupKindChoices[0];
        // Keep InitChoice object identity aligned with InitChoices (do not notify InitChoices as a new list).
        OnPropertyChanged(nameof(InitChoice)); OnPropertyChanged(nameof(StagedAnalysis));
        RebuildVisibleStages();
        OnPropertyChanged(nameof(CurrentSetName));
        NotifyGray();
        SelectedStage = select ?? (SelectedStage != null && VisibleStages.Contains(SelectedStage) ? SelectedStage : VisibleStages.FirstOrDefault());
        RefreshItems(); RefreshTargets(); RefreshDragTargets(); RefreshUngrouped();
    }

    private void RebuildVisibleStages()
    {
        VisibleStages.Clear();
        var id = Main.EditingStageSetId ?? Main.SelectedStageSetId;
        IEnumerable<StageModel> src = Stages;
        if (id is long sid)
            src = Stages.Where(s => s.StageSetId == sid);
        foreach (var s in StageService.Ordered(src))
            VisibleStages.Add(s);
    }

    private void RefreshItems()
    {
        Items.Clear(); ActivateItems.Clear(); DeactivateItems.Clear();
        if (SelectedStage != null)
            foreach (var it in SelectedStage.Items)
            {
                Items.Add(it);
                if (it.IsWater || it.Kind is "change_mat" or "mat") continue;
                if (it.Action == "activate") ActivateItems.Add(it); else DeactivateItems.Add(it);
            }
        UpdateSummary();
        // 仅在施工阶段编辑上下文内写入激活集过滤（离开窗由 LeaveStageEditContext 清除）
        Main.ApplyStageViewportPreview(SelectedStage);
    }

    private void RefreshTargets()
    {
        TargetChoices.Clear();
        if (Main.Project == null || NewKind == null) return;
        foreach (var t in StageService.Targets(Main.Project, NewKind.Key)) TargetChoices.Add(t);
        NewTarget = TargetChoices.FirstOrDefault();
    }

    /// <summary>仅刷新「组数据」与未编组列表（网格/边界/荷载组变更时调用，不重置阶段选中与视口预览）。</summary>
    public void RefreshGroupCatalog()
    {
        RefreshDragTargets();
        RefreshUngrouped();
    }

    private void RefreshDragTargets()
    {
        DragTargets.Clear(); DragTargetsMesh.Clear(); DragTargetsConstraint.Clear(); DragTargetsLoad.Clear();
        if (Main.Project == null) return;
        foreach (var t in StageService.DragTargets(Main.Project))
        {
            DragTargets.Add(t);
            if (t.Kind is "region" or "group" or "struct" or "change_mat" or "mat") DragTargetsMesh.Add(t);
            else if (t.Kind is "constraint") DragTargetsConstraint.Add(t);
            else if (t.Kind is "load" or "case") DragTargetsLoad.Add(t);
            else DragTargetsMesh.Add(t);
        }
        ContactLines.Clear();
        foreach (var tpl in Main.Project.StructTemplates)
        {
            if (!StructInterface.TryCanonical(tpl.Interface, out var canon, out _) || canon != StructInterface.Contact)
                continue;
            var mu = StructInterface.MuOf(tpl).ToString("G4", CultureInfo.InvariantCulture);
            var fr = StructInterface.IgnoreFrictionOf(tpl) ? Loc.Get("Stage.Cat.Contact.FrictionOff") : "";
            ContactLines.Add(Loc.Get("Stage.Cat.Contact.Item", tpl.Name, mu, fr).TrimEnd());
        }
    }

    private void RefreshUngrouped()
    {
        UngroupedItems.Clear();
        if (Main.Project == null || GroupKind == null) return;
        if (GroupKind.Key == "constraint")
            foreach (var c in Main.Project.Constraints.Where(c => string.IsNullOrWhiteSpace(c.Group)))
                UngroupedItems.Add(new StageTarget("constraint", c.Id, c.Name, $"B{c.Id} {c.Name}"));
        else
            foreach (var l in Main.Project.Loads.Where(l => l.Type != "gravity" && string.IsNullOrWhiteSpace(l.Group)))
                UngroupedItems.Add(new StageTarget("load", l.Id, l.Name, $"L{l.Id} {l.Name}"));
        SelectedUngrouped = UngroupedItems.FirstOrDefault();
    }

    private void Renumber() { for (int i = 0; i < Stages.Count; i++) Stages[i].Seq = i; }

    public void UpdateSummary()
    {
        if (Main.Project == null || SelectedStage == null) { Summary = Stages.Count == 0 ? Loc.Get("Stage.Empty") : ""; return; }
        var view = (VisibleStages.Count > 0 ? VisibleStages.ToList() : Stages.ToList());
        for (int k = 0; k < view.Count; k++) view[k].Seq = k;
        var st = StageService.States(Main.Project, view);
        var i = view.IndexOf(SelectedStage);
        if (i < 0 || i >= st.Count) { Summary = SelectedStage.Name; return; }
        Summary = Loc.Get("Stage.Summary", i, SelectedStage.Name)
                  + (i == 0 ? Loc.Get("Stage.SummaryInit") : "")
                  + (SelectedStage.ResetDisp ? Loc.Get("Stage.SummaryReset") : "")
                  + (SelectedStage.Seepage ? Loc.Get("Stage.SummarySeepage") : "")
                  + (SelectedStage.Srm ? Loc.Get("Stage.SummarySrm") : "")
                  + Loc.Get("Stage.SummaryColon") + "\n"
                  + StageService.Describe(Main.Project, st[i]);
    }

    [RelayCommand]
    private void AddStage() => InsertStageAt(before: false);

    /// <summary>插到当前可见阶段之前。与「新增」（插到其后）分开。</summary>
    [RelayCommand]
    private void InsertStage() => InsertStageAt(before: true);

    private void InsertStageAt(bool before)
    {
        var setId = Main.EditingStageSetId ?? Main.SelectedStageSetId;
        var s = new StageModel
        {
            Id = Main.NextStageId(),
            Name = VisibleStages.Count == 0 ? Loc.Get("Stage.NameInit") : Loc.Get("Stage.NameN", VisibleStages.Count),
            Seq = VisibleStages.Count,
            StageSetId = setId
        };
        StageSetService.ApplyGroupTypeDefaults(s, CurrentGroupType);
        var at = StageInsertAt(before);
        if (at < 0 || at > Stages.Count) at = Stages.Count;
        Stages.Insert(at, s);
        Renumber();
        RebuildVisibleStages();
        SelectedStage = s;
        if (!StagedAnalysis)
        {
            StagedAnalysis = true;
            Message = Loc.Get("Status.AutoStaged");
        }
        NotifyGray();
    }

    /// <summary>插入位置按当前阶段组的可见顺序算，避免插进另一个阶段组中间后从列表里消失。</summary>
    private int StageInsertAt(bool before)
    {
        if (SelectedStage == null || !VisibleStages.Contains(SelectedStage))
            return Stages.Count;
        if (before)
        {
            var at = Stages.IndexOf(SelectedStage);
            return at < 0 ? Stages.Count : at;
        }
        var i = VisibleStages.IndexOf(SelectedStage);
        if (i >= 0 && i + 1 < VisibleStages.Count)
        {
            var at = Stages.IndexOf(VisibleStages[i + 1]);
            return at < 0 ? Stages.Count : at;
        }
        var after = Stages.IndexOf(SelectedStage);
        return after < 0 ? Stages.Count : after + 1;
    }

    [RelayCommand]
    private void DeleteStage()
    {
        if (SelectedStage == null) return;
        var vis = VisibleStages.IndexOf(SelectedStage);
        Stages.Remove(SelectedStage);
        Renumber();
        RebuildVisibleStages();
        SelectedStage = VisibleStages.Count == 0 ? null : VisibleStages[Math.Clamp(vis < 0 ? 0 : vis, 0, VisibleStages.Count - 1)];
    }

    [RelayCommand] private void MoveUp() => Move(-1);
    [RelayCommand] private void MoveDown() => Move(+1);
    /// <summary>只在当前可见阶段组内交换，并只重写本组 Seq。</summary>
    private void Move(int d)
    {
        if (SelectedStage == null) return;
        var i = VisibleStages.IndexOf(SelectedStage);
        var j = i + d;
        if (i < 0 || j < 0 || j >= VisibleStages.Count) return;
        var moving = VisibleStages[i];
        var neighbor = VisibleStages[j];
        (moving.Seq, neighbor.Seq) = (neighbor.Seq, moving.Seq);
        var ia = Stages.IndexOf(moving);
        var ib = Stages.IndexOf(neighbor);
        if (ia >= 0 && ib >= 0) Stages.Move(ia, ib);
        RebuildVisibleStages();
        for (int k = 0; k < VisibleStages.Count; k++) VisibleStages[k].Seq = k;
        SelectedStage = moving;
        UpdateSummary();
    }

    private void AddItem(StageTarget t, bool on, double? value, string? data = null)
    {
        if (SelectedStage == null) { Message = Loc.Get("Stage.NeedStage"); return; }
        if (t.Kind is "change_mat" or "mat")
        {
            Message = Loc.Get("Stage.ChangeMatIgnored");
            return;
        }
        SelectedStage.Items.RemoveAll(x => x.Kind == t.Kind && x.TargetId == t.Id && x.TargetName == t.Name);
        var water = t.Kind == "water";
        var change = t.Kind is "change_mat" or "mat";
        var it = new StageItemModel { StageId = SelectedStage.Id, Kind = t.Kind, TargetId = t.Id, TargetName = t.Name,
            Action = water || change ? "set" : on ? "activate" : "deactivate", Value = water || change || on ? value : null, Data = water ? data : null };
        SelectedStage.Items.Add(it);
        RefreshItems();
        Message = Loc.Get("Stage.ItemAdded", SelectedStage.Name, it.Display);
    }

    /// <summary>从可拖对象列表拖入激活或钝化（支持 Shift/Ctrl 多选后一次拖入多项）。</summary>
    public void DropTarget(StageTarget t, bool activate) => DropTargets(new[] { t }, activate);

    /// <summary>批量拖入激活或钝化；空序列无操作。</summary>
    public void DropTargets(IEnumerable<StageTarget> targets, bool activate)
    {
        var list = targets.Where(x => x != null).ToList();
        if (list.Count == 0) return;
        foreach (var t in list)
            AddItem(t, activate, null);
        var names = string.Join(", ", list.Select(x => x.Display));
        Message = Loc.Get("Stage.Dropped", Loc.Get(activate ? "Stage.Activate" : "Stage.Deactivate"), names);
    }

    [RelayCommand]
    private void AddItem()
    {
        if (NewTarget == null) { Message = Loc.Get("Stage.NeedTarget"); return; }
        if (NewKind.Key == "water")
        {
            var (lv, line, err) = ParseWater(NewWaterText, NewLineText);
            if (err != null) { Message = err; return; }
            AddItem(NewTarget, true, lv, line);
            return;
        }
        double? v = null;
        if (NewKind.Key is "change_mat" or "mat")
        {
            var mat = SoilMaterial.Resolve(Main.Materials, NewValueText.Trim());
            if (mat == null) { Message = Loc.Get("Stage.NeedMat"); return; }
            if (!SoilMaterial.IsSoil(mat)) { Message = Loc.Get("Err.StructToFace", mat.Name); return; }
            AddItem(NewTarget, true, mat.Id);
            return;
        }
        if (NewKind.Key == "struct" && !string.IsNullOrWhiteSpace(NewValueText))
        {
            if (!double.TryParse(NewValueText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var kn)
                || !double.IsFinite(kn * 1e3)) { Message = Loc.Get("Stage.BadPre"); return; }
            v = kn * 1e3;
        }
        AddItem(NewTarget, NewActivate, v);
    }

    /// <summary>水位文本：空 / none / 无 = 无水；测压线 x1,y1; x2,y2; …（非空时优先）。</summary>
    public static (double? Level, string? Line, string? Error) ParseWater(string? level, string? line)
    {
        double? lv = null;
        var s = (level ?? "").Trim();
        if (s.Length > 0 && !s.Equals("none", StringComparison.OrdinalIgnoreCase) && s != "无")
        {
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) || !double.IsFinite(y))
                return (null, null, Loc.Get("Stage.BadWater"));
            lv = y;
        }
        string? ln = null;
        if (!string.IsNullOrWhiteSpace(line))
        {
            try { ln = WaterService.Normalize(line); }
            catch (FormatException ex) { return (null, null, ex.Message); }
        }
        return (lv, ln, null);
    }

    [RelayCommand]
    private void DeleteItem() => DeleteSelectedItems(SelectedItem != null ? new[] { SelectedItem } : Array.Empty<StageItemModel>());

    /// <summary>删除激活/钝化列表中选中的多项（Shift/Ctrl 多选）；若传入空则回退到 SelectedItem。</summary>
    public void DeleteSelectedItems(IEnumerable<StageItemModel> items)
    {
        if (SelectedStage == null) return;
        var set = items.Where(x => x != null).ToHashSet();
        if (set.Count == 0 && SelectedItem != null) set.Add(SelectedItem);
        if (set.Count == 0) return;
        SelectedStage.Items.RemoveAll(x => set.Contains(x));
        if (SelectedItem != null && set.Contains(SelectedItem)) SelectedItem = null;
        RefreshItems();
    }

    /// <summary>把选中的未编组边界/荷载划入可命名组，以便拖入阶段。</summary>
    [RelayCommand]
    private void AssignGroup()
    {
        if (Main.Project == null) return;
        if (string.IsNullOrWhiteSpace(GroupNameText)) { Message = Loc.Get("Stage.NeedGroupName"); return; }
        if (SelectedUngrouped?.Id is not long id) { Message = Loc.Get("Stage.NeedUngrouped"); return; }
        var n = StageService.AssignGroup(Main.Project, GroupKind.Key, GroupNameText, new[] { id });
        Message = n > 0 ? Loc.Get("Stage.Grouped", GroupNameText.Trim()) : Loc.Get("Stage.NotGrouped");
        RefreshDragTargets(); RefreshUngrouped(); RefreshTargets();
    }

    /// <summary>主视口所选面（区域）与所选线上的结构构件 → 当前阶段激活/钝化项。</summary>
    [RelayCommand]
    private void AddFromSelection()
    {
        if (Main.Project == null || SelectedStage == null) { Message = Loc.Get("Stage.NeedStage"); return; }
        int n = 0;
        foreach (var rid in Drawing.SelectedRegions.ToList())
            if (Main.Project.Regions.FirstOrDefault(r => r.Id == rid) is { } r) { AddItem(new StageTarget("region", r.Id, r.Name, r.Name), NewActivate, null); n++; }
        foreach (var m in StageService.MembersOnEdges(Main.Project, Drawing.Selection).ToList())
        { AddItem(new StageTarget("struct", m.Id, m.Name, m.Name), NewActivate, null); n++; }
        Message = n == 0 ? Loc.Get("Stage.NoSelAdd") : Loc.Get("Stage.AddedN", n, Loc.Get(NewActivate ? "Stage.Activate" : "Stage.Deactivate"));
    }

    [RelayCommand]
    private void Validate()
    {
        if (Main.Project == null) return;
        var errs = StageService.Validate(Main.Project, VisibleStages.Count > 0 ? VisibleStages : Stages);
        Message = errs.Count == 0 ? Loc.Get("Stage.ValidateOk") : string.Join("\n", errs);
        UpdateSummary();
    }

    [RelayCommand] private void Save() { Main.SaveProjectCommand.Execute(null); Message = Loc.Get("Stage.SavedDb"); }
    [RelayCommand] private async Task Solve() { StagedAnalysis = true; await Main.SolveAsync(); Message = Main.StatusText; }
    [RelayCommand] private void OpenPost() => Main.OpenPostWindowCommand.Execute(null);
}
