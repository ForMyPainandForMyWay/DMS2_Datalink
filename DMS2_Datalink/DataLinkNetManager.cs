using System.Collections.Generic;
using Fortified;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

public class DataLinkNetManager : MapComponent
{
    internal const int LinkCheckInterval = 10;
    private readonly List<DataNet> allNets = new();
    public List<DataNet> GetAllNets
    {
        get { FlushTopology(); return allNets; }
    }

    private bool firstRefresh = true;
    internal LinkRefreshProfile DebugProfile;
    private Dictionary<Pawn, RadioLinks> mechLinks = new();
    internal IReadOnlyDictionary<Pawn, RadioLinks> ActiveLinks => mechLinks;
    private Dictionary<Pawn, RadioLinks> previousLinks = new();
    private readonly Dictionary<Pawn, DataNet> signalNets = new();
    private static readonly Color NetworkRangeColor = new Color(0.25f, 0.65f, 1f, 1f);
    private readonly HashSet<DataNet> drawnNetworks = new();

    public DataLinkNetManager(Map map) : base(map) => visitWall = VisitWall;
    private bool overlayActive;

    // Additions join adjacent networks immediately. On the first removal,
    // detach just that subnet so no query can route through a severed cable.
    // Further removals in the same batch only have to leave the pending set.
    private readonly HashSet<CompDataNode> pending = new();

    internal bool IsRegistered(CompDataNode node) => node.dataNet != null || pending.Contains(node);

    public void Register(CompDataNode node)
    {
        if (!node.NetworkEligible || IsRegistered(node)) return;
        Attach(node);
        MarkOverlayDirty(node.parent);
    }

    private void Attach(CompDataNode node)
    {
        DataNet net = null;
        CellRect rect = node.parent.OccupiedRect();
        foreach (IntVec3 cell in rect.ExpandedBy(1))
        {
            // Exclude the four diagonal corners, but include overlapping cells.
            if ((cell.x < rect.minX || cell.x > rect.maxX) &&
                (cell.z < rect.minZ || cell.z > rect.maxZ)) continue;
            if (!cell.InBounds(map)) continue;
            foreach (Thing thing in map.thingGrid.ThingsListAt(cell))
            {
                if (thing is not ThingWithComps building || building.AllComps == null) continue;
                foreach (var comp in building.AllComps)
                {
                    if (comp is not CompDataNode other || other.manager != this) continue;
                    DataNet adjacent = other.dataNet;
                    if (adjacent == null || adjacent == net) continue;
                    if (net == null) { net = adjacent; continue; }

                    // Only move the smaller, disjoint set. Subsequent encounters
                    // with any of its cells now see the merged network.
                    if (net.Nodes.Count < adjacent.Nodes.Count) (net, adjacent) = (adjacent, net);
                    foreach (var member in adjacent.Nodes) net.RegisterNode(member);
                    allNets.Remove(adjacent);
                }
            }
        }
        if (net == null) allNets.Add(net = new DataNet());
        net.RegisterNode(node);
    }

    public void Unregister(CompDataNode node)
    {
        DataNet old = node.dataNet;
        if (old != null)
        {
            allNets.Remove(old);
            foreach (var member in old.Nodes)
            {
                member.dataNet = null;
                if (member != node) pending.Add(member);
            }
        }
        else if (!pending.Remove(node)) return;
        MarkOverlayDirty(node.parent);
    }

    private void FlushTopology()
    {
        if (pending.Count == 0) return;
        foreach (var node in pending)
            if (node.manager == this && node.parent.Spawned && node.NetworkEligible)
                Attach(node);
        pending.Clear();
    }

    // Check both positions live. They may use different radios on the same
    // subnet. A command preview never establishes a link or charges power.
    internal bool HasSigCoverage(Pawn overseer, IntVec3 current, IntVec3 target)
    {
        foreach (DataNet net in GetAllNets)
        {
            if (!net.HasPoweredSigFor(overseer)) continue;
            if (net.Covers(current) && (current == target || net.Covers(target))) return true;
        }
        return false;
    }

    private void MarkOverlayDirty(Thing thing)
    {
        if (thing == null || map.mapDrawer == null) return;
        foreach (IntVec3 cell in thing.OccupiedRect().ExpandedBy(1))
        {
            if (cell.InBounds(map))
            {
                map.mapDrawer.MapMeshDirty(
                    cell,
                    MapMeshFlagDefOf.PowerGrid,
                    true,
                    false);
            }
        }
    }

