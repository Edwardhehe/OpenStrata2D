using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 零厚度墙土接触的号段。与 p-y 中介点（70_000_000）、地节点（60_000_000+n）、
/// 梁孪生（10_000_000+n）、地面弹簧单元（50_000_000）和结构材料（1_000_000）错开。
/// <c>zeroLengthContact2D</c> 没有材料号，不另分配 <c>uniaxialMaterial</c>。
/// </summary>
public static class ContactIds
{
    /// <summary>对分新土节点 = 本值 + 原土节点号。网格节点必须小于本值。</summary>
    public const int SplitNodeBase = 5_000_000;

    /// <summary>接触单元号从此起。网格单元号必须小于本值。</summary>
    public const int ContactEleBase = 30_000_000;

    /// <summary>ndf=2 中介点 = 本值 + 原土节点号。落在 40_000_000–50_000_000，低于 p-y 的 70_000_000。</summary>
    public const int BridgeBase = 40_000_000;

    /// <summary>节点罚刚度接近 <c>constraints Penalty 1e12</c> 时警告的下限（N/m）。</summary>
    public const double PenaltyWarn = 1.0e11;

    public const double MuDefault = 0.4;
    /// <summary>分布法向刚度默认值，N/m³（界面 1e6 kN/m³）。</summary>
    public const double KnDefault = 1.0e9;
    /// <summary>分布切向刚度默认值，N/m³（Kn/10）。</summary>
    public const double KtDefault = 1.0e8;

    public static int SplitNode(int soil) => SplitNodeBase + soil;
    public static int BridgeNode(int soil) => BridgeBase + soil;
    public static int TwinNode(int soil) => TclStructElems.StructNodeBase + soil;

    public static bool IsSplitNode(int tag) =>
        tag >= SplitNodeBase && tag < TclStructElems.StructNodeBase;

    public static bool IsBridgeNode(int tag) =>
        tag >= BridgeBase && tag < BridgeBase + SplitNodeBase;
}

/// <summary>桩土界面取值。空白当 bonded；<c>py</c> 当 spring；未知词必须报错，不能再静默变成 bonded。</summary>
public static class StructInterface
{
    public const string Bonded = "bonded";
    public const string Spring = "spring";
    public const string Contact = "contact";

    /// <summary>空白 → bonded。spring / py → spring。contact → contact。其它抛出本地化错误。</summary>
    public static string Canonical(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Bonded;
        var s = raw.Trim().ToLowerInvariant();
        if (s == Bonded) return Bonded;
        if (s is "spring" or "py") return Spring;
        if (s == Contact) return Contact;
        throw new InvalidOperationException(Loc.Get("Contact.Err.BadIface"));
    }

    public static bool TryCanonical(string? raw, out string canon, out string error)
    {
        try
        {
            canon = Canonical(raw);
            error = "";
            return true;
        }
        catch (InvalidOperationException ex)
        {
            canon = "";
            error = ex.Message;
            return false;
        }
    }

    /// <summary>梁、支护桩、地连墙可以做接触。桁架、内支撑、锚杆不行。</summary>
    public static bool IsContactBeamType(StructTemplate t)
    {
        var type = (t.Type ?? "").Trim().ToLowerInvariant();
        return type is "pile" or "wall" or "beam";
    }

    public static double MuOf(StructTemplate t) => t.ContactMu ?? ContactIds.MuDefault;
    public static double KnOf(StructTemplate t) => t.ContactKn ?? ContactIds.KnDefault;
    public static double KtOf(StructTemplate t) => t.ContactKt ?? ContactIds.KtDefault;
    public static bool IgnoreFrictionOf(StructTemplate t) => t.ContactIgnoreFrictionInit ?? true;
}

/// <summary>求解前拒绝：未知界面、接触用在非梁、以及做不到接触的分析。</summary>
public static class ContactGuard
{
    public static bool HasContactMember(ProjectData project)
    {
        ArgumentNullException.ThrowIfNull(project);
        foreach (var m in project.StructMembers)
        {
            var t = project.StructTemplates.FirstOrDefault(x => x.Id == m.TemplateId);
            if (t == null) continue;
            if (StructInterface.Canonical(t.Interface) == StructInterface.Contact)
                return true;
        }
        return false;
    }

    /// <summary>任何模板上的未知 iface 都拒绝，避免求解前被写成 bonded。</summary>
    public static void ThrowIfUnknown(ProjectData project)
    {
        ArgumentNullException.ThrowIfNull(project);
        foreach (var t in project.StructTemplates)
            StructInterface.Canonical(t.Interface);
    }

