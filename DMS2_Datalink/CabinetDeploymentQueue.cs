using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

// Orders hold references only. The cabinet owns the pawn and fuel until the
// scheduled tick, then the ordinary single-launch path performs the transfer.
public sealed class CabinetDeploymentQueue : MapComponent
{
    private const int Interval = 12;
    private const float Radius = 6f;
    private List<Order> orders = new();
    private int nextTick;

    private sealed class Order : IExposable
    {
        public Building_MechMaintenanceCabinet cabinet;
        public Pawn pawn;
        public int bay;
        public IntVec3 center, cell;
        // Old saves have only local orders. Never fall back to a local shot
        // when a surface map disappears, even if its tile is later revisited.
        public int surfaceMapId = -1;
        // Camera intent belongs to the current UI session only.
        public bool follow;

        public void ExposeData()
        {
            Scribe_References.Look(ref cabinet, "cabinet");
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref bay, "bay");
            Scribe_Values.Look(ref center, "center");
            Scribe_Values.Look(ref cell, "cell");
            Scribe_Values.Look(ref surfaceMapId, "surfaceMapId", -1);
        }
    }

    public CabinetDeploymentQueue(Map map) : base(map) { }

    public override void ExposeData()
    {
        Scribe_Collections.Look(ref orders, "orders", LookMode.Deep);
        Scribe_Values.Look(ref nextTick, "nextTick");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            orders ??= new();
            orders.RemoveAll(o => o?.cabinet == null || o.pawn == null);
        }
    }

    internal bool Pending(Pawn pawn) => orders.Exists(o => o.pawn == pawn);
    internal int ReservedFuel(Building_MechMaintenanceCabinet cabinet) =>
        orders.Sum(o => o.cabinet == cabinet ? CompCabinetLauncher.FuelCost(o.surfaceMapId >= 0) : 0);

    internal int ReservedMetal(Building_MechMaintenanceCabinet cabinet) =>
        orders.Count(o => o.cabinet == cabinet && o.surfaceMapId >= 0) * OrbitalDrop.MetalCost;

    internal void Cancel(Building_MechMaintenanceCabinet cabinet, int bay) =>
        orders.RemoveAll(o => o.cabinet == cabinet && o.bay == bay);

    private static bool Eligible(object obj, Map map) =>
        obj is Building_MechMaintenanceCabinet c && c.Spawned && c.Map == map && c.Faction == Faction.OfPlayer;

    internal static bool MultiSelected(Building_MechMaintenanceCabinet self)
    {
        foreach (object obj in Find.Selector.SelectedObjectsListForReading)
            if (obj != self && Eligible(obj, self.Map)) return true;
        return false;
    }

    // Only the first selected cabinet builds a command list for the group.
    internal static List<Building_MechMaintenanceCabinet> Selection(Building_MechMaintenanceCabinet self)
    {
        var selected = Find.Selector.SelectedObjectsListForReading;
        if (selected.Count < 2) return new() { self };
        var cabinets = new List<Building_MechMaintenanceCabinet>();
        foreach (object obj in selected)
        {
            if (!Eligible(obj, self.Map)) continue;
            if (cabinets.Count == 0 && obj != self) return null;
            cabinets.Add((Building_MechMaintenanceCabinet)obj);
        }
        return cabinets;
    }

    internal IEnumerable<Gizmo> Commands(List<Building_MechMaintenanceCabinet> selected)
    {
        if (orders.Exists(o => selected.Contains(o.cabinet)))
            yield return new Command_Action
            {
                defaultLabel = "DMS2_BatchCancel".Translate(),
                defaultDesc = "DMS2_BatchCancelDesc".Translate(),
                icon = TexCommand.ClearPrioritizedWork, groupable = false,
                action = () => orders.RemoveAll(o => selected.Contains(o.cabinet))
            };
        if (selected.Count == 1 && selected[0].Capacity == 1) yield break;
        if (selected.Count > 1)
        {
            yield return new Command_Action
            {
                defaultLabel = "DMS2_BatchDeploy".Translate(),
                defaultDesc = "DMS2_BatchDeployDesc".Translate(),
                icon = Building_MechMaintenanceCabinet.DeployIcon.Texture, groupable = false,
                action = () =>
                {
                    int deployed = 0, skipped = 0;
                    foreach (var c in selected)
                    {
                        if (c.Map != map || c.Faction != Faction.OfPlayer) continue;
                        for (int i = 0; i < c.Capacity; i++)
                            if (c.OccupantAt(i) is Pawn pawn)
                            {
                                if (c.TryRelease(pawn, notifyFailure: false)) deployed++;
                                else skipped++;
                            }
                    }
                    Messages.Message("DMS2_BatchDeployed".Translate(deployed, skipped), MessageTypeDefOf.NeutralEvent, false);
                }
            };
        }
        if (selected.Any(c => c.Modifications.HasLauncher)) yield return LaunchCommand(selected, false);
        if (selected.Any(c => c.Modifications.HasOrbitalDrop)) yield return LaunchCommand(selected, true);
    }

    private Command_Action LaunchCommand(List<Building_MechMaintenanceCabinet> selected, bool orbital)
    {
        var module = CompCabinetLauncher.Module(orbital);
        var command = new Command_Action
        {
            defaultLabel = (orbital ? "DMS2_BatchDrop" : "DMS2_BatchLaunch").Translate(),
            defaultDesc = orbital
                ? "DMS2_BatchDropDesc".Translate(OrbitalDrop.FuelCost, OrbitalDrop.MetalCost)
                : "DMS2_BatchLaunchDesc".Translate(CompCabinetLauncher.Cost),
            icon = module.uiIcon, defaultIconColor = module.uiIconColor, groupable = false,
            action = () =>
            {
                if (orbital)
                    OrbitalDrop.ChooseDestination(map, destination => Target(selected, destination),
                        () => map == null || map.Disposed
                            ? "DMS2_DropSourceLost".Translate()
                            : Candidates(selected, true, out string blockedReason, out _).Count == 0
                                ? blockedReason : null);
                else Target(selected, map);
            }
        };
        if (Candidates(selected, orbital, out string reason, out _).Count == 0) command.Disable(reason);
        return command;
    }

    private List<Order> Candidates(List<Building_MechMaintenanceCabinet> selected, bool orbital, out string reason, out int occupied)
    {
        reason = "DMS2_CabinetNoDockedMech".Translate();
        occupied = 0;
        var result = new List<Order>();
        int cost = CompCabinetLauncher.FuelCost(orbital);
        foreach (var c in selected)
        {
            if (c.Map != map || c.Faction != Faction.OfPlayer) continue;
            var launcher = c.GetComp<CompCabinetLauncher>();
            int remaining = (int)(launcher.Fuel - ReservedFuel(c));
            int metal = orbital ? launcher.Metal.Amount - ReservedMetal(c) : 0;
            for (int i = 0; i < c.Capacity; i++)
            {
                if (c.OccupantAt(i) is not Pawn pawn) continue;
                occupied++;
                if (launcher.Blocked(i, pawn, orbital) is string blocked) { reason = blocked; continue; }
                if (remaining < cost) { reason = "DMS2_LaunchFuel".Translate(cost); continue; }
                if (orbital && metal < OrbitalDrop.MetalCost) { reason = OrbitalDrop.MissingMetal; continue; }
                result.Add(new Order { cabinet = c, pawn = pawn, bay = i });
                remaining -= cost;
                if (orbital) metal -= OrbitalDrop.MetalCost;
            }
        }
        return result;
    }

    private static HashSet<IntVec3> Reserved(Map destination)
    {
        var cells = new HashSet<IntVec3>();
        foreach (Map source in Find.Maps)
        {
            var queue = source.GetComponent<CabinetDeploymentQueue>();
            if (queue == null) continue;
            foreach (var o in queue.orders)
                if (o.surfaceMapId < 0 ? source == destination : o.surfaceMapId == destination.uniqueID)
                    cells.Add(o.cell);
        }
        foreach (var thing in destination.listerThings.ThingsOfDef(MaintenanceDefOf.DMS2_CabinetFlyer))
            if (thing is CabinetMechFlyer flyer) cells.Add(flyer.LandingCell);
        OrbitalMechFlyer.AddReservations(destination, cells);
        return cells;
    }

    private static bool Assign(Order order, HashSet<IntVec3> used, Map destination)
    {
        foreach (var cell in GenRadial.RadialCellsAround(order.center, Radius, true))
        {
            if (used.Contains(cell) || !CabinetMechFlyer.CanLand(cell, destination, order.pawn)) continue;
            order.cell = cell;
            used.Add(cell);
            return true;
        }
        return false;
    }

    private List<Order> Plan(List<Building_MechMaintenanceCabinet> selected, IntVec3 center, out int occupied, Map destination)
    {
        bool orbital = destination != map;
        var plan = Candidates(selected, orbital, out _, out occupied);
        var used = Reserved(destination);
        plan.RemoveAll(o =>
        {
            o.center = center;
            if (orbital) o.surfaceMapId = destination.uniqueID;
            return !Assign(o, used, destination);
        });
        return plan;
    }

    private void Target(List<Building_MechMaintenanceCabinet> selected, Map destination)
    {
        bool orbital = map != destination;
        int previewTick = -1;
        IntVec3 previewCell = IntVec3.Invalid;
        List<Order> preview = null;
        bool OnMap(LocalTargetInfo t) => destination == Find.CurrentMap &&
            (!orbital || OrbitalDrop.CanTarget(destination)) &&
            t.IsValid && t.Cell.InBounds(destination) && !t.Cell.Fogged(destination);
        Find.Targeter.BeginTargeting(TargetingParameters.ForCell(), t =>
        {
            if (!OnMap(t)) return;
            var plan = Plan(selected, t.Cell, out int occupied, destination);
            if (plan.Count == 0) return;
            plan[0].follow = orbital;
            orders.AddRange(plan);
            Messages.Message((orbital ? "DMS2_DropQueued" : "DMS2_BatchQueued").Translate(plan.Count, occupied - plan.Count),
                MessageTypeDefOf.NeutralEvent, false);
        }, highlightAction: t =>
        {
            if (!OnMap(t)) return;
            if (previewCell != t.Cell || previewTick != Find.TickManager.TicksGame)
            {
                preview = Plan(selected, t.Cell, out _, destination);
                previewCell = t.Cell;
                previewTick = Find.TickManager.TicksGame;
            }
            foreach (var o in preview) GenDraw.DrawTargetHighlight(o.cell);
        }, targetValidator: t =>
        {
            if (OnMap(t) && Plan(selected, t.Cell, out _, destination).Count > 0) return true;
            Messages.Message((orbital ? "DMS2_DropInvalid" : "DMS2_BatchInvalid").Translate(), MessageTypeDefOf.RejectInput, false);
            return false;
        }, mouseAttachment: CompCabinetLauncher.Module(orbital).uiIcon);
    }

    public override void MapComponentTick()
    {
        if (orders.Count == 0 || Find.TickManager.TicksGame < nextTick) return;
        var o = orders[0];
        orders.RemoveAt(0);
        var c = o.cabinet;
        if (c?.Map != map || o.pawn == null || o.bay < 0 || o.bay >= c.Capacity || c.OccupantAt(o.bay) != o.pawn) return;
        var launcher = c.GetComp<CompCabinetLauncher>();
        bool orbital = o.surfaceMapId >= 0;
        Map destination = orbital ? Find.Maps.Find(m => m.uniqueID == o.surfaceMapId) : map;
        string reason = launcher.Blocked(o.bay, o.pawn, orbital);
        if (orbital && !OrbitalDrop.CanTarget(destination)) reason = "DMS2_DropMapMissing".Translate();
        if (reason == null)
        {
            var used = Reserved(destination);
            if ((used.Contains(o.cell) || !CabinetMechFlyer.CanLand(o.cell, destination, o.pawn)) &&
                !Assign(o, used, destination))
                reason = (orbital ? "DMS2_DropInvalid" : "DMS2_BatchInvalid").Translate();
            else reason = launcher.Launch(o.bay, o.pawn, o.cell, destination, queued: true,
                follow: o.follow && destination == Find.CurrentMap && !RimWorld.Planet.WorldRendererUtility.WorldSelected &&
                        !Find.Targeter.IsTargeting);
            if (reason == null)
            {
                nextTick = Find.TickManager.TicksGame + Interval;
                return;
            }
        }
        Messages.Message("DMS2_LabelWithReason".Translate(o.pawn.LabelShortCap, reason), c, MessageTypeDefOf.RejectInput, false);
    }
}
