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
    public float chargePerDay = Building_MechCharger.ChargePerDay;
    public float occupiedPowerConsumption = 100f;
    public int repairTicksPerPoint; // Optional explicit override for custom cabinets.

    internal int RepairIntervalFor(int cabinetWidth)
    {
        if (repairTicksPerPoint > 0) return repairTicksPerPoint;
        // Use unrotated width. The 1x3 row has three standard bays.
        int craftingLevel = cabinetWidth switch { 2 => 10, 3 => 5, _ => 15 };
        // Vanilla MechRepairSpeed and JobDriver_RepairMech, without pawn modifiers.
        return Mathf.RoundToInt(120f / (0.8f + 0.1f * craftingLevel));
    }
}

public class Building_MechMaintenanceCabinet : Building, IThingHolder
{
    internal static readonly CachedTexture DeployIcon = new("UI/Icons/DMSDataLink/Deploy");

    private sealed class Bay
    {
        public Pawn owner;
        public bool automatic;
        public bool ammoRequested;
        public bool needsAmmo;
        public int repairTicks;
        public bool? autoRepairActive;
        public bool manualRepairThisTick;
        public Effecter repairEffect;
        public PawnDrawParms? prepared;

        public void StopRepairEffect()
        {
            repairEffect?.Cleanup();
            repairEffect = null;
        }
    }

    private readonly Bay[] bays;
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
    protected internal virtual Vector3 BayDrawCenter(int index, Vector3 drawLoc)
    {
        drawLoc.y = AltitudeLayer.BuildingBelowTop.AltitudeFor();
        drawLoc.z += def.size.x switch { 1 => 0.055f, 3 => 0.35f, _ => 0.12f };
        return drawLoc;
    }

    internal bool Holds(Pawn pawn) => pawn != null && innerContainer.Contains(pawn);
    internal Pawn OwnerAt(int index) => Capacity == 1 ? AssignedMech : bays[index].owner;
    internal Pawn OccupantAt(int index) => Capacity == 1 ? Occupant :
        Holds(bays[index].owner) ? bays[index].owner : null;

    internal bool NeedsAmmoAt(int index) => bays[index].needsAmmo;
    internal bool HasAmmoRequest => System.Array.Exists(bays, static bay => bay.ammoRequested);
    internal bool AmmoRequestedAt(int index) => bays[index].ammoRequested;
    internal void RequestAmmo(int index, bool requested) =>
        bays[index].ammoRequested = requested && bays[index].needsAmmo;

    internal void RefreshAmmoNeed(int index)
    {
        Bay bay = bays[index];
        bay.needsAmmo = OccupantAt(index) is { health: not null, Dead: false, inventory: not null } mech &&
            CeAmmoAdapter.Available && CabinetAmmoUtility.NeedsAmmo(mech);
        if (!bay.needsAmmo) bay.ammoRequested = false;
    }

    // The vanilla assignment list can sort on names. Store bay identities
    // separately so an assignment change never shifts a docked pawn.
    internal int BayOf(Pawn pawn)
    {
        if (pawn != null)
            for (int i = 0; i < Capacity; i++)
                if (OwnerAt(i) == pawn) return i;
        return -1;
    }

