using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fortified;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

public sealed class MaintenanceCabinetExtension : DefModExtension
{
    public float chargePerDay = 50f;
    public float occupiedPowerConsumption = 500f;
}

public sealed class Building_MechMaintenanceCabinet : Building, IThingHolder
{
    private ThingOwner<Thing> innerContainer;
    private bool enteredAutomatically;

    public Building_MechMaintenanceCabinet()
    {
        // 1.7 Thing.DoTick ticks held contents automatically. Do not tick them again here.
        innerContainer = new ThingOwner<Thing>(this, oneStackOnly: true);
    }

    public CompAssignableToPawn_MechCabinet Assignment => GetComp<CompAssignableToPawn_MechCabinet>();
    public Pawn AssignedMech => Assignment.AssignedPawnsForReading.FirstOrDefault();
    public Pawn Occupant => innerContainer.Count > 0 ? innerContainer[0] as Pawn : null;
    private MaintenanceCabinetExtension Settings => def.GetModExtension<MaintenanceCabinetExtension>();
    public bool Operational => Spawned && Faction == Faction.OfPlayer &&
        this.TryGetComp<CompPowerTrader>()?.PowerOn == true &&
        this.TryGetComp<CompFlickable>()?.SwitchIsOn != false &&
        this.TryGetComp<CompBreakdownable>()?.BrokenDown != true;

    public override void PostMapInit()
    {
        base.PostMapInit();
        CompMaintenanceCabinetDataLink.RestoreCommanderProxy(Occupant);
    }

    public static IEnumerable<Building_MechMaintenanceCabinet> OnMap(Map map)
    {
        if (map == null) yield break;
        foreach (Thing thing in map.listerThings.ThingsOfDef(MaintenanceDefOf.DMS2_MechMaintenanceCabinet))
            if (thing is Building_MechMaintenanceCabinet cabinet) yield return cabinet;
    }

    public AcceptanceReport CanAccept(Pawn pawn)
    {
        if (!Spawned || Faction != Faction.OfPlayer) return "维护柜不可用。";
        if (innerContainer.Count != 0) return "维护柜已被占用。";
        if (pawn == null || !pawn.IsColonyMech || pawn.Dead || pawn.Downed || pawn.InMentalState)
            return "只能接收状态正常的殖民地机兵。";
        if (pawn.Map != Map) return "机兵不在本地图。";
        if (AssignedMech != pawn) return "请先将此维护柜指定给该机兵。";
        return AcceptanceReport.WasAccepted;
    }

    public bool TryAccept(Pawn pawn)
    {
        if (!CanAccept(pawn).Accepted || pawn.Drafted) return false;
        enteredAutomatically = MechMaintenanceUtility.AutoMaintenance(pawn);
        Map map = pawn.Map;
        IntVec3 oldPosition = pawn.Position;
        Rot4 oldRotation = pawn.Rotation;
        pawn.DeSpawn();
        if (!innerContainer.TryAdd(pawn))
        {
            GenSpawn.Spawn(pawn, oldPosition, map, oldRotation);
            return false;
        }
        CompMaintenanceCabinetDataLink.RestoreCommanderProxy(pawn);
        pawn.abilities ??= new Pawn_AbilityTracker(pawn);
        pawn.Rotation = Rotation.Opposite;
        Hediff_MechMaintenance.UpdateService(pawn, Operational, true);
        return true;
    }

    public string ReleaseBlockedReason()
    {
        if (!Spawned) return "维护柜未部署。";
        if (innerContainer.Count == 0) return "维护柜为空。";
        IntVec3 cell = InteractionCell;
        if (!cell.InBounds(Map) || !cell.Standable(Map) || cell.GetFirstPawn(Map) != null)
            return "操作点被阻挡，无法部署机兵。";
        return null;
    }

    public bool TryRelease(bool draft = true, bool notifyFailure = true)
    {
        string reason = ReleaseBlockedReason();
        if (reason != null)
        {
            if (notifyFailure) Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
            return false;
        }
        Thing held = innerContainer[0];
        Pawn pawn = held as Pawn;
        Hediff_MechMaintenance.UpdateService(pawn, false, false);
        if (!innerContainer.TryDrop(held, InteractionCell, Map, ThingPlaceMode.Direct, out _))
        {
            Hediff_MechMaintenance.UpdateService(pawn, Operational, false);
            return false;
        }
        enteredAutomatically = false;
        if (pawn != null && !pawn.Dead)
        {
            PawnComponentsUtility.AddComponentsForSpawn(pawn);
            if (draft && pawn.IsColonyMech && !pawn.Downed && pawn.drafter != null)
                pawn.drafter.Drafted = true;
            pawn.Rotation = Rotation.Opposite;
            pawn.Notify_Teleported();
        }
        return true;
    }

    private bool ReleaseForRemoval()
    {
        if (innerContainer.Count == 0) return true;
        if (!Spawned) return false;
        for (int i = innerContainer.Count - 1; i >= 0; i--)
        {
            Thing held = innerContainer[i];
            Pawn pawn = held as Pawn;
            Hediff_MechMaintenance.UpdateService(pawn, false, false);
            if (!innerContainer.TryDrop(held, Position, Map, ThingPlaceMode.Near, out _))
            {
                Hediff_MechMaintenance.UpdateService(pawn, Operational, false);
                return false;
            }
        }
        enteredAutomatically = false;
        return true;
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        if (!ReleaseForRemoval())
        {
            Messages.Message("附近没有可释放的位置，请先清理维护柜周围。", this, MessageTypeDefOf.RejectInput, false);
            return;
        }
        base.DeSpawn(mode);
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        if (!ReleaseForRemoval())
        {
            // Retain a live holder rather than orphaning or deleting its occupant.
            HitPoints = Mathf.Max(1, HitPoints);
            Log.WarningOnce("[DMS2] 维护柜无法安全释放内容物，保留柜体以保护机兵。", thingIDNumber ^ 0x41AC);
            return;
        }
        base.Destroy(mode);
    }

