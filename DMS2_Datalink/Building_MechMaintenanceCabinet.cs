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
    public float occupiedPowerConsumption = 100f;
    public int repairTicksPerPoint = 300;
}

public class Building_MechMaintenanceCabinet : Building, IThingHolder
{
    private static readonly CachedTexture DeployIcon = new("UI/Commands/PodEject");

    private const float DockedScale = 0.95f;
    private sealed class Bay
    {
        public Pawn owner;
        public bool automatic;
        public int repairTicks;
        public PawnDrawParms? prepared;
    }

    private readonly Bay[] bays;
    private float chargeWasteProduced;
    private Graphic frontFrame;
    private ThingOwner<Thing> innerContainer;

    public Building_MechMaintenanceCabinet() : this(1) { }

    protected Building_MechMaintenanceCabinet(int capacity)
    {
        bays = new Bay[capacity];
        for (int i = 0; i < capacity; i++) bays[i] = new Bay();
        // 1.7 Thing.DoTick ticks the shared holder's contents automatically.
        innerContainer = new ThingOwner<Thing>(this, oneStackOnly: capacity == 1);
    }

    public CompAssignableToPawn_MechCabinet Assignment => GetComp<CompAssignableToPawn_MechCabinet>();
    public Pawn AssignedMech => Assignment.AssignedPawnsForReading.FirstOrDefault();
    public Pawn Occupant => innerContainer.Count > 0 ? innerContainer[0] as Pawn : null;
    internal int Capacity => bays.Length;
    internal virtual Rot4 CabinetFacing => Rotation;
    internal virtual IntVec3 BayOffset(int index) => IntVec3.Zero;
    protected virtual Vector3 BayDrawCenter(int index, Vector3 drawLoc)
    {
        drawLoc.y = AltitudeLayer.BuildingBelowTop.AltitudeFor();
        return drawLoc;
    }

    internal bool Holds(Pawn pawn) => pawn != null && innerContainer.Contains(pawn);
    internal Pawn OwnerAt(int index) => Capacity == 1 ? AssignedMech : bays[index].owner;
    internal Pawn OccupantAt(int index) => Capacity == 1 ? Occupant :
        Holds(bays[index].owner) ? bays[index].owner : null;

    // The vanilla assignment list can sort on names. Store bay identities
    // separately so an assignment change never shifts a docked pawn.
    internal int BayOf(Pawn pawn)
    {
        if (pawn != null)
            for (int i = 0; i < Capacity; i++)
                if (OwnerAt(i) == pawn) return i;
        return -1;
    }

    internal int FreeBay(Pawn pawn = null)
    {
        int best = -1;
        int distance = int.MaxValue;
        for (int i = 0; i < Capacity; i++)
        {
            if (OwnerAt(i) != null || OccupantAt(i) != null) continue;
            if (Capacity == 1 || pawn?.Spawned != true) return i;
            IntVec3 spot = SpotAt(i);
            int d = pawn.Position.DistanceToSquared(spot);
            if (d >= distance || !spot.InBounds(Map) || !spot.Standable(Map) ||
                !pawn.CanReach(spot, PathEndMode.OnCell, Danger.Some)) continue;
            best = i;
            distance = d;
        }
        return best;
    }

    internal void SyncBays(Pawn incoming = null, int preferred = -1)
    {
        if (Capacity == 1) return;
        var assigned = Assignment.AssignedPawnsForReading;
        foreach (Bay bay in bays)
            if (bay.owner != null && !Holds(bay.owner) && !assigned.Contains(bay.owner))
                bay.owner = null;
        void Place(Pawn pawn, int index = -1)
        {
            if (pawn == null || BayOf(pawn) >= 0) return;
            if (index < 0 || bays[index].owner != null) index = FreeBay();
            if (index >= 0) bays[index].owner = pawn;
        }
        for (int i = 0; i < innerContainer.Count; i++) Place(innerContainer[i] as Pawn);
        if (incoming != null && assigned.Contains(incoming)) Place(incoming, preferred);
        foreach (Pawn pawn in assigned) Place(pawn);
    }

