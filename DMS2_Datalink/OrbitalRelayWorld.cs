using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace DMS2_Datalink;

public enum OrbitalRelayKind
{
    SatelliteHijack,
    RelayFacility
}

public sealed class GameCondition_OrbitalRelay : GameCondition
{
    public override string TooltipString =>
        $"{LabelCap}\n{"TimeLeft".Translate().CapitalizeFirst()} {Math.Max(0, TicksLeft).ToStringTicksToPeriod()}\n\n{Description}";
}

// 跨地图的连接记录(AI)
public sealed class OrbitalRelayLink : IExposable
{
    internal const int DefaultHijackDuration = 2 * GenDate.TicksPerDay;

    public PlanetTile Source = PlanetTile.Invalid;
    public PlanetTile Target = PlanetTile.Invalid;
    public OrbitalRelayKind Kind;
    public int DurationTicks = DefaultHijackDuration;
    public int ActivatedAtTick;  // 最后一次激活时间
    public int ExpiresAtTick => ActivatedAtTick + DurationTicks;

    internal HediffDef LatencyDef => Kind == OrbitalRelayKind.RelayFacility
        ? DataLinkDefOf.DMS2_DataLink_WirelessLatency_RelayFacility
        : DataLinkDefOf.DMS2_DataLink_WirelessLatency_SatelliteHijack;

    internal float LatencySeverity(bool thickRoofAtMech)
    {
        return Kind == OrbitalRelayKind.RelayFacility && thickRoofAtMech
            ? LatencyDef.maxSeverity
            : LatencyDef.initialSeverity;
    }

    public void ExposeData()
    {
        Scribe_Values.Look(ref Source, "source", PlanetTile.Invalid);
        Scribe_Values.Look(ref Target, "target", PlanetTile.Invalid);
        Scribe_Values.Look(ref Kind, "kind", OrbitalRelayKind.SatelliteHijack);
        Scribe_Values.Look(ref DurationTicks, "durationTicks", DefaultHijackDuration);
        Scribe_Values.Look(ref ActivatedAtTick, "activatedAtTick");
    }
}

// 管理跨地图连接(AI)
public sealed class OrbitalRelayWorld : WorldComponent
{
    private List<OrbitalRelayLink> links = new List<OrbitalRelayLink>();
    public IReadOnlyList<OrbitalRelayLink> Links => links;

    public OrbitalRelayWorld(World world) : base(world) { }

