using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

public class CompProperties_MaintenancePort : CompProperties
{
    public CompProperties_MaintenancePort() => compClass = typeof(CompMaintenancePort);
}

public class CompMaintenancePort : ThingComp
{
    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        // Terminals have both a native port and the generic retrofit component.
        if (Prefs.DevMode && parent.GetComp<CompMaintenancePort>() == this &&
            BuildingDebugWindow.CommandFor(parent) is { } command) yield return command;
    }

    public MaintenanceNet net;
    public virtual bool Connects => true;
    public bool Powered => parent.Spawned && parent.Faction == Faction.OfPlayer &&
        parent.TryGetComp<CompPowerTrader>()?.PowerOn != false &&
        parent.TryGetComp<CompFlickable>()?.SwitchIsOn != false &&
        parent.TryGetComp<CompBreakdownable>()?.BrokenDown != true;

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        if (parent is Frame || parent is not Building) return;
        parent.Map.GetComponent<MaintenanceNetManager>().Register(this);
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        map.GetComponent<MaintenanceNetManager>().Unregister(this);
        net = null;
        base.PostDeSpawn(map, mode);
    }

    public override string CompInspectStringExtra() => net == null
        ? "DMS2_MaintenanceNetworkDisconnected".Translate()
        : "DMS2_MaintenanceNetworkStatus".Translate(net.terminals.Count, net.consumers.Count);

}

public sealed class MaintenanceNet
{
    public readonly List<Building_MaintenanceTerminal> terminals = new();
    public readonly List<CompBuildingModifications> consumers = new();
    public bool HasOnlineTerminal => terminals.Exists(static terminal => terminal.Operational);

    public IEnumerable<Thing> AmmoStacks(ThingDef def = null)
    {
        foreach (Building_MaintenanceTerminal terminal in terminals)
        {
            if (!terminal.GetComp<CompMaintenancePort>().Powered) continue;
            foreach (Thing thing in terminal.StoredAmmo)
                if (!thing.Destroyed && (def == null || thing.def == def) && CeAmmoAdapter.IsAmmo(thing.def))
                    yield return thing;
        }
    }

    public Thing Peek(ThingDef def) => AmmoStacks(def).FirstOrDefault();

    public Thing Take(ThingDef def, int count)
    {
        Thing source = Peek(def);
        if (source == null || count <= 0) return null;
        return source.holdingOwner.Take(source, Math.Min(count, source.stackCount));
    }

    public void Return(Thing thing)
    {
        if (thing == null || thing.Destroyed || thing.stackCount <= 0) return;
        foreach (Building_MaintenanceTerminal terminal in terminals)
        {
            if (terminal.Spawned && terminal.AcceptReturnedAmmo(thing)) return;
        }
        // A failed transfer must never destroy live ammunition.
        Log.Error("[DMS2] 无法退回维护网络弹药：" + thing.Label);
    }
}

public sealed class MaintenanceNetManager : MapComponent
{
    private readonly HashSet<CompMaintenancePort> ports = new();
    private readonly List<MaintenanceNet> networks = new();
    private bool dirty = true;
    private bool overlayDirty = true;
    private int roundRobin;
    internal bool OverlayActive { get; private set; }
    internal readonly HashSet<IntVec3> OverlayCells = new();

    public MaintenanceNetManager(Map map) : base(map) { }
    public void Register(CompMaintenancePort port) { ports.Add(port); dirty = true; }
    public void Unregister(CompMaintenancePort port) { ports.Remove(port); dirty = true; }
    public void MarkDirty() => dirty = true;
    internal void RefreshIfDirty()
    {
        if (dirty) Rebuild();
    }

    public override void MapComponentUpdate()
    {
        if (Find.CurrentMap != map) return;

        bool active = false;
        foreach (object selected in Find.Selector.SelectedObjectsListForReading)
        {
            if (selected is Building building && building.Map == map &&
                (building.def == MaintenanceDefOf.DMS2_MaintenancePipe ||
                 building.def == MaintenanceDefOf.DMS2_MaintenanceHiddenPipe))
            {
                active = true;
                break;
            }
        }
        if (!active)
        {
            ThingDef placingDef = NetworkOverlayUtility.SelectedBuildDef();
            active = placingDef == MaintenanceDefOf.DMS2_MaintenancePipe ||
                     placingDef == MaintenanceDefOf.DMS2_MaintenanceHiddenPipe;
        }

        if (active)
        {
            RefreshIfDirty();
            if (!OverlayActive || overlayDirty)
            {
                map.mapDrawer.WholeMapChanged(MapMeshFlagDefOf.PowerGrid);
                overlayDirty = false;
            }
        }
        OverlayActive = active;
    }

    public override void MapComponentTick()
    {
        RefreshIfDirty();
        int now = Find.TickManager.TicksGame;
        if (now % 30 != 0) return;
        foreach (MaintenanceNet network in networks)
        {
            int count = network.consumers.Count;
            if (count == 0) continue;
            bool online = network.HasOnlineTerminal;
            for (int i = 0; i < count; i++)
            {
                CompBuildingModifications consumer = network.consumers[(roundRobin + i) % count];
                // A disconnected cabinet can still reload from its occupants' own packs.
                if ((online || consumer.parent is Building_MechMaintenanceCabinet) && consumer.Powered)
                    consumer.TickSupply(now);
                else consumer.CancelSupply();
            }
        }
        roundRobin = (roundRobin + 1) % 100000;
    }

    private void Rebuild()
    {
        dirty = false;
        overlayDirty = true;
        networks.Clear();
        OverlayCells.Clear();
        foreach (CompMaintenancePort port in ports)
            port.net = null;
        var active = ports.Where(port => port.parent.Spawned && port.parent.Map == map &&
            port.Connects && port.parent.Faction == Faction.OfPlayer);
        foreach (var component in MaintenanceTopology.Components(active, port => port.parent.OccupiedRect()))
        {
            var network = new MaintenanceNet();
            networks.Add(network);
            foreach (CompMaintenancePort port in component)
            {
                port.net = network;
                OverlayCells.UnionWith(port.parent.OccupiedRect());
                if (port.parent is Building_MaintenanceTerminal terminal) network.terminals.Add(terminal);
                if (port is CompBuildingModifications consumer) network.consumers.Add(consumer);
            }
        }
        // An isolated feeder still has a network object. Cancel before a
        // reconnection can inherit the old finish tick or CE's reloading flag.
        foreach (CompMaintenancePort port in ports)
            if (port is CompBuildingModifications consumer && consumer.net == null && consumer.HasAmmoFeeder)
                consumer.CancelSupply();
        foreach (MaintenanceNet network in networks)
            if (network.consumers.Count > 0 && !network.HasOnlineTerminal)
                foreach (var consumer in network.consumers) consumer.CancelSupply();
    }
}