    internal int FreeBay(Pawn pawn = null, int distance = int.MaxValue)
    {
        int best = -1;
        for (int i = 0; i < Capacity; i++)
        {
            if (OwnerAt(i) != null || OccupantAt(i) != null) continue;
            if (pawn?.Spawned != true) return i;
            IntVec3 spot = SpotAt(i);
            int d = pawn.Position.DistanceToSquared(spot);
            if (d >= distance || !CanReachEntry(pawn, spot)) continue;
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

    internal virtual IntVec3 SpotAt(int index) => Capacity == 1 ? InteractionCell :
        Position + BayOffset(index) + CabinetFacing.Opposite.FacingCell;

    // Only the assigned bay is exclusive. A builder can reserve the cabinet
    // itself while a mech walks to its entry cell.
    private bool CanReachEntry(Pawn pawn, IntVec3 spot) =>
        spot.InBounds(Map) && spot.Standable(Map) && pawn.CanReach(spot, PathEndMode.OnCell, Danger.Some);

    internal AcceptanceReport CanReturn(Pawn pawn, string unreachableKey = "DMS2_CabinetUnreachableOrReserved")
    {
        AcceptanceReport report = CanAccept(pawn);
        if (!report.Accepted) return report;
        if (this.IsForbidden(pawn) || !CanReachEntry(pawn, SpotAt(BayOf(pawn))))
            return unreachableKey.Translate();
        return AcceptanceReport.WasAccepted;
    }

    private void OrderReturn(Pawn pawn)
    {
        // A float menu can outlive its assignment or a clear path.
        if (!CanReturn(pawn).Accepted) return;
        if (pawn.drafter != null) pawn.drafter.Drafted = false;
        pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(MaintenanceDefOf.DMS2_EnterMaintenanceCabinet, this), JobTag.Misc);
    }

    private MaintenanceCabinetExtension Settings => def.GetModExtension<MaintenanceCabinetExtension>();
    private int RepairTicksPerPoint => Settings.RepairIntervalFor(def.size.x);
    internal CompBuildingModifications Modifications => GetComp<CompBuildingModifications>();
    internal CompCabinetWasteContainer WasteContainer => GetComp<CompCabinetWasteContainer>();
    internal bool CanCharge => Operational && WasteContainer?.IsFullOfWaste != true;
    public bool Operational => Spawned && Faction == Faction.OfPlayer &&
        this.TryGetComp<CompPowerTrader>()?.PowerOn == true &&
        this.TryGetComp<CompFlickable>()?.SwitchIsOn != false &&
        this.TryGetComp<CompBreakdownable>()?.BrokenDown != true;

    public override void PostMapInit()
    {
        base.PostMapInit();
        SyncBays();
        for (int i = 0; i < Capacity; i++) RefreshAmmoNeed(i);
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
        yield return MaintenanceDefOf.DMS2_MechMaintenanceCabinetMediumRow;
        yield return MaintenanceDefOf.DMS2_MechMaintenanceCabinetLargeRow;
    }

    internal bool Fits(Pawn pawn) => pawn.RaceProps.mechWeightClass is { } weight &&
        def.building.requiredMechWeightClasses.NotNullAndContains(weight);

    internal AcceptanceReport CanHouse(Pawn pawn)
    {
        if (!Spawned || Faction != Faction.OfPlayer) return "DMS2_CabinetUnavailable".Translate();
        if (innerContainer.Count >= Capacity) return "DMS2_CabinetFull".Translate();
        if (pawn == null || !pawn.IsColonyMech || pawn.Dead || pawn.Downed || pawn.InMentalState)
            return "DMS2_CabinetOnlyHealthyMech".Translate();
        if (pawn.Map != Map) return "DMS2_CabinetMechNotOnMap".Translate();
        if (!Fits(pawn)) return "DMS2_CabinetWrongSize".Translate();
        return AcceptanceReport.WasAccepted;
    }

    public AcceptanceReport CanAccept(Pawn pawn, bool allowUnassigned = false)
    {
        AcceptanceReport report = CanHouse(pawn);
        if (!report.Accepted) return report;
        int index = BayOf(pawn);
        if (index < 0 && allowUnassigned) index = FreeBay(pawn);
        if (index < 0) return "DMS2_CabinetNotAssigned".Translate();
        if (OccupantAt(index) != null) return "DMS2_CabinetBayOccupied".Translate();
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
        RefreshAmmoNeed(index);
        RequestAmmo(index, automatic && !Modifications.HasOnlineAmmoSupply);
        pawn.Rotation = CabinetFacing.Opposite;
        Hediff_MechMaintenance.UpdateService(pawn, Operational, true);
        return true;
    }

    public string ReleaseBlockedReason() => ReleaseBlockedReason(Occupant);

    private string ReleaseBlockedReason(Pawn pawn)
    {
        if (!Spawned) return "DMS2_CabinetNotPlaced".Translate();
        if (!Holds(pawn)) return "DMS2_CabinetBayEmpty".Translate();
        int index = Capacity == 1 ? 0 : BayOf(pawn);
        if (index < 0) return "DMS2_CabinetBayNotFound".Translate();
        IntVec3 cell = SpotAt(index);
        if (!cell.InBounds(Map) || !cell.Standable(Map) || cell.GetFirstPawn(Map) != null)
            return "DMS2_CabinetSpotBlocked".Translate();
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
                Messages.Message("DMS2_CabinetNoDockedMech".Translate(), this, MessageTypeDefOf.RejectInput, false);
            return false;
        }
        string blocked = ReleaseAllBlockedReason();
        if (blocked != null)
        {
            if (notifyFailure)
                Messages.Message("DMS2_LabelWithReason".Translate("DMS2_DeployAll".Translate(), blocked), this,
                    MessageTypeDefOf.RejectInput, false);
            return false;
        }
        bool allReleased = true;
        foreach (Pawn pawn in occupants)
            if (!TryRelease(pawn, draft, false))
            {
                allReleased = false;
                if (notifyFailure)
                    Messages.Message("DMS2_CabinetDeployFailed".Translate(pawn.LabelShortCap),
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
            if (reason != null)
                return Capacity == 1
                    ? reason
                    : "DMS2_LabelWithReason".Translate("DMS2_CabinetBayName".Translate(i + 1), reason).ToString();
        }
        return hasOccupant ? null : "DMS2_CabinetNoDockedMech".Translate();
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

    internal void FinishDeparture(int index)
    {
        if (index < 0) return;
        Map?.GetComponent<CabinetDeploymentQueue>()?.Cancel(this, index);
        bays[index].automatic = false;
        bays[index].needsAmmo = false;
        bays[index].ammoRequested = false;
        bays[index].repairTicks = 0;
        bays[index].autoRepairActive = null;
        bays[index].manualRepairThisTick = false;
        bays[index].StopRepairEffect();
        bays[index].prepared = null;
        Modifications.SupplyAt(index).Cancel(this);
    }

    private static bool CanService(Pawn pawn) => pawn is { Dead: false, IsColonyMech: true, InMentalState: false };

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
            Messages.Message("DMS2_CabinetReleaseNoSpace".Translate(), this, MessageTypeDefOf.RejectInput, false);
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
            if (innerContainer.Count > 0)
                for (int i = 0; i < Capacity; i++) RefreshAmmoNeed(i);
            // Old saves can have heavy mechs in the original single cabinet.
            for (int i = 0; i < Capacity; i++)
                if (OwnerAt(i) is Pawn owner && !Fits(owner) &&
                    (!Holds(owner) || TryRelease(owner, false, false)))
                    Assignment.TryUnassignPawn(owner);
        }

        // Feeder-equipped cabinets are ticked by the network manager. Other
        // cabinets have no port on that graph and can only use carried rounds.
        if (innerContainer.Count > 0 && this.IsHashIntervalTick(30) && !Modifications.HasAmmoFeeder)
        {
            if (operational) Modifications.TickSupply(Find.TickManager.TicksGame);
            else Modifications.CancelSupply();
        }

        for (int i = 0; i < Capacity; i++)
        {
            Bay bay = bays[i];
            if (OccupantAt(i) is Pawn pawn) ServicePawn(pawn, bay, operational);
            else bay.autoRepairActive = null;
            if (bay.autoRepairActive == true || bay.manualRepairThisTick) TickRepairEffect(i);
            else bay.StopRepairEffect();
            bay.manualRepairThisTick = false;
        }
    }

