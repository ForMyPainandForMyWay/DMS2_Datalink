using Fortified;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

public sealed class CompProperties_MaintenanceCabinetDataLink : CompProperties_CompDataTrader
{
    public CompProperties_MaintenanceCabinetDataLink()
    {
        nodeKind = DataLinkNodeKind.MaintenanceCabinet;
        compClass = typeof(CompMaintenanceCabinetDataLink);
        RadioRange = 0;
    }
}

// 维护柜的有线指挥接入端。它不是无线 AP：只作为信号源，为柜内
// 指挥型机兵的下属提供现有数据链网络中的指挥信号。
public sealed class CompMaintenanceCabinetDataLink : CompDataTrader
{
    private Building_MechMaintenanceCabinet Cabinet => parent as Building_MechMaintenanceCabinet;
    private CompBuildingModifications Modifications => Cabinet?.GetComp<CompBuildingModifications>();

    public override bool IsSignalSource => true;
    public override bool NetworkEligible => Modifications?.HasDataLink == true;
    public override bool IsPowered => base.IsPowered && Cabinet?.Operational == true;

    // 数据链组件安装/卸载后，无需等到下一次网络重建。
    public override void CompTick()
    {
        base.CompTick();
        if (parent.IsHashIntervalTick(30)) RefreshNetworkEligibility();
    }

    public override bool ProvidesSignalFor(Pawn overseer)
    {
        Building_MechMaintenanceCabinet cabinet = Cabinet;
        if (cabinet == null || dataNet == null || !cabinet.Operational) return false;
        Pawn commander = cabinet.Occupant;
        if (!IsActiveCommander(commander)) return false;
        // Fortified 指挥机兵的下属把 dummy pawn 当作监管者，需要解析到
        // 实际驻屯的指挥机兵再比较。普通监管者则直接比较自身。
        return DataLinkNetManager.CommandSourceThing(overseer) == commander;
    }

    internal static bool IsDockedCommandActive(Pawn commander) =>
        commander != null && commander.ParentHolder is Building_MechMaintenanceCabinet cabinet &&
        cabinet.Occupant == commander &&
        cabinet.TryGetComp<CompMaintenanceCabinetDataLink>() is CompMaintenanceCabinetDataLink link &&
        link.ProvidesSignalFor(commander);

    internal static void RestoreCommanderProxy(Pawn pawn)
    {
        if (pawn is not IOverseer commander || commander.Comp?.dummyPawn is not Pawn proxy) return;

        // Fortified saves the proxy pawn and its control groups. Its hediff's
        // reference back to the commander is normally restored at pawn spawn.
        Hediff_Dummy link = proxy.health?.hediffSet?.GetFirstHediff<Hediff_Dummy>();
        if (link != null) link.overseer = commander;
        else commander.Comp.RecacheValues();
    }

    internal static bool InDockedDirectRange(Pawn commander, Map map, IntVec3 cell)
    {
        if (commander?.ParentHolder is not Building_MechMaintenanceCabinet cabinet || cabinet.Map != map ||
            !IsDockedCommandActive(commander)) return false;

        float radius = commander.GetComp<CompOverseer>().CurrentCommandRange;
        return radius > 0f && cabinet.Position.InHorDistOf(cell, radius);
    }

    internal static bool IsActiveCommander(Pawn pawn)
    {
        if (pawn == null || pawn.Dead || pawn.Downed || pawn.InMentalState) return false;
        if (pawn.needs?.energy?.IsLowEnergySelfShutdown == true) return false;
        CompOverseer overseer = pawn.TryGetComp<CompOverseer>();
        return overseer != null && overseer.MechanitorActive;
    }

    public override void PostDraw()
    {
        base.PostDraw();
        Building_MechMaintenanceCabinet cabinet = Cabinet;
        if (cabinet?.Spawned != true || cabinet.Map != Find.CurrentMap) return;

        Pawn commander = cabinet.Occupant;
        CompOverseer overseer = commander?.TryGetComp<CompOverseer>();
        if (overseer == null || (!Find.Selector.IsSelected(commander) &&
            overseer.dummyPawn?.mechanitor?.AnySelectedDraftedMechs != true)) return;
        if (!ProvidesSignalFor(commander)) return;

        // Fortified draws this ring from the commander only while it is spawned.
        // The cabinet is the visible anchor while the commander is inside.
        float radius = overseer.CurrentCommandRange;
        Map map = cabinet.Map;
        if (radius > 0f && radius < GenRadial.MaxRadialPatternRadius)
            GenDraw.DrawRadiusRing(cabinet.Position, radius, Color.white, cell => cell.InBounds(map));
    }

    public override string CompInspectStringExtra()
    {
        if (manager == null || Modifications?.HasDataLink != true) return null;
        if (dataNet == null) return "驻屯指挥：未接入数据链网络";
        if (!IsPowered) return "驻屯指挥：已接入数据链网络（未通电）";
        if (!IsActiveCommander(Cabinet?.Occupant)) return "驻屯指挥：已接入数据链网络（无可用指挥机兵）";
        return "驻屯指挥：已接入数据链网络";
    }
}