    internal IntVec3 SpotAt(int index) => Capacity == 1 ? InteractionCell :
        Position + BayOffset(index) + CabinetFacing.Opposite.FacingCell;

    internal IntVec3 EntryCell(Pawn pawn)
    {
        int index = BayOf(pawn);
        if (index < 0) index = FreeBay(pawn);
        return index >= 0 ? SpotAt(index) : IntVec3.Invalid;
    }

    private bool CanReachAssignedBay(Pawn pawn) => Capacity == 1
        ? pawn.CanReserveAndReach(this, PathEndMode.InteractionCell, Danger.Some)
        : pawn.CanReach(EntryCell(pawn), PathEndMode.OnCell, Danger.Some);

    private MaintenanceCabinetExtension Settings => def.GetModExtension<MaintenanceCabinetExtension>();
    internal CompBuildingModifications Modifications => GetComp<CompBuildingModifications>();
    public bool Operational => Spawned && Faction == Faction.OfPlayer &&
        this.TryGetComp<CompPowerTrader>()?.PowerOn == true &&
        this.TryGetComp<CompFlickable>()?.SwitchIsOn != false &&
        this.TryGetComp<CompBreakdownable>()?.BrokenDown != true;

    public override void PostMapInit()
    {
        base.PostMapInit();
        SyncBays();
        for (int i = 0; i < innerContainer.Count; i++)
        {
            if (innerContainer[i] is not Pawn pawn) continue;
            // Old saves may already contain a docked mech with an untimed AP effect.
            DataLinkNetManager.ClearLatency(pawn);
            CompMaintenanceCabinetDataLink.RestoreCommanderProxy(pawn);
        }
    }

    public static IEnumerable<Building_MechMaintenanceCabinet> OnMap(Map map)
    {
        if (map == null) yield break;
        foreach (ThingDef type in CabinetTypes())
        foreach (Thing thing in map.listerThings.ThingsOfDef(type))
            if (thing is Building_MechMaintenanceCabinet cabinet) yield return cabinet;
    }

    private static IEnumerable<ThingDef> CabinetTypes()
    {
        yield return MaintenanceDefOf.DMS2_MechMaintenanceCabinet;
        yield return MaintenanceDefOf.DMS2_MechMaintenanceCabinetRow;
        yield return MaintenanceDefOf.DMS2_MechMaintenanceCabinetMedium;
        yield return MaintenanceDefOf.DMS2_MechMaintenanceCabinetLarge;
    }

    internal bool Fits(Pawn pawn) => pawn.RaceProps.mechWeightClass?.defName switch
    {
        "Light" or "Medium" => def.size.x == 1,
        "Heavy" => def.size.x == 2,
        "UltraHeavy" => def.size.x == 3,
        _ => false
    };

    public AcceptanceReport CanAccept(Pawn pawn, bool allowUnassigned = false)
    {
        if (!Spawned || Faction != Faction.OfPlayer) return "维护柜不可用。";
        if (innerContainer.Count >= Capacity) return "维护柜已满。";
        if (pawn == null || !pawn.IsColonyMech || pawn.Dead || pawn.Downed || pawn.InMentalState)
            return "只能接收状态正常的殖民地机兵。";
        if (pawn.Map != Map) return "机兵不在本地图。";
        if (!Fits(pawn)) return "机兵体型与维护柜尺寸不匹配。";
        int index = BayOf(pawn);
        if (index < 0 && allowUnassigned) index = FreeBay(pawn);
        if (index < 0) return "请先将此维护柜指定给该机兵。";
        if (OccupantAt(index) != null) return "该机位已被占用。";
        return AcceptanceReport.WasAccepted;
    }

