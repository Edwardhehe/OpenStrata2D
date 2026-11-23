using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>GTS「施工阶段组」窗：名称/类型 + 列表 + 添加/修改/复制/删除/定义施工阶段。</summary>
public sealed partial class StageSetToolViewModel : ToolViewModel
{
    public StageSetToolViewModel(MainViewModel main) : base(main) => Refresh();

    public ObservableCollection<StageSetModel> Sets => Main.StageSets;

    public IReadOnlyList<ChoiceItem> TypeChoices => StageSetGroupTypes.All
        .Select(t => new ChoiceItem(t, StageSetGroupTypes.Label(t))).ToList();

    [ObservableProperty] private StageSetModel? _selectedSet;
    [ObservableProperty] private string _nameText = "";
    [ObservableProperty] private ChoiceItem? _typeChoice;
    [ObservableProperty] private string _message = "";

    public bool HasSelection => SelectedSet != null;

    partial void OnSelectedSetChanged(StageSetModel? value)
    {
        NotifyCmds();
        if (value != null)
        {
            NameText = value.Name;
            TypeChoice = TypeChoices.FirstOrDefault(c => c.Key == value.GroupType) ?? TypeChoices[0];
        }
        OnPropertyChanged(nameof(TypeChoices));
    }

    private void NotifyCmds()
    {
        OnPropertyChanged(nameof(HasSelection));
        ModifyCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        DefineStagesCommand.NotifyCanExecuteChanged();
    }

    public void Refresh(StageSetModel? select = null)
    {
        OnPropertyChanged(nameof(TypeChoices));
        if (TypeChoice == null || TypeChoices.All(c => c.Key != TypeChoice.Key))
            TypeChoice = TypeChoices.FirstOrDefault();
        SelectedSet = select
            ?? (SelectedSet != null && Sets.Contains(SelectedSet) ? SelectedSet : Sets.FirstOrDefault());
        if (SelectedSet == null)
        {
            NameText = SuggestName();
            TypeChoice = TypeChoices.FirstOrDefault();
        }
        NotifyCmds();
    }

    private string SuggestName()
    {
        for (int i = Sets.Count + 1; i < Sets.Count + 1000; i++)
        {
            var s = Loc.Get("StageSet.DefaultName", i);
            if (Sets.All(g => g.Name != s)) return s;
        }
        return Loc.Get("StageSet.DefaultName", Sets.Count + 1);
    }

    [RelayCommand]
    private void Add()
    {
        var type = TypeChoice?.Key ?? StageSetGroupTypes.Stress;
        if (!StageSetGroupTypes.IsKnown(type)) type = StageSetGroupTypes.Stress;
        var name = string.IsNullOrWhiteSpace(NameText) ? SuggestName() : NameText.Trim();
        var g = new StageSetModel
        {
            Id = Main.NextStageSetId(),
            Name = name,
            Seq = Sets.Count,
            GroupType = type
        };
        Sets.Add(g);
        Renumber();
        SelectedSet = g;
        Main.SelectedStageSetId = g.Id;
        Message = Loc.Get("StageSet.Msg.Added", g.Name, g.TypeLabel);
        Main.CommitStageEdits();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Modify()
    {
        if (SelectedSet == null) return;
        if (!string.IsNullOrWhiteSpace(NameText)) SelectedSet.Name = NameText.Trim();
        if (TypeChoice != null && StageSetGroupTypes.IsKnown(TypeChoice.Key))
            SelectedSet.GroupType = TypeChoice.Key;
        var g = SelectedSet;
        var i = Sets.IndexOf(g);
        if (i >= 0) { Sets.RemoveAt(i); Sets.Insert(i, g); }
        SelectedSet = g;
        Message = Loc.Get("StageSet.Msg.Modified", g.Name, g.TypeLabel);
        Main.CommitStageEdits();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Copy()
    {
        if (SelectedSet == null) return;
        var src = SelectedSet;
        var copy = new StageSetModel
        {
            Id = Main.NextStageSetId(),
            Name = Loc.Get("StageSet.CopyName", src.Name),
            Seq = Sets.Count,
            GroupType = src.GroupType,
            Notes = src.Notes
        };
        Sets.Add(copy);
        var srcStages = Main.Stages.Where(s => s.StageSetId == src.Id).OrderBy(s => s.Seq).ThenBy(s => s.Id).ToList();
        foreach (var s in srcStages)
            Main.Stages.Add(CloneStage(s, Main.NextStageId(), copy.Id));
        Renumber();
        SelectedSet = copy;
        Message = Loc.Get("StageSet.Msg.Copied", copy.Name, srcStages.Count);
        Main.CommitStageEdits();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Delete()
    {
        if (SelectedSet == null) return;
        var g = SelectedSet;
        foreach (var s in Main.Stages.Where(x => x.StageSetId == g.Id).ToList())
            Main.Stages.Remove(s);
        var i = Sets.IndexOf(g);
        Sets.Remove(g);
        if (Main.SelectedStageSetId == g.Id) Main.SelectedStageSetId = Sets.FirstOrDefault()?.Id;
        if (Main.EditingStageSetId == g.Id) Main.EditingStageSetId = null;
        Renumber();
        SelectedSet = Sets.Count == 0 ? null : Sets[Math.Min(Math.Max(i, 0), Sets.Count - 1)];
        NameText = SelectedSet?.Name ?? SuggestName();
        Message = Loc.Get("StageSet.Msg.Deleted", g.Name);
        Main.StageTool.Refresh();
        Main.CommitStageEdits();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DefineStages()
    {
        if (SelectedSet == null) return;
        Main.EditingStageSetId = SelectedSet.Id;
        Main.SelectedStageSetId = SelectedSet.Id;
        Main.StagedAnalysis = true;
        if (Main.Stages.All(s => s.StageSetId != SelectedSet.Id))
            EnsureSeed(SelectedSet);
        Main.StageTool.Refresh();
        Main.CommitStageEdits();
        Main.OpenStageWindowCommand.Execute(null);
        Message = Loc.Get("StageSet.Msg.Define", SelectedSet.Name, SelectedSet.TypeLabel);
    }

    private void EnsureSeed(StageSetModel g)
    {
        var s = new StageModel
        {
            Id = Main.NextStageId(),
            Name = Loc.Get("Stage.NameInit"),
            Seq = 0,
            StageSetId = g.Id
        };
        StageSetService.ApplyGroupTypeDefaults(s, g.GroupType);
        Main.Stages.Add(s);
    }

    private void Renumber()
    {
        for (int i = 0; i < Sets.Count; i++) Sets[i].Seq = i;
    }

    private static StageModel CloneStage(StageModel s, long newId, long setId)
    {
        var ns = new StageModel
        {
            Id = newId, Name = s.Name, Seq = s.Seq, Description = s.Description,
            ResetDisp = s.ResetDisp, WaterY = s.WaterY, Steps = s.Steps,
            Seepage = s.Seepage, Srm = s.Srm, Sam = s.Sam, SubType = s.SubType,
            LdfJson = s.LdfJson, Notes = s.Notes, StageSetId = setId
        };
        foreach (var it in s.Items)
            ns.Items.Add(new StageItemModel
            {
                StageId = newId, Kind = it.Kind, TargetId = it.TargetId, TargetName = it.TargetName,
                Action = it.Action, Value = it.Value, Data = it.Data
            });
        return ns;
    }
}
