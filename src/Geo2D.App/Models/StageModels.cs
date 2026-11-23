using Geo2D.App.Services;

namespace Geo2D.App.Models;

/// <summary>施工阶段（stages 表）。seq 最小者为初始阶段（初始地应力）；之后按 seq 累计生效。</summary>
public sealed class StageModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public int Seq { get; set; }
    public string? Description { get; set; }
    /// <summary>本阶段开始时位移清零（之后结果以本阶段开始为参考）</summary>
    public bool ResetDisp { get; set; }
    /// <summary>阶段水位 y（空 = 继承上一阶段 / 区域水位）</summary>
    public double? WaterY { get; set; }
    /// <summary>分步数（空 = 自动：摩尔-库仑 50 步，弹性 1 步，硬化土施工阶段 8 步）</summary>
    public int? Steps { get; set; }
    /// <summary>本阶段先求稳态渗流场，孔压供本阶段及后续力学继承（直至下一渗流阶段）。</summary>
    public bool Seepage { get; set; }
    /// <summary>本阶段结束后做强度折减 SRM（对齐 GTS Construction Stage → Slope Stability SRM，接阶段末应力/激活网）。</summary>
    public bool Srm { get; set; }
    /// <summary>边坡稳定 SAM 占位（求解忽略）。</summary>
    public bool Sam { get; set; }
    /// <summary>子阶段类型 stress | seepage_steady | seepage_transient。</summary>
    public string SubType { get; set; } = StageSubTypes.Stress;
    /// <summary>LDF 占位 JSON（本版不求解）。</summary>
    public string? LdfJson { get; set; }
    /// <summary>所属施工阶段组（stage_sets.id）。</summary>
    public long? StageSetId { get; set; }
    public string? Notes { get; set; }
    public List<StageItemModel> Items { get; set; } = new();
    public string SubTypeLabel => StageSubTypes.Label(string.IsNullOrEmpty(SubType) ? StageSubTypes.FromSeepage(Seepage) : SubType);
}

/// <summary>阶段激活/钝化项（stage_items 表）。</summary>
public sealed class StageItemModel
{
    public long StageId { get; set; }
    /// <summary>region | group | struct | constraint | load | case | water | change_mat。
    /// change_mat：目标区域/网格组，Value = 新材料 Id。
    /// constraint/load：TargetId 有值 = 单条；TargetId 空且 TargetName 有值 = 按组名匹配。</summary>
    public string Kind { get; set; } = "region";
    public long? TargetId { get; set; }
    /// <summary>名称（group / 边界组 / 荷载组用组名匹配；其余仅显示）</summary>
    public string? TargetName { get; set; }
    /// <summary>activate | deactivate（water 条目为 set）</summary>
    public string Action { get; set; } = "activate";
    /// <summary>构件预加力覆盖值（N/m，拉为正、压为负；空 = 用模板预加力）；water 条目 = 水位 y（空 = 无水）；change_mat = 材料 Id</summary>
    public double? Value { get; set; }
    /// <summary>附加数据：water 条目的测压线 JSON [[x,y],…]（非空时优先于 Value）</summary>
    public string? Data { get; set; }
    /// <summary>water 条目的目标：区域（TargetId）或网格组（TargetName）</summary>
    public bool IsWater => Kind == "water";

    /// <summary>列表显示文案（随界面语言刷新）。</summary>
    public string Display
    {
        get
        {
            if (IsWater)
            {
                var who = TargetId is long id ? Loc.Get("Stage.Disp.R", id) : Loc.Get("Stage.Disp.Group");
                var head = WaterService.ParseLine(Data) is { } l
                    ? Loc.Get("Stage.Disp.Piezo", WaterService.Format(l))
                    : Value is double w ? Loc.Get("Stage.Disp.Y", w.ToString("G4")) : Loc.Get("Stage.Disp.Dry");
                return Loc.Get("Stage.Disp.Water", who, TargetName ?? "", head);
            }
            if (Kind is "change_mat" or "mat")
            {
                var who = TargetId is long id ? Loc.Get("Stage.Disp.R", id) : (TargetName ?? "");
                return Loc.Get("Stage.Disp.ChangeMat", who, Value is double mid ? mid.ToString("G0") : "-");
            }
            var act = Action == "activate" ? "Stage.Disp.Activate" : "Stage.Disp.Deactivate";
            var s = Loc.Get(act, KindLabel(Kind, TargetId), TargetName ?? TargetId?.ToString() ?? "");
            if (Value is double v) s += Loc.Get("Stage.Disp.Preload", (v / 1e3).ToString("G4"));
            return s;
        }
    }

    public static string KindName(string k) => k switch
    {
        "region" => Loc.Get("Stage.Kind.Region"),
        "group" => Loc.Get("Stage.Kind.Group"),
        "struct" => Loc.Get("Stage.Kind.Struct"),
        "constraint" => Loc.Get("Stage.Kind.Constraint"),
        "load" => Loc.Get("Stage.Kind.Load"),
        "case" => Loc.Get("Stage.Kind.Case"),
        "water" => Loc.Get("Stage.Kind.Water"),
        "change_mat" or "mat" => Loc.Get("Stage.Kind.ChangeMat"),
        _ => k
    };

    /// <summary>显示用类型名：边界/荷载在按组时显示为“边界组/荷载组”。</summary>
    public static string KindLabel(string k, long? targetId) => (k, targetId) switch
    {
        ("constraint", null) => Loc.Get("Stage.Kind.ConstraintGroup"),
        ("load", null) => Loc.Get("Stage.Kind.LoadGroup"),
        _ => KindName(k)
    };
}