    public bool TryAccept(Pawn pawn)
    {
        if (!CanAccept(pawn).Accepted || pawn.Drafted) return false;
        int index = BayOf(pawn);
        bool automatic = MechMaintenanceUtility.AutoMaintenance(pawn);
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
        bays[index].automatic = automatic;
        pawn.Rotation = CabinetFacing.Opposite;
        Hediff_MechMaintenance.UpdateService(pawn, Operational, true);
        return true;
    }

    public string ReleaseBlockedReason() => ReleaseBlockedReason(Occupant);

    private string ReleaseBlockedReason(Pawn pawn)
    {
        if (!Spawned) return "维护柜未部署。";
        if (!Holds(pawn)) return "机位为空。";
        int index = Capacity == 1 ? 0 : BayOf(pawn);
        if (index < 0) return "未找到对应的机位。";
        IntVec3 cell = SpotAt(index);
        if (!cell.InBounds(Map) || !cell.Standable(Map) || cell.GetFirstPawn(Map) != null)
            return "操作点被阻挡，无法部署机兵。";
        return null;
    }

    public bool TryRelease(bool draft = true, bool notifyFailure = true) =>
        TryRelease(Occupant, draft, notifyFailure);

    internal bool TryRelease(Pawn pawn, bool draft = true, bool notifyFailure = true)
    {
        string reason = ReleaseBlockedReason(pawn);
        if (reason != null)
        {
            if (notifyFailure) Messages.Message(reason, this, MessageTypeDefOf.RejectInput, false);
            return false;
        }
        int index = Capacity == 1 ? 0 : BayOf(pawn);
        Hediff_MechMaintenance.UpdateService(pawn, false, false);
        if (!innerContainer.TryDrop(pawn, SpotAt(index), Map, ThingPlaceMode.Direct, out _))
        {
            Hediff_MechMaintenance.UpdateService(pawn, Operational, false);
            return false;
        }
        FinishDeparture(index);
        CompleteDeployment(pawn, CabinetFacing.Opposite, draft);
        return true;
    }

    internal bool TryReleaseAll(bool draft = true, bool notifyFailure = true)
    {
        var occupants = new List<Pawn>();
        for (int i = 0; i < Capacity; i++)
            if (OccupantAt(i) is Pawn pawn) occupants.Add(pawn);
        if (occupants.Count == 0)
        {
            if (notifyFailure)
                Messages.Message("没有可部署的驻屯机兵。", this, MessageTypeDefOf.RejectInput, false);
            return false;
        }
        string blocked = ReleaseAllBlockedReason();
        if (blocked != null)
        {
            if (notifyFailure)
                Messages.Message("无法全部部署：" + blocked, this, MessageTypeDefOf.RejectInput, false);
            return false;
        }
        bool allReleased = true;
        foreach (Pawn pawn in occupants)
            if (!TryRelease(pawn, draft, false))
            {
                allReleased = false;
                if (notifyFailure)
                    Messages.Message($"{pawn.LabelShortCap} 未能部署，请检查其操作点。",
                        this, MessageTypeDefOf.RejectInput, false);
            }
        return allReleased;
    }

    private string ReleaseAllBlockedReason()
    {
        bool hasOccupant = false;
        for (int i = 0; i < Capacity; i++)
        {
            Pawn pawn = OccupantAt(i);
            if (pawn == null) continue;
            hasOccupant = true;
            string reason = ReleaseBlockedReason(pawn);
            if (reason != null) return $"{(Capacity == 1 ? "" : $"{i + 1} 号位：")}{reason}";
        }
        return hasOccupant ? null : "没有可部署的驻屯机兵。";
    }

    internal static void CompleteDeployment(Pawn pawn, Rot4 facing, bool draft)
    {
        if (pawn is { Spawned: true, Dead: false })
        {
            PawnComponentsUtility.AddComponentsForSpawn(pawn);
            if (draft && pawn.IsColonyMech && !pawn.Downed && !pawn.InMentalState && pawn.drafter != null)
                pawn.drafter.Drafted = true;
            pawn.Rotation = facing;
            pawn.Notify_Teleported();
        }
    }