    /// <summary>特征值、强度折减在有接触构件时直接拒绝。</summary>
    public static void ThrowIfAnalysisBlocked(ProjectData project)
    {
        ThrowIfUnknown(project);
        if (!HasContactMember(project)) return;
        if (ScriptGenerator.IsEigen(project))
            throw new InvalidOperationException(Loc.Get("Contact.Err.Eigen"));
        if (ScriptGenerator.IsSrm(project))
            throw new InvalidOperationException(Loc.Get("Contact.Err.Srm"));
    }

    /// <summary>施工阶段里勾了强度折减或渗流半耦合时，有接触就拒绝。</summary>
    public static void ThrowIfStagedBlocked(ProjectData project, IEnumerable<StageModel> stages)
    {
        ThrowIfUnknown(project);
        if (!HasContactMember(project)) return;
        foreach (var s in stages)
        {
            if (StagedSrmCoupling.IsStageEndSrm(s))
                throw new InvalidOperationException(Loc.Get("Contact.Err.Srm"));
            if (StagedSeepageCoupling.IsCoupledSeepage(s))
                throw new InvalidOperationException(Loc.Get("Contact.Err.Seepage"));
        }
    }

    public static void ThrowIfNotBeam(StructTemplate t)
    {
        if (!StructInterface.IsContactBeamType(t))
            throw new InvalidOperationException(Loc.Get("Contact.Err.NotBeam"));
    }
}

/// <summary>一次求解里的对分与接触对。只活在内存和 post，不写回 mesh 表。</summary>
public sealed class ContactModel
{
    public List<ContactSplitNode> Splits { get; } = new();
    public List<ContactPair> Pairs { get; } = new();
    public List<ContactMemberSpec> Members { get; } = new();
    public List<string> Warnings { get; } = new();
    public double Thickness { get; init; } = 1;

    public bool HasGeometry => Splits.Count > 0 || Pairs.Count > 0 || Members.Any(m => m.BondedTips.Count > 0);

    public bool IsContactSoil(int node)
    {
        if (Splits.Any(s => s.Original == node || s.Duplicate == node)) return true;
        return Pairs.Any(p => p.SoilNode == node || p.OriginalSoil == node);
    }

    /// <summary>
    /// 只要有一个阶段会写出 <c>zeroLengthContact2D</c>，全程用 UmfPack。
    /// <paramref name="stages"/> 为空表示静力单步，接触随分析一起出生（μ=0 也不再重建）。
    /// </summary>
    public bool NeedsUmfPack(IReadOnlyList<(bool InitialStress, HashSet<long> Structs)>? stages)
    {
        if (Pairs.Count == 0) return false;
        if (stages == null) return true;
        foreach (var st in stages)
        {
            foreach (var m in Members)
            {
                if (!st.Structs.Contains(m.Id)) continue;
                if (!(st.InitialStress && m.IgnoreFriction)) return true;
            }
        }
        return false;
    }
}

public sealed class ContactSplitNode
{
    public int Original { get; init; }
    public int Duplicate { get; init; }
    public long MemberId { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
}

public sealed class ContactPair
{
    public int Tag { get; init; }
    public long MemberId { get; init; }
    /// <summary>接触连到的土节点（左侧为原号，右侧为对分号）。</summary>
    public int SoilNode { get; init; }
    /// <summary>墙链上的原土节点。中介点和梁孪生都按这个号编码。</summary>
    public int OriginalSoil { get; init; }
    public int Bridge { get; init; }
    public int Twin { get; init; }
    public double Nx { get; init; }
    public double Ny { get; init; }
    public double Tx { get; init; }
    public double Ty { get; init; }
    /// <summary>节点罚刚度 N/m，已乘厚度和影响长度。</summary>
    public double KnNode { get; init; }
    public double KtNode { get; init; }
    public double Mu { get; init; }
    public double Trib { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    /// <summary>相对于当前链的方向，+1 为左侧，-1 为右侧。相邻链反向时共享节点的左右侧互换。</summary>
    public int Side { get; init; }
}

public sealed class ContactMemberSpec
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public double Mu { get; init; }
    public double Kn { get; init; }
    public double Kt { get; init; }
    public bool IgnoreFriction { get; init; }
    public List<int> Soils { get; init; } = new();
    /// <summary>埋入连续土体内部、土单元绕过端头的墙端节点。不对分、不建接触对，由梁孪生直接平动耦合承担端承。</summary>
    public HashSet<int> BondedTips { get; } = new();
}