    protected override void Tick()
    {
        base.Tick();
        CompPowerTrader power = this.TryGetComp<CompPowerTrader>();
        if (power != null)
            power.PowerOutput = -(Occupant != null ? Settings.occupiedPowerConsumption : power.Props.PowerConsumption);

        Pawn pawn = Occupant;
        if (pawn == null) return;
        if (!pawn.IsColonyMech || pawn.InMentalState ||
            (enteredAutomatically && !MechMaintenanceUtility.AutoMaintenance(pawn)))
        {
            Hediff_MechMaintenance.UpdateService(pawn, false, false);
            if (this.IsHashIntervalTick(120)) TryRelease(false, false);
            return;
        }

        // Settle before changing between powered growth and unpowered decay.
        Hediff_MechMaintenance.UpdateService(pawn, Operational, Operational);
        if (Operational && pawn.needs?.energy != null)
            pawn.needs.energy.CurLevel += Settings.chargePerDay / MaintenanceProgress.TicksPerDay;
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction != Faction.OfPlayer) yield break;
        if (innerContainer.Count > 0)
        {
            Gizmo selectOccupant = Building.SelectContainedItemGizmo(this, Occupant);
            if (selectOccupant != null) yield return selectOccupant;
            var release = new Command_Action
            {
                defaultLabel = "部署",
                defaultDesc = "将机兵部署到维护柜操作点并自动征召。保留维护柜归属及整装待发状态。",
                icon = ContentFinder<Texture2D>.Get("UI/Commands/PodEject"),
                action = () => TryRelease()
            };
            string reason = ReleaseBlockedReason();
            if (reason != null) release.Disable(reason);
            yield return release;
        }
        else if (AssignedMech is Pawn pawn)
        {
            var enter = new Command_Action
            {
                defaultLabel = "返回维护柜",
                defaultDesc = "令归属机兵取消征召并返回此维护柜驻屯。",
                icon = ContentFinder<Texture2D>.Get("UI/Icons/WorkMode/Recharge"),
                action = () =>
                {
                    if (!CanAccept(pawn).Accepted) return;
                    if (pawn.drafter != null) pawn.drafter.Drafted = false;
                    pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(MaintenanceDefOf.DMS2_EnterMaintenanceCabinet, this), JobTag.Misc);
                }
            };
            AcceptanceReport report = CanAccept(pawn);
            if (!report.Accepted) enter.Disable(report.Reason);
            else if (!pawn.CanReserveAndReach(this, PathEndMode.InteractionCell, Danger.Some)) enter.Disable("无法到达或维护柜已被预约。");
            yield return enter;
        }
    }

    public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
    {
        foreach (FloatMenuOption option in base.GetFloatMenuOptions(selPawn)) yield return option;
        if (selPawn?.IsColonyMech != true) yield break;
        AcceptanceReport report = CanAccept(selPawn);
        if (!report.Accepted)
        {
            yield return new FloatMenuOption("进入维护柜：" + report.Reason, null);
            yield break;
        }
        if (!selPawn.CanReserveAndReach(this, PathEndMode.InteractionCell, Danger.Some))
        {
            yield return new FloatMenuOption("进入维护柜：无法到达或已被预约", null);
            yield break;
        }
        yield return new FloatMenuOption("进入维护柜", () =>
        {
            if (selPawn.drafter != null) selPawn.drafter.Drafted = false;
            selPawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(MaintenanceDefOf.DMS2_EnterMaintenanceCabinet, this), JobTag.Misc);
        });
    }

    public override string GetInspectString()
    {
        var text = new StringBuilder(base.GetInspectString());
        text.AppendInNewLine("归属机兵：" + (AssignedMech?.LabelShortCap ?? "未指定"));
        if (Occupant is Pawn pawn)
        {
            if (pawn.needs?.energy != null)
                text.AppendInNewLine("能量：" + pawn.needs.energy.CurLevelPercentage.ToStringPercent());
            if (pawn.health.hediffSet.HasHediff(MaintenanceDefOf.DMS2_MechReady))
                text.AppendInNewLine("整装待发：战场投放可用");
            else if (pawn.health.hediffSet.GetFirstHediffOfDef(MaintenanceDefOf.DMS2_MechMaintenance) is Hediff progress)
                text.AppendInNewLine("机兵保养：" + progress.SeverityLabel + (Operational ? "（保养中）" : "（未供电，衰减中）"));
            string blocked = ReleaseBlockedReason();
            if (blocked != null) text.AppendInNewLine(blocked);
        }
        return text.ToString();
    }

    public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
    {
        base.DynamicDrawPhaseAt(phase, drawLoc, flip);
        if (Occupant is Pawn pawn)
            pawn.Drawer.renderer.DynamicDrawPhaseAt(phase, drawLoc.WithYOffset(1f), Rotation.Opposite, true);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref innerContainer, "maintenanceOccupant", this);
        Scribe_Values.Look(ref enteredAutomatically, "enteredAutomatically", false);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            innerContainer ??= new ThingOwner<Thing>(this, oneStackOnly: true);
    }

    public ThingOwner GetDirectlyHeldThings() => innerContainer;
    public void GetChildHolders(List<IThingHolder> outChildren) =>
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, innerContainer);
}