    // 每10tick重建连接
    public override void MapComponentTick()
    {
        base.MapComponentTick();
        FlushTopology();
        if (Find.TickManager.TicksGame % LinkCheckInterval != 0) return;
        if (DebugProfile != null && !Prefs.DevMode) DebugProfile = null;
        if (DebugProfile == null) RebuildLinks();
        else DebugProfile.Sample(this);
    }

    internal void RefreshNow()
    {
        FlushTopology();
        RebuildLinks();
    }

    internal void RebuildLinks()
    {
        (mechLinks, previousLinks) = (previousLinks, mechLinks);
        mechLinks.Clear();
        signalNets.Clear();
        foreach (DataNet net in allNets)
        foreach (CompDataTrader radio in net.Radios)
            radio.ActiveLinkCount = 0;

        var relay = Find.World?.GetComponent<OrbitalRelayWorld>();
        if (relay?.Links.Count == 0 && !CompAsteroidRelay.HasCoverage(map.Tile)) relay = null;
        if (!firstRefresh && previousLinks.Count == 0 && allNets.Count == 0 && relay == null) return;
        foreach (Pawn mech in map.mapPawns.SpawnedColonyMechs)
        {
            if (mech.Drafted && !mech.Dead && TryConnect(mech, relay, out var links))
                mechLinks.Add(mech, links);
            else if (firstRefresh)
                ClearLatency(mech); // Includes stale effects in old saves.
        }
        firstRefresh = false;

        // A pawn leaving the colony can disappear from SpawnedColonyMechs.
        // Never clear a link established by a different map after transfer.
        foreach (Pawn mech in previousLinks.Keys)
            if (!mechLinks.ContainsKey(mech) && mech.Spawned && mech.Map == map)
                ClearLatency(mech);
        foreach (DataNet net in allNets)
        foreach (CompDataTrader radio in net.Radios)
            radio.UpdatePowerDraw();
    }

    internal static bool DirectRange(Pawn mech)
    {
        // Hide only the network extension while checking the vanilla/docked range.
        bool previous = Patch_InMechanitorCommandRange.skipDataLinkExtension;
        Patch_InMechanitorCommandRange.skipDataLinkExtension = true;
        try
        {
            return MechanitorUtility.InMechanitorCommandRange(mech, mech.Position);
        }
        finally
        {
            Patch_InMechanitorCommandRange.skipDataLinkExtension = previous;
        }
    }

    // Only the scheduled refresh may reuse its per-overseer cache or commit
    // power, latency and connection counts. Inspectors evaluate live instead.
    internal readonly record struct Route(DataNet Net, RadioLinks Radios, HediffDef Orbital = null,
        float Severity = 0f, CompOrbitalAntenna Antenna = null, CompAsteroidRelay Asteroid = null);

    internal Route Evaluate(Pawn mech, Pawn overseer, Hediff adapter, OrbitalRelayWorld relay, bool refresh = false)
    {
        if (relay != null)
        {
            var orbital = relay.GetUsableLink(mech, overseer, CommandSourceMap(overseer), mech.Position,
                out float severity, out var uplink, out var asteroid);
            if (orbital != null)
                return new Route(uplink?.dataNet ?? asteroid?.dataNet, default, orbital, severity, uplink, asteroid);
        }

        // A console, command core or docked commander belongs to one subnet.
        // Share its lookup only within this refresh, including negative results.
        DataNet net = null;
        if (!refresh || !signalNets.TryGetValue(overseer, out net))
        {
            foreach (var candidate in GetAllNets)
                if (candidate.HasPoweredSigFor(overseer)) { net = candidate; break; }
            if (refresh) signalNets.Add(overseer, net);
        }
        return net == null ? default : new Route(net, SelectRadios(net, mech.Position,
            adapter.def == DataLinkDefOf.DMS2_DataLink_NetworkAdapter_MLO));
    }

    private bool TryConnect(Pawn mech, OrbitalRelayWorld relay, out RadioLinks links)
    {
        links = default;
        Hediff adapter = GetNetworkAdapter(mech);
        if (adapter?.Part == null) return false;
        Pawn overseer = mech.GetOverseer();
        if (overseer?.mechanitor == null || DirectRange(mech)) return false;
        Route route = Evaluate(mech, overseer, adapter, relay, refresh: true);
        if (route.Orbital != null)
        {
            int now = Find.TickManager.TicksGame;
            route.Antenna?.NotifyTransmitting(now);
            route.Asteroid?.NotifyForwarding(now, overseer);
            SetLatency(mech, route.Orbital, route.Severity, adapter.Part);
            return true;
        }
        links = route.Radios;
        if (links.Count == 0) return false;
        for (int i = 0; i < links.Count; i++) links[i].ActiveLinkCount++;
        SetLatency(mech, links.LatencyDef, links.Severity, adapter.Part);
        return true;
    }