    private void FinishDeparture(int index)
    {
        if (index < 0) return;
        bays[index].automatic = false;
        bays[index].repairTicks = 0;
        bays[index].prepared = null;
        Modifications.SupplyAt(index).Cancel(this);
    }

    private static bool CanService(Pawn pawn) => pawn is { Dead: false, IsColonyMech: true, InMentalState: false };

    private void AccumulateChargingWaste(Pawn pawn, float energyAdded, float maxEnergy)
    {
        if (!Modifications.HasEcoModule)
        {
            chargeWasteProduced += BuildingPowerMath.ChargeWaste(energyAdded, maxEnergy,
                pawn.GetStatValue(StatDefOf.WastepacksPerRecharge));
        }
        int wholePacks = Mathf.FloorToInt(chargeWasteProduced);
        if (wholePacks <= 0) return;
        chargeWasteProduced -= wholePacks;
        DropWastepacks(wholePacks);
    }

    private void DropWastepacks(int count)
    {
        while (count > 0)
        {
            int stack = Mathf.Min(count, ThingDefOf.Wastepack.stackLimit);
            Thing waste = ThingMaker.MakeThing(ThingDefOf.Wastepack);
            waste.stackCount = stack;
            if (GenPlace.TryPlaceThing(waste, Position, Map, ThingPlaceMode.Near))
            {
                count -= stack;
                continue;
            }
            waste.Destroy();
            chargeWasteProduced += count;
            Log.WarningOnce("[DMS2] 维护柜无法放置充电产生的有毒垃圾包，稍后重试。",
                thingIDNumber ^ 0xE3A5);
            return;
        }
    }

    private bool ReleaseForRemoval()
    {
        if (innerContainer.Count == 0) return true;
        if (!Spawned) return false;
        for (int i = innerContainer.Count - 1; i >= 0; i--)
        {
            Thing held = innerContainer[i];
            Pawn pawn = held as Pawn;
            int index = Capacity == 1 ? 0 : BayOf(pawn);
            Hediff_MechMaintenance.UpdateService(pawn, false, false);
            if (!innerContainer.TryDrop(held, Position, Map, ThingPlaceMode.Near, out _))
            {
                Hediff_MechMaintenance.UpdateService(pawn, Operational, false);
                return false;
            }
            FinishDeparture(index);
        }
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
        bool operational = Operational;
        CompPowerTrader power = this.TryGetComp<CompPowerTrader>();
        if (power != null)
        {
            float idle = power.Props.PowerConsumption / Capacity;
            power.PowerOutput = -((Capacity - innerContainer.Count) * idle +
                innerContainer.Count * Settings.occupiedPowerConsumption);
        }

        if (this.IsHashIntervalTick(120))
        {
            SyncBays();
            // Old saves can have heavy mechs in the original single cabinet.
            for (int i = 0; i < Capacity; i++)
                if (OwnerAt(i) is Pawn owner && !Fits(owner) &&
                    (!Holds(owner) || TryRelease(owner, false, false)))
                    Assignment.TryUnassignPawn(owner);
        }

        for (int i = 0; i < Capacity; i++)
            if (OccupantAt(i) is Pawn pawn) ServicePawn(pawn, bays[i], operational);
    }