    public void Activate(PlanetTile source, PlanetTile target,
        OrbitalRelayKind kind = OrbitalRelayKind.SatelliteHijack, int? durationTicks = null)
    {
        var link = links.Find(link => link.Source == source && link.Target == target && link.Kind == kind);
        if (link == null)
        {
            link = new OrbitalRelayLink { Source = source, Target = target, Kind = kind };
            links.Add(link);
        }
        link.DurationTicks = durationTicks ?? (kind == OrbitalRelayKind.RelayFacility
            ? 5 * GenDate.TicksPerDay
            : OrbitalRelayLink.DefaultHijackDuration);
        link.ActivatedAtTick = Find.TickManager.TicksGame;
        SyncMapConditions(link.ActivatedAtTick);
    }

    
    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref links, "links", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            links ??= new List<OrbitalRelayLink>();
    }
    
    
    // 每60tick刷新一次跨地图连接
    public override void WorldComponentTick()
    {
        int now = Find.TickManager.TicksGame;
        if (now % 60 != 0 || (links.Count == 0 && DataLinkDefOf.DMS2_DataLink_AsteroidRelay == null))
            return;

        links.RemoveAll(link => link.ExpiresAtTick <= now);
        SyncMapConditions(now);
    }
    
    
    // 同步世界所有跨地图连接(AI)
    private void SyncMapConditions(int now)
    {
        foreach (Map map in Find.Maps)
        {
            if (!map.Tile.Valid || map.IsPocketMap) continue;
            if (links.Count != 0)
            {
                SyncMapCondition(map, now, OrbitalRelayKind.SatelliteHijack, DataLinkDefOf.DMS2_DataLink_OrbitalRelay);
                SyncMapCondition(map, now, OrbitalRelayKind.RelayFacility, DataLinkDefOf.DMS2_DataLink_OrbitalRelayFacility);
            }
            if (DataLinkDefOf.DMS2_DataLink_AsteroidRelay != null) SyncAsteroidCoverage(map);
        }
    }

    private static void SyncAsteroidCoverage(Map map)
    {
        var manager = map.gameConditionManager;
        var def = DataLinkDefOf.DMS2_DataLink_AsteroidCoverage;
        var existing = manager.ActiveConditions.Find(c => c.def == def);
        if (!CompAsteroidRelay.HasCoverage(map.Tile))
            existing?.End();
        else if (existing != null)
            existing.TicksLeft = 120;
        else
            manager.RegisterCondition(GameConditionMaker.MakeCondition(def, 120));
    }

    private void SyncMapCondition(Map map, int now, OrbitalRelayKind kind, GameConditionDef def)
    {
        int ticksLeft = 0;
        foreach (OrbitalRelayLink link in links)
        {
            if (link.Kind == kind && (link.Source == map.Tile || link.Target == map.Tile))
                ticksLeft = Math.Max(ticksLeft, link.ExpiresAtTick - now);
        }
        if (ticksLeft <= 0) return;

        GameConditionManager manager = map.gameConditionManager;
        GameCondition existing = manager.ActiveConditions.Find(c => c.def == def);
        if (existing is GameCondition_OrbitalRelay)
        {
            existing.TicksLeft = ticksLeft;
        }
        else
        {
            existing?.End();
            manager.RegisterCondition(GameConditionMaker.MakeCondition(def, ticksLeft));
        }
    }

    private static CompOrbitalAntenna FindUplink(List<DataNet> nets, Pawn overseer, bool requiresTelevision)
    {
        foreach (var net in nets)
        {
            var antenna = net.UplinkFor(overseer, requiresTelevision);
            if (antenna != null) return antenna;
        }
        return null;
    }

    // Both callers have checked the adapter. Only the scheduled link refresh
    // commits the selected antenna, never targeting previews.
    internal HediffDef GetUsableLink(Pawn mech, Pawn overseer, Map sourceMap, IntVec3 targetCell,
        out float severity, out CompOrbitalAntenna uplink, out CompAsteroidRelay relay)
    {
        severity = 0f;
        uplink = null;
        relay = null;
        Map targetMap = mech.Map;
        if (overseer == null || sourceMap == null || targetMap == null ||
            !sourceMap.Tile.Valid || !targetMap.Tile.Valid ||
            sourceMap.IsPocketMap || targetMap.IsPocketMap ||
            !targetCell.InBounds(targetMap))
            return null;

        var asteroid = sourceMap != targetMap ? CompAsteroidRelay.FindProvider(targetMap.Tile) : null;
        if (asteroid == null && links.Count == 0) return null;
        var manager = sourceMap.GetComponent<DataLinkNetManager>();
        if (manager == null) return null;

        bool coveredMech = targetMap.roofGrid.RoofAt(mech.Position)?.isThickRoof == true;
        bool coveredTarget = targetCell == mech.Position ? coveredMech :
            targetMap.roofGrid.RoofAt(targetCell)?.isThickRoof == true;
        int now = Find.TickManager.TicksGame;
        HediffDef bestLink = null;
        var nets = manager.GetAllNets; // Flush any cable removals before testing a direct connection.
        if (asteroid != null)
        {
            if (PlaceWorker_AsteroidRelay.IsAsteroid(sourceMap))
                relay = CompAsteroidRelay.FindProvider(targetMap.Tile, sourceMap, overseer);
            if (relay == null)
            {
                uplink = FindUplink(nets, overseer, requiresTelevision: false);
                if (uplink != null) relay = asteroid;
            }
            if (relay != null)
            {
                bestLink = DataLinkDefOf.DMS2_DataLink_WirelessLatency_Asteroid;
                severity = coveredMech ? bestLink.maxSeverity : bestLink.initialSeverity;
            }
        }
        foreach (OrbitalRelayLink link in links)
        {
            if (link.Source != sourceMap.Tile || link.Target != targetMap.Tile || link.ExpiresAtTick <= now)
                continue;

            bool hijacked = link.Kind == OrbitalRelayKind.SatelliteHijack;
            if (hijacked && (coveredMech || coveredTarget)) continue;

            float linkSeverity = link.LatencySeverity(coveredMech);
            if (bestLink != null && linkSeverity >= severity) continue;
            var provider = FindUplink(nets, overseer, requiresTelevision: hijacked);
            if (provider == null) continue;
            bestLink = link.LatencyDef;
            severity = linkSeverity;
            uplink = provider;
            relay = null;
        }
        return bestLink;
    }
}