    internal RadioLinks SelectRadios(DataNet net, IntVec3 position, bool mlo)
    {
        RadioCandidate low = default, mid = default, high = default;
        foreach (var radio in net.RadiosNear(position))
        {
            if (!radio.Covers(position)) continue;
            // Ordinary adapters use a single slot across all frequencies.
            ref RadioCandidate winner = ref low;
            if (mlo && radio.Kind == DataLinkNodeKind.AP5) winner = ref mid;
            else if (mlo && radio.Kind == DataLinkNodeKind.AP6) winner = ref high;

            var candidate = new RadioCandidate(radio, position);
            // A wall can only increase latency. Skip the trace if even an
            // unobstructed line cannot beat the current winner.
            if (!candidate.Beats(winner)) continue;
            if (radio.WallLatencyPenalty)
            {
                candidate.Latency += CountWalls(radio.parent.Position, position);
                if (!candidate.Beats(winner)) continue;
            }
            winner = candidate;
        }
        return new RadioLinks(low, mid, high);
    }

    internal static void ClearLatency(Pawn mech)
    {
        if (mech.health?.hediffSet?.hediffs.Count > 0) SetLatency(mech, null, 0f, null);
    }

    private static void SetLatency(Pawn mech, HediffDef activeDef, float severity, BodyPartRecord adapterPart)
    {
        HediffSet hediffSet = mech.health.hediffSet;
        Hediff active = null;
        var hediffs = hediffSet.hediffs;
        for (int i = hediffs.Count - 1; i >= 0; i--)
        {
            Hediff hediff = hediffs[i];
            if (active == null && hediff.def == activeDef && adapterPart != null && hediff.Part == adapterPart)
            {
                active = hediff;
            }
            else if (hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP24 ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP5 ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP6 ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_MLO ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_SatelliteHijack ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_RelayFacility ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_Asteroid)
            {
                mech.health.RemoveHediff(hediff);
            }
        }

        if (activeDef == null || adapterPart == null) return;

        active ??= mech.health.AddHediff(activeDef, adapterPart);
        if (active.Severity != severity) active.Severity = severity;
        active.TryGetComp<HediffComp_Disappears>()?.ResetElapsedTicks();
    }

    // 绘制数据网络图层(AI)
    public override void MapComponentUpdate()
    {
        base.MapComponentUpdate();
        FlushTopology();
        if (Find.CurrentMap != map) return;
        bool active = false;
        foreach (object selected in Find.Selector.SelectedObjectsListForReading)
        {
            if (selected is Building building && building.Map == map &&
                building.TryGetComp<CompDataNode>() is { Kind: DataLinkNodeKind.Cable })
            {
                active = true;
                break;
            }
        }
        if (!active &&
            NetworkOverlayUtility.SelectedBuildDef()?.GetCompProperties<CompProperties_DataLinkNode>()?.nodeKind ==
            DataLinkNodeKind.Cable)
            active = true;
        if (active)
        {
            DataLinkOverlayState.Activate();
            if (!overlayActive) map.mapDrawer.WholeMapChanged(MapMeshFlagDefOf.PowerGrid);
        }
        overlayActive = active;
    }

    // 绘制和接入点机兵的连接线
    public override void MapComponentDraw()
    {
        base.MapComponentDraw();
        if (Find.CurrentMap != map) return;

        DrawSelectedRadioLinks();
        DrawSelectedMechRanges();
    }

    // 选中接入点时，画出它当前连接的所有机兵(AI)
    private void DrawSelectedRadioLinks()
    {
        var selected = Find.Selector.SelectedObjectsListForReading;
        for (int i = 0; i < selected.Count; i++)
        {
            if (selected[i] is not Thing t) continue;
            CompDataTrader radio = t.TryGetComp<CompDataTrader>();
            if (radio == null || radio.Kind == DataLinkNodeKind.Console || radio.RadioRange <= 0) continue;
            if (radio.parent == null || !radio.parent.Spawned || radio.parent.Map != map) continue;
            foreach (var link in mechLinks)
            {
                Pawn mech = link.Key;
                RadioLinks links = link.Value;
                if (mech == null || mech.Dead || !mech.Spawned || mech.Map != map || !mech.Drafted) continue;
                if (!links.Contains(radio)) continue;
                // 选中机兵时下面原有的逻辑已经会画它的全部链路
                if (Find.Selector.IsSelected(mech)) continue;
                DataLinkOverlayRenderer.DrawMechLink(mech, radio.parent);
            }
        }
    }