    private void ServicePawn(Pawn pawn, Bay bay, bool operational)
    {
        if (!Fits(pawn) || !pawn.IsColonyMech || pawn.InMentalState ||
            (bay.automatic && !MechMaintenanceUtility.AutoMaintenance(pawn)))
        {
            Hediff_MechMaintenance.UpdateService(pawn, false, false);
            if (this.IsHashIntervalTick(120)) TryRelease(pawn, false, false);
            return;
        }

        // Settle before changing between powered growth and unpowered decay.
        Hediff_MechMaintenance.UpdateService(pawn, operational, operational);
        if (operational && pawn.needs?.energy != null)
        {
            Need_MechEnergy energy = pawn.needs.energy;
            float before = energy.CurLevel;
            float maxEnergy = energy.MaxLevel;
            energy.CurLevel = Mathf.Min(maxEnergy, before + Settings.chargePerDay / MaintenanceProgress.TicksPerDay);
            float added = energy.CurLevel - before;
            if (added > 0f) AccumulateChargingWaste(pawn, added, maxEnergy);
        }
        if (operational && Modifications.HasRepairModule && CanService(pawn) &&
            ++bay.repairTicks >= Settings.repairTicksPerPoint)
        {
            bay.repairTicks = 0;
            MaintenanceRepairs.RepairPoint(pawn);
        }
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction != Faction.OfPlayer) yield break;
        for (int i = 0; i < Capacity; i++)
            foreach (Gizmo command in BayCommands(i)) yield return command;
        if (Capacity > 1)
        {
            for (int i = 0; i < Capacity; i++) yield return DeployBayCommand(i);
            yield return DeployAllCommand();
        }
        else if (OccupantAt(0) != null)
        {
            yield return DeployBayCommand(0);
        }
    }

    private IEnumerable<Gizmo> BayCommands(int index)
    {
        string slot = Capacity == 1 ? "" : $"{index+1} 号位 · ";
        if (OccupantAt(index) is Pawn held)
        {
            Gizmo selectOccupant = Building.SelectContainedItemGizmo(this, held);
            if (selectOccupant != null) yield return selectOccupant;
        }
        else if (OwnerAt(index) is Pawn pawn)
        {
            var enter = new Command_Action
            {
                groupable = Capacity == 1,
                defaultLabel = slot + "返回维护柜",
                defaultDesc = $"令{pawn.LabelShortCap}取消征召并返回此维护柜驻屯。",
                icon = MaintenanceDefOf.DMS2_AutoMaintenance.uiIcon,
                action = () =>
                {
                    if (!CanAccept(pawn).Accepted) return;
                    if (pawn.drafter != null) pawn.drafter.Drafted = false;
                    pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(MaintenanceDefOf.DMS2_EnterMaintenanceCabinet, this), JobTag.Misc);
                }
            };
            AcceptanceReport report = CanAccept(pawn);
            if (!report.Accepted) enter.Disable(report.Reason);
            else if (!CanReachAssignedBay(pawn)) enter.Disable("无法到达或维护柜已被预约。");
            yield return enter;
        }
    }

    private Gizmo DeployBayCommand(int index)
    {
        Pawn held = OccupantAt(index);
        string slot = Capacity == 1 ? "" : $"{index + 1} 号位 · ";
        var release = new Command_Action
        {
            groupable = Capacity == 1,
            defaultLabel = slot + "部署",
            defaultDesc = held != null
                ? $"将{held.LabelShortCap}部署到机位操作点并自动征召。保留维护柜归属及整装待发状态。"
                : "该机位没有驻屯机兵。",
            icon = DeployIcon.Texture,
            action = () =>
            {
                if (OccupantAt(index) is Pawn pawn) TryRelease(pawn);
            }
        };
        if (held == null) release.Disable("该机位没有驻屯机兵。");
        else
        {
            string reason = ReleaseBlockedReason(held);
            if (reason != null) release.Disable(reason);
        }
        return release;
    }

    private Gizmo DeployAllCommand()
    {
        var deployAll = new Command_Action
        {
            groupable = false,
            defaultLabel = "全部部署",
            defaultDesc = "将三个机位中驻屯的机兵全部部署到各自的操作点并自动征召。保留维护柜归属及整装待发状态。",
            icon = DeployIcon.Texture,
            action = () => TryReleaseAll()
        };
        string reason = ReleaseAllBlockedReason();
        if (reason != null) deployAll.Disable(reason);
        return deployAll;
    }

    public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
    {
        foreach (FloatMenuOption option in base.GetFloatMenuOptions(selPawn)) yield return option;
        if (selPawn != null && Faction == Faction.OfPlayer &&
            MechanitorUtility.IsMechanitor(selPawn))
            for (int i = 0; i < Capacity; i++)
                if (OccupantAt(i) is Pawn mech) yield return RepairOccupantOption(selPawn, mech, i);

        if (selPawn?.IsColonyMech != true) yield break;
        AcceptanceReport report = CanAccept(selPawn);
        if (!report.Accepted)
        {
            yield return new FloatMenuOption("进入维护柜：" + report.Reason, null);
            yield break;
        }
        if (!CanReachAssignedBay(selPawn))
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

    private FloatMenuOption RepairOccupantOption(Pawn mechanitor, Pawn mech, int index)
    {
        string label = Capacity == 1 ? "维修柜内机兵" : $"维修 {index+1} 号位 · {mech.LabelShortCap}";
        if (!JobDriver_RepairCabinetMech.CanWorkOn(mechanitor, this, mech))
            return new FloatMenuOption(label + "：无法执行维修", null);
        if (!MechRepairUtility.CanRepair(mech))
            return new FloatMenuOption(label + "：机兵无需维修", null);
        if (this.IsForbidden(mechanitor) || !mechanitor.CanReserveAndReach(this, PathEndMode.Touch, Danger.Some))
            return new FloatMenuOption(label + "：维护柜禁止使用、无法到达或已被预约", null);

        return new FloatMenuOption(label, () => mechanitor.jobs.TryTakeOrderedJob(
            JobMaker.MakeJob(MaintenanceDefOf.DMS2_RepairCabinetMech, this, mech), JobTag.Misc));
    }

    public override string GetInspectString()
    {
        var text = new StringBuilder(base.GetInspectString());
        if (Capacity > 1)
        {
            for (int i = 0; i < Capacity; i++)
            {
                string owner = OwnerAt(i)?.LabelShortCap ?? "未指定";
                string line = $"{i+1} 号位　{owner}";
                if (OccupantAt(i) is Pawn held && ReleaseBlockedReason(held) is string blocked)
                    line += "　" + blocked;
                text.AppendInNewLine(line);
            }
            return text.ToString();
        }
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

    internal string RepairStatus(int index)
    {
        Pawn pawn = OccupantAt(index);
        if (!CanService(pawn)) return "DMS2_CabinetWaitingForMech".Translate();
        if (!Operational) return "DMS2_CabinetPaused".Translate();
        if (MaintenanceRepairs.FindInjury(pawn) is Hediff_Injury injury)
            return "DMS2_CabinetRepairing".Translate(injury.LabelBase,
                ((float)bays[index].repairTicks / Settings.repairTicksPerPoint).ToStringPercent());
        if (MaintenanceRepairs.FindDamagedArmor(pawn) is Apparel armor)
            return "DMS2_CabinetRepairingArmor".Translate(armor.LabelCap, armor.HitPoints, armor.MaxHitPoints);
        return "DMS2_CabinetNoRepairs".Translate();
    }

    public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
    {
        base.DynamicDrawPhaseAt(phase, drawLoc, flip);
        if (innerContainer.Count == 0) return;
        Rot4 facing = flip ? Rotation.Opposite : Rotation;
        Rot4 pawnFacing = flip ? CabinetFacing : CabinetFacing.Opposite;
        for (int i = 0; i < Capacity; i++)
        {
            if (OccupantAt(i) is not Pawn pawn) continue;
            PawnRenderer renderer = pawn.Drawer.renderer;
            if (phase == DrawPhase.EnsureInitialized)
            {
                renderer.EnsureGraphicsInitialized();
                continue;
            }
            Bay bay = bays[i];
            Vector3 center = BayDrawCenter(i, drawLoc);
            if (phase == DrawPhase.ParallelPreDraw)
            {
                bay.prepared = PrepareOccupant(pawn, center, pawnFacing);
                continue;
            }
            if (bay.prepared?.pawn != pawn)
            {
                renderer.EnsureGraphicsInitialized();
                bay.prepared = PrepareOccupant(pawn, center, pawnFacing);
            }
            renderer.renderTree.Draw(bay.prepared.Value);
            bay.prepared = null;
        }
        if (phase == DrawPhase.EnsureInitialized || phase == DrawPhase.ParallelPreDraw) return;

        // The map mesh and placement ghost use the complete empty cabinet.
        // Only the near frame needs a second pass in front of the occupant.
        GraphicData data = def.graphicData;
        frontFrame ??= GraphicDatabase.Get<Graphic_Multi>(data.texPath + "_Front",
            ShaderDatabase.Cutout, data.drawSize, Color.white);
        drawLoc.y = AltitudeLayer.BuildingOnTop.AltitudeFor(0.5f);
        frontFrame.Draw(drawLoc + data.DrawOffsetForRot(facing), facing, this);
    }

    // Maximum sprite span in cells, measured against the outer posts in all four
    // views. The foreground hides the overlap with the lintel, rails and sill.
    private static float SingleCabinetSpan(string race) => race switch
    {
        "DMS_Mech_Siegebreaker" => 0.85f,
        "DMS_Mech_Falcon" or "DMS_Mech_Noctula" => 0.90f,
        "DMS_Mech_Gladiator" => 0.91f,
        "DMS_Mech_Sniper" => 0.94f,
        "DMS_Mech_Lanius" => 0.96f,
        _ => 1.05f
    };

    private static (float scale, float centerOffset) DockedLayout(int cabinetWidth, Vector2 size, string race)
    {
        float span = Mathf.Max(size.x, size.y);
        // Keep the original fit for the ultra-heavy cabinet.
        if (cabinetWidth == 3)
            return (2.85f / Mathf.Max(2.85f, span), 0.165f);

        float limit = cabinetWidth == 1 ? SingleCabinetSpan(race) : 1.90f;
        float scale = span * DockedScale > limit ? limit / span : DockedScale;
        return (scale, cabinetWidth == 1 ? 0.055f : 0.085f);
    }

    private PawnDrawParms PrepareOccupant(Pawn pawn, Vector3 center, Rot4 facing)
    {
        // Scale the whole render tree locally, including equipment, without modifying shared graphics.
        PawnRenderer renderer = pawn.Drawer.renderer;
        Vector2 size = renderer.BodyGraphic?.drawSize ?? Vector2.one;
        var (scale, centerOffset) = DockedLayout(def.size.x, size, pawn.def.defName);
        center.z += centerOffset;
        PawnDrawParms parms = PawnDrawParms.DefaultFor(pawn);
        parms.facing = facing;
        parms.flags |= PawnRenderFlags.NeverAimWeapon;
        parms.rotDrawMode = renderer.CurRotDrawMode;
        parms.matrix = Matrix4x4.TRS(center, Quaternion.identity, new Vector3(scale, 1f, scale));
        renderer.renderTree.ParallelPreDraw(parms);
        return parms;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref innerContainer, "maintenanceOccupant", this);
        // Keep the original save keys on single-occupant cabinets.
        for (int i = 0; i < Capacity; i++)
        {
            string suffix = i == 0 ? "" : i.ToString();
            if (Capacity > 1) Scribe_References.Look(ref bays[i].owner, "bayOwner" + i);
            Scribe_Values.Look(ref bays[i].automatic, "enteredAutomatically" + suffix, false);
            Scribe_Values.Look(ref bays[i].repairTicks, "repairTicks" + suffix);
        }
        Scribe_Values.Look(ref chargeWasteProduced, "chargeWasteProduced");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            innerContainer ??= new ThingOwner<Thing>(this, oneStackOnly: Capacity == 1);
    }

    public ThingOwner GetDirectlyHeldThings() => innerContainer;
    public void GetChildHolders(List<IThingHolder> outChildren) =>
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, innerContainer);
}