    private void ServicePawn(Pawn pawn, Bay bay, bool operational)
    {
        if (!Fits(pawn) || !pawn.IsColonyMech || pawn.InMentalState ||
            (bay.automatic && !MechMaintenanceUtility.AutoMaintenance(pawn)))
        {
            bay.autoRepairActive = null;
            Hediff_MechMaintenance.UpdateService(pawn, false, false);
            if (this.IsHashIntervalTick(120)) TryRelease(pawn, false, false);
            return;
        }

        // Settle before changing between powered growth and unpowered decay.
        Hediff_MechMaintenance.UpdateService(pawn, operational, operational);
        if (operational && pawn.needs?.energy is Need_MechEnergy energy &&
            energy.CurLevel < energy.MaxLevel && WasteContainer is { IsFullOfWaste: false } waste)
        {
            float before = energy.CurLevel;
            float maxEnergy = energy.MaxLevel;
            energy.CurLevel = Mathf.Min(maxEnergy, before + Settings.chargePerDay / MaintenanceProgress.TicksPerDay);
            float added = energy.CurLevel - before;
            if (added > 0f && !Modifications.HasEcoModule)
                waste.Accumulate(BuildingPowerMath.ChargeWaste(added, maxEnergy,
                    pawn.GetStatValue(StatDefOf.WastepacksPerRecharge)));
        }
        if (operational && Modifications.HasRepairModule && CanService(pawn))
            TickAutoRepair(pawn, bay);
        else bay.autoRepairActive = null;
    }

