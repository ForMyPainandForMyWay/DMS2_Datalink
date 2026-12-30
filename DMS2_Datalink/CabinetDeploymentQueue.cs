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

        public void ExposeData()
        {
            Scribe_References.Look(ref cabinet, "cabinet");
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref bay, "bay");
            Scribe_Values.Look(ref center, "center");
            Scribe_Values.Look(ref cell, "cell");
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
        if (!selected.Any(c => c.Modifications.HasLauncher)) yield break;
        var command = new Command_Action
        {
            defaultLabel = "DMS2_BatchLaunch".Translate(),
            defaultDesc = "DMS2_BatchLaunchDesc".Translate(CompCabinetLauncher.Cost),
            icon = MaintenanceDefOf.DMS2_CabinetLauncher.uiIcon, groupable = false,
            action = () => Target(selected)
        };
        if (Candidates(selected, out string reason, out _).Count == 0) command.Disable(reason);
        yield return command;
    }

    private List<Order> Candidates(List<Building_MechMaintenanceCabinet> selected, out string reason, out int occupied)
    {
        reason = "DMS2_CabinetNoDockedMech".Translate();
        occupied = 0;
        var result = new List<Order>();
        foreach (var c in selected)
        {
            if (c.Map != map || c.Faction != Faction.OfPlayer) continue;
            var launcher = c.GetComp<CompCabinetLauncher>();
            int remaining = (int)(launcher.Fuel / CompCabinetLauncher.Cost) - orders.Count(o => o.cabinet == c);
            for (int i = 0; i < c.Capacity; i++)
            {
                if (c.OccupantAt(i) is not Pawn pawn) continue;
                occupied++;
                if (launcher.Blocked(i, pawn) is string blocked) { reason = blocked; continue; }
                if (remaining <= 0) { reason = "DMS2_LaunchFuel".Translate(CompCabinetLauncher.Cost); continue; }
                result.Add(new Order { cabinet = c, pawn = pawn, bay = i });
                remaining--;
            }
        }
        return result;
    }

    private HashSet<IntVec3> Reserved()
    {
        var cells = new HashSet<IntVec3>();
        foreach (var o in orders) cells.Add(o.cell);
        foreach (var thing in map.listerThings.ThingsOfDef(MaintenanceDefOf.DMS2_CabinetFlyer))
            if (thing is CabinetMechFlyer flyer) cells.Add(flyer.LandingCell);
        return cells;
    }

    private bool Assign(Order order, HashSet<IntVec3> used)
    {
        foreach (var cell in GenRadial.RadialCellsAround(order.center, Radius, true))
        {
            if (used.Contains(cell) || !CabinetMechFlyer.CanLand(cell, map, order.pawn)) continue;
            order.cell = cell;
            used.Add(cell);
            return true;
        }
        return false;
    }

    private List<Order> Plan(List<Building_MechMaintenanceCabinet> selected, IntVec3 center, out int occupied)
    {
        var plan = Candidates(selected, out _, out occupied);
        var used = Reserved();
        plan.RemoveAll(o => { o.center = center; return !Assign(o, used); });
        return plan;
    }

    private void Target(List<Building_MechMaintenanceCabinet> selected)
    {
        int previewTick = -1;
        IntVec3 previewCell = IntVec3.Invalid;
        List<Order> preview = null;
        bool OnMap(LocalTargetInfo t) => map == Find.CurrentMap && t.IsValid && t.Cell.InBounds(map) && !t.Cell.Fogged(map);
        Find.Targeter.BeginTargeting(TargetingParameters.ForCell(), t =>
        {
            if (!OnMap(t)) return;
            var plan = Plan(selected, t.Cell, out int occupied);
            if (plan.Count == 0) return;
            orders.AddRange(plan);
            Messages.Message("DMS2_BatchQueued".Translate(plan.Count, occupied - plan.Count),
                MessageTypeDefOf.NeutralEvent, false);
        }, highlightAction: t =>
        {
            if (!OnMap(t)) return;
            if (previewCell != t.Cell || previewTick != Find.TickManager.TicksGame)
            {
                preview = Plan(selected, t.Cell, out _);
                previewCell = t.Cell;
                previewTick = Find.TickManager.TicksGame;
            }
            foreach (var o in preview) GenDraw.DrawTargetHighlight(o.cell);
        }, targetValidator: t =>
        {
            if (OnMap(t) && Plan(selected, t.Cell, out _).Count > 0) return true;
            Messages.Message("DMS2_BatchInvalid".Translate(), MessageTypeDefOf.RejectInput, false);
            return false;
        }, mouseAttachment: MaintenanceDefOf.DMS2_CabinetLauncher.uiIcon);
    }

    public override void MapComponentTick()
    {
        if (orders.Count == 0 || Find.TickManager.TicksGame < nextTick) return;
        var o = orders[0];
        orders.RemoveAt(0);
        var c = o.cabinet;
        if (c?.Map != map || o.pawn == null || o.bay < 0 || o.bay >= c.Capacity || c.OccupantAt(o.bay) != o.pawn) return;
        var launcher = c.GetComp<CompCabinetLauncher>();
        string reason = launcher.Blocked(o.bay, o.pawn);
        if (reason == null)
        {
            var used = Reserved();
            if ((used.Contains(o.cell) || !CabinetMechFlyer.CanLand(o.cell, map, o.pawn)) && !Assign(o, used))
                reason = "DMS2_BatchInvalid".Translate();
            else if (launcher.Launch(o.bay, o.pawn, o.cell))
            {
                nextTick = Find.TickManager.TicksGame + Interval;
                return;
            }
            else reason = "DMS2_LaunchUnavailable".Translate();
        }
        Messages.Message("DMS2_LabelWithReason".Translate(o.pawn.LabelShortCap, reason), c, MessageTypeDefOf.RejectInput, false);
    }
}