    // 选中已征召的机兵时，把该机兵当前可用的网络信号覆盖范围画成蓝圈(AI)
    private void DrawSelectedMechRanges()
    {
        var selectedPawns = Find.Selector.SelectedPawns;
        if (selectedPawns == null || selectedPawns.Count == 0) return;
        for (int i = 0; i < selectedPawns.Count; i++)
        {
            Pawn mech = selectedPawns[i];
            if (mech == null || mech.Dead || !mech.Spawned || mech.Map != map ||
                !mech.IsColonyMech || !mech.Drafted) continue;
            if (!HasNetworkAdapter(mech)) continue;  // 没有适配器的机兵不处理
            if (mechLinks.TryGetValue(mech, out var links))
            {
                for (int j = 0; j < links.Count; j++)
                {
                    var radio = links[j];
                    if (radio.parent.Spawned && radio.parent.Map == map)
                        DataLinkOverlayRenderer.DrawMechLink(mech, radio.parent);
                }
            }
            Pawn overseer = mech.GetOverseer();
            if (overseer == null) continue;
            if (CommandSourceMap(overseer) != map) continue;
            // 仅显示当前位置能够接入的子网。
            foreach (DataNet net in allNets)
            {
                if (drawnNetworks.Contains(net) || !net.HasPoweredSigFor(overseer) || !net.Covers(mech.Position)) continue;
                drawnNetworks.Add(net);
                DrawNetRings(net);
            }
        }
        drawnNetworks.Clear();
    }

    // 绘制可达地区的信号范围(AI)
    private void DrawNetRings(DataNet net)
    {
        foreach (CompDataTrader radio in net.Radios)
        {
            if (radio == null || radio.parent == null || !radio.parent.Spawned || radio.parent.Map != map) continue;
            if (!radio.IsPowered || radio.RadioRange <= 0) continue;
            GenDraw.DrawRadiusRing(radio.parent.Position, radio.RadioRange, NetworkRangeColor);
        }
    }

    // 适配器是机兵接入数据链路的硬件前提；拆除后会在下一次重建连接时自动断链。
    internal static bool HasNetworkAdapter(Pawn mech) => GetNetworkAdapter(mech) != null;

    internal static Hediff GetNetworkAdapter(Pawn mech)
    {
        HediffSet hediffSet = mech?.health?.hediffSet;
        return hediffSet?.GetFirstHediffOfDef(DataLinkDefOf.DMS2_DataLink_NetworkAdapter_MLO) ??
               hediffSet?.GetFirstHediffOfDef(DataLinkDefOf.DMS2_DataLink_NetworkAdapter);
    }

    // 指挥源可能是一个 Fortified 代理监管者（dummy pawn），其 OverseerThing
    // 才是真正的指挥建筑或机兵。MapHeld / PositionHeld 会沿持有链解析，
    // 因而柜内驻屯的指挥机兵仍以维护柜所在位置作为指挥源。
    internal static Thing CommandSourceThing(Pawn overseer)
    {
        if (overseer == null) return null;
        return overseer.GetOverseerThing() ?? overseer;
    }

    // 柜内驻屯的指挥机兵没有 Spawned，MapHeld 也找不到包含它的建筑
    // （建筑的 IThingHolder.ParentHolder 并不指向 Map）。沿持有链取
    // 最近的已生成持有者，才能得到柜体所在的真实地图。
    internal static Map CommandSourceMap(Pawn overseer)
    {
        Thing source = CommandSourceThing(overseer);
        if (source == null) return null;
        if (source.Spawned) return source.Map;
        return ThingOwnerUtility.SpawnedParentOrMe(source.ParentHolder)?.Map ?? source.MapHeld;
    }

    // One reusable visitor per map. GenSight's callback avoids allocating
    // an iterator on each line. Count a multi-cell wall only once.
    private readonly HashSet<Building> walls = new();
    private readonly System.Action<IntVec3> visitWall;
    private IntVec3 lineStart, lineEnd;

    private int CountWalls(IntVec3 from, IntVec3 to)
    {
        lineStart = from;
        lineEnd = to;
        GenSight.PointsOnLineOfSight(from, to, visitWall);
        int count = walls.Count;
        walls.Clear();
        return count;
    }

    private void VisitWall(IntVec3 cell)
    {
        if (cell == lineStart || cell == lineEnd) return;
        Building edifice = cell.GetEdifice(map);
        if (edifice != null && edifice.def.IsWall) walls.Add(edifice);
    }
}
