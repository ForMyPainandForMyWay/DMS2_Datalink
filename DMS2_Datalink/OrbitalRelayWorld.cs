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

    internal static bool IsActiveOn(Map map)
    {
        var manager = map?.gameConditionManager;
        return manager != null &&
               (manager.GetActiveCondition(DataLinkDefOf.DMS2_DataLink_OrbitalRelay) is { Expired: false } ||
                manager.GetActiveCondition(DataLinkDefOf.DMS2_DataLink_OrbitalRelayFacility) is { Expired: false });
    }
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
        if (links.Count == 0 || now % 60 != 0)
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
            SyncMapCondition(map, now, OrbitalRelayKind.SatelliteHijack, DataLinkDefOf.DMS2_DataLink_OrbitalRelay);
            SyncMapCondition(map, now, OrbitalRelayKind.RelayFacility, DataLinkDefOf.DMS2_DataLink_OrbitalRelayFacility);
        }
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

    public bool HasOrbCoverage(Pawn mech, Pawn overseer, Map sourceMap, IntVec3 targetCell)
    {
        return GetUsableLink(mech, overseer, sourceMap, targetCell, out _) != null;
    }

    internal OrbitalRelayLink GetUsableLink(Pawn mech, Pawn overseer, Map sourceMap, IntVec3 targetCell,
        out float severity)
    {
        severity = 0f;
        Map targetMap = mech.Map;
        if (links.Count == 0 || sourceMap == null || targetMap == null ||
            !sourceMap.Tile.Valid || !targetMap.Tile.Valid ||
            sourceMap.IsPocketMap || targetMap.IsPocketMap ||
            !targetCell.InBounds(targetMap) ||
            !DataLinkNetManager.HasNetworkAdapter(mech))
            return null;

        var manager = sourceMap.GetComponent<DataLinkNetManager>();
        if (manager == null) return null;

        bool coveredMech = targetMap.roofGrid.RoofAt(mech.Position)?.isThickRoof == true;
        bool coveredTarget = targetMap.roofGrid.RoofAt(targetCell)?.isThickRoof == true;
        int now = Find.TickManager.TicksGame;
        OrbitalRelayLink bestLink = null;
        foreach (OrbitalRelayLink link in links)
        {
            if (link.Source != sourceMap.Tile || link.Target != targetMap.Tile || link.ExpiresAtTick <= now)
                continue;

            bool hijacked = link.Kind == OrbitalRelayKind.SatelliteHijack;
            if (hijacked && (coveredMech || coveredTarget)) continue;

            float linkSeverity = link.LatencySeverity(coveredMech);
            if (bestLink != null && linkSeverity >= severity) continue;
            if (!manager.GetAllNets.Exists(net => net.CanUpLinkFor(overseer, requiresTelevision: hijacked)))
                continue;

            bestLink = link;
            severity = linkSeverity;
        }
        return bestLink;
    }
}