    private void TickAutoRepair(Pawn pawn, Bay bay)
    {
        // Recheck outside changes without scanning every hediff and armor piece each tick.
        if (!bay.autoRepairActive.HasValue || this.IsHashIntervalTick(30))
            bay.autoRepairActive = MaintenanceRepairs.NeedsRepair(pawn);
        if (!bay.autoRepairActive.Value)
        {
            bay.repairTicks = 0;
            return;
        }
        if (++bay.repairTicks >= RepairTicksPerPoint)
        {
            bay.repairTicks = 0;
            MaintenanceRepairs.RepairPoint(pawn);
            bay.autoRepairActive = MaintenanceRepairs.NeedsRepair(pawn);
        }
    }

    // Share one effect per bay even when a mechanitor assists the module.
    internal void NotifyManualRepair(Pawn mech)
    {
        int index = Capacity == 1 ? 0 : BayOf(mech);
        if (index >= 0 && OccupantAt(index) == mech) bays[index].manualRepairThisTick = true;
    }

    private void TickRepairEffect(int index)
    {
        Bay bay = bays[index];
        var target = new TargetInfo(Position + BayOffset(index), Map);
        if (bay.repairEffect == null)
        {
            Vector3 offset = BayDrawCenter(index, DrawPos) - target.CenterVector3;
            offset.y = 0f;
            bay.repairEffect = EffecterDefOf.MechRepairing.Spawn(target.Cell, Map, offset);
        }
        bay.repairEffect.EffectTick(target, target);
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo gizmo in base.GetGizmos()) yield return gizmo;
        if (!Spawned || Faction != Faction.OfPlayer) yield break;
        var selected = CabinetDeploymentQueue.Selection(this);
        if (selected == null) yield break;
        foreach (var action in Map.GetComponent<CabinetDeploymentQueue>().Commands(selected))
            yield return action;
        if (selected.Count > 1) yield break;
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
        if (OccupantAt(index) is Pawn held)
        {
            Gizmo selectOccupant = Building.SelectContainedItemGizmo(this, held);
            if (selectOccupant != null) yield return selectOccupant;
        }
        else if (OwnerAt(index) is Pawn pawn)
        {
            string returnLabel = "DMS2_CabinetReturnLabel".Translate();
            string label = Capacity == 1
                ? returnLabel
                : "DMS2_CabinetBayGizmoLabel".Translate(index + 1, returnLabel).ToString();
            var enter = new Command_Action
            {
                groupable = Capacity == 1,
                defaultLabel = label,
                defaultDesc = "DMS2_ReturnToCabinetDesc".Translate(pawn.LabelShortCap),
                icon = MaintenanceDefOf.DMS2_AutoMaintenance.uiIcon,
                action = () => OrderReturn(pawn)
            };
            AcceptanceReport report = CanReturn(pawn);
            if (!report.Accepted) enter.Disable(report.Reason);
            yield return enter;
        }
    }

    private Gizmo DeployBayCommand(int index)
    {
        Pawn held = OccupantAt(index);
        string deployLabel = "DMS2_Deploy".Translate();
        string label = Capacity == 1
            ? deployLabel
            : "DMS2_CabinetBayGizmoLabel".Translate(index + 1, deployLabel).ToString();
        var release = new Command_Action
        {
            groupable = Capacity == 1,
            defaultLabel = label,
            defaultDesc = held != null
                ? "DMS2_DeployMechDesc".Translate(held.LabelShortCap)
                : "DMS2_DeployEmptyBay".Translate(),
            icon = DeployIcon.Texture,
            action = () =>
            {
                if (OccupantAt(index) is Pawn pawn) TryRelease(pawn);
            }
        };
        if (held == null) release.Disable("DMS2_DeployEmptyBay".Translate());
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
            defaultLabel = "DMS2_DeployAll".Translate(),
            defaultDesc = (Capacity == 2 ? "DMS2_DoubleDeployAllDesc" : "DMS2_DeployAllDesc").Translate(),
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
        if (selPawn?.IsColonistPlayerControlled == true && Faction == Faction.OfPlayer &&
            CeAmmoAdapter.Available && !selPawn.WorkTypeIsDisabled(WorkTypeDefOf.Hauling) &&
            selPawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            for (int i = 0; i < Capacity; i++)
                if (NeedsAmmoAt(i) && OccupantAt(i) is Pawn target)
                    yield return WorkGiver_SupplyCabinetMech.OrderOption(selPawn, this, target, i);
        if (selPawn != null && Faction == Faction.OfPlayer &&
            MechanitorUtility.IsMechanitor(selPawn))
            for (int i = 0; i < Capacity; i++)
                if (OccupantAt(i) is Pawn mech) yield return RepairOccupantOption(selPawn, mech, i);

        if (selPawn?.IsColonyMech != true) yield break;
        AcceptanceReport report = CanReturn(selPawn, "DMS2_EnterCabinetUnreachable");
        if (!report.Accepted)
        {
            yield return new FloatMenuOption(
                "DMS2_LabelWithReason".Translate("DMS2_EnterCabinet".Translate(), report.Reason).ToString(), null);
            yield break;
        }
        yield return new FloatMenuOption("DMS2_EnterCabinet".Translate(), () => OrderReturn(selPawn));
    }

    private FloatMenuOption RepairOccupantOption(Pawn mechanitor, Pawn mech, int index)
    {
        string label = Capacity == 1
            ? "DMS2_RepairCabinetMech".Translate()
            : "DMS2_RepairBayMech".Translate(index + 1, mech.LabelShortCap).ToString();
        if (!JobDriver_RepairCabinetMech.CanWorkOn(mechanitor, this, mech))
            return new FloatMenuOption(
                "DMS2_LabelWithReason".Translate(label, "DMS2_RepairImpossible".Translate()).ToString(), null);
        if (!MechRepairUtility.CanRepair(mech))
            return new FloatMenuOption(
                "DMS2_LabelWithReason".Translate(label, "DMS2_RepairNotNeeded".Translate()).ToString(), null);
        if (this.IsForbidden(mechanitor) || !mechanitor.CanReserveAndReach(this, PathEndMode.Touch, Danger.Some))
            return new FloatMenuOption(
                "DMS2_LabelWithReason".Translate(label, "DMS2_RepairCabinetUnavailable".Translate()).ToString(), null);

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
                string owner = OwnerAt(i)?.LabelShortCap ?? "DMS2_UnassignedShort".Translate();
                string blockedSuffix = "";
                if (OccupantAt(i) is Pawn held && ReleaseBlockedReason(held) is string blocked)
                    blockedSuffix = "DMS2_CabinetInspectBayBlockedSuffix".Translate(blocked).ToString();
                string line = "DMS2_CabinetInspectBayLine".Translate(i + 1, owner, blockedSuffix);
                text.AppendInNewLine(line.ToString());
            }
            return text.ToString();
        }
        text.AppendInNewLine("DMS2_CabinetInspectAssigned".Translate(
            AssignedMech?.LabelShortCap ?? "DMS2_UnassignedShort".Translate()).ToString());
        if (Occupant is Pawn pawn)
        {
            if (pawn.needs?.energy != null)
                text.AppendInNewLine("DMS2_CabinetInspectEnergy".Translate(
                    pawn.needs.energy.CurLevelPercentage.ToStringPercent()).ToString());
            if (pawn.health.hediffSet.HasHediff(MaintenanceDefOf.DMS2_MechReady))
                text.AppendInNewLine("DMS2_CabinetInspectReady".Translate().ToString());
            else if (pawn.health.hediffSet.GetFirstHediffOfDef(MaintenanceDefOf.DMS2_MechMaintenance) is Hediff progress)
            {
                string suffix = Operational
                    ? "DMS2_CabinetServicingSuffix".Translate()
                    : "DMS2_CabinetDecayingSuffix".Translate();
                text.AppendInNewLine("DMS2_CabinetInspectService".Translate(progress.SeverityLabel, suffix).ToString());
            }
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
                ((float)bays[index].repairTicks / RepairTicksPerPoint).ToStringPercent());
        if (MaintenanceRepairs.FindMissingPart(pawn) is Hediff_MissingPart missing)
            return "DMS2_CabinetRepairing".Translate(missing.LabelBase,
                ((float)bays[index].repairTicks / RepairTicksPerPoint).ToStringPercent());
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
        frontFrame ??= GraphicDatabase.Get(data.graphicClass, data.texPath + "_Front",
            ShaderDatabase.Cutout, data.drawSize, Color.white, Color.white);
        drawLoc.y = AltitudeLayer.BuildingOnTop.AltitudeFor(0.5f);
        frontFrame.Draw(drawLoc + data.DrawOffsetForRot(facing), facing, this);
    }

    // Single and triple cabinets share the same bay width. Keep the tighter
    // limits for wide chassis so adjacent bays remain distinct.
    private static float SingleCabinetSpan(string race) => race switch
    {
        "DMS_Mech_Siegebreaker" => 0.89f,
        "DMS_Mech_Falcon" or "DMS_Mech_Noctula" => 0.94f,
        "DMS_Mech_Gladiator" => 0.96f,
        "DMS_Mech_Sniper" => 0.99f,
        "DMS_Mech_Lanius" => 1.01f,
        _ => 1.10f
    };

    private static float DockedScaleFor(int cabinetWidth, Vector2 size, string race)
    {
        float span = Mathf.Max(size.x, size.y);
        // BodyGraphic includes transparent margins. A 4-cell Tarbosaurus
        // sprite fits at 95% in the large frame. Never upscale small mechs.
        float limit = cabinetWidth switch
        {
            1 => SingleCabinetSpan(race),
            3 => 3.80f,
            _ => 2.20f
        };
        return limit / Mathf.Max(limit, span);
    }

    private PawnDrawParms PrepareOccupant(Pawn pawn, Vector3 center, Rot4 facing)
    {
        // Scale the whole render tree locally, including equipment, without modifying shared graphics.
        PawnRenderer renderer = pawn.Drawer.renderer;
        Vector2 size = renderer.BodyGraphic?.drawSize ?? Vector2.one;
        float scale = DockedScaleFor(def.size.x, size, pawn.def.defName);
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
        // Older saves recorded only the elapsed ticks of a 300-tick repair.
        int interval = RepairTicksPerPoint;
        int savedInterval = interval;
        Scribe_Values.Look(ref savedInterval, "cabinetRepairInterval", 300);
        // Keep the original save keys on single-occupant cabinets.
        for (int i = 0; i < Capacity; i++)
        {
            string suffix = i == 0 ? "" : i.ToString();
            if (Capacity > 1) Scribe_References.Look(ref bays[i].owner, "bayOwner" + i);
            Scribe_Values.Look(ref bays[i].automatic, "enteredAutomatically" + suffix, false);
            Scribe_Values.Look(ref bays[i].ammoRequested, "cabinetAmmoRequested" + suffix, false);
            Scribe_Values.Look(ref bays[i].repairTicks, "repairTicks" + suffix);
            if (Scribe.mode == LoadSaveMode.LoadingVars && savedInterval > 0 && savedInterval != interval)
                bays[i].repairTicks = Mathf.Clamp(
                    Mathf.RoundToInt((float)bays[i].repairTicks * interval / savedInterval), 0, interval - 1);
        }
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            innerContainer ??= new ThingOwner<Thing>(this, oneStackOnly: Capacity == 1);
    }

    public ThingOwner GetDirectlyHeldThings() => innerContainer;
    public void GetChildHolders(List<IThingHolder> outChildren) =>
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, innerContainer);
}
