using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace DMS2_Datalink;

public sealed class PlaceWorker_AsteroidRelay : PlaceWorker
{
    // The generator survives claiming a site even if its map parent changes.
    internal static bool IsAsteroid(Map map) =>
        DataLinkDefOf.DMS2_DataLink_AsteroidRelay != null && map is { IsPocketMap: false } && map.Tile.Valid &&
        (map.Parent is BasicAsteroidMapParent or ResourceAsteroidMapParent ||
         map.generatorDef?.defName is "Asteroid" or "AsteroidBasic" or "OrbitalItemStash");

    public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot,
        Map map, Thing thingToIgnore = null, Thing thing = null)
    {
        if (!IsAsteroid(map)) return "DMS2_AsteroidOnly".Translate();
        return AcceptanceReport.WasAccepted;
    }
}

public sealed class CompProperties_AsteroidRelay : CompProperties_OrbitalTransmitter
{
    public CompProperties_AsteroidRelay()
    {
        compClass = typeof(CompAsteroidRelay);
        nodeKind = DataLinkNodeKind.AsteroidRelay;
    }
}

public sealed class CompAsteroidRelay : CompOrbitalTransmitter
{
    private PlanetTile destination = PlanetTile.Invalid;

    // Only the link refresh commits traffic. Range previews and opening the
    // inspector must neither count mechs nor wake the transmitter.
    private readonly Dictionary<Pawn, int> forwarded = new();
    private int sampleTick = -1;

    internal void NotifyForwarding(int now, Pawn overseer)
    {
        if (sampleTick != now)
        {
            forwarded.Clear();
            sampleTick = now;
        }
        forwarded[overseer] = forwarded.GetValueOrDefault(overseer) + 1;
        NotifyTransmitting(now);
    }

    internal int ForwardingCount(Pawn overseer) =>
        Transmitting && IsPowered && overseer != null ? forwarded.GetValueOrDefault(overseer) : 0;

    protected override void StandBy()
    {
        forwarded.Clear();
        base.StandBy();
    }

    internal bool IsDestination(Map map) => destination.Valid && map.Tile == destination;

    public override bool NetworkEligible => PlaceWorker_AsteroidRelay.IsAsteroid(parent.Map);

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref destination, "dms2RelayDestination", PlanetTile.Invalid);
    }

    private bool Available => parent.Spawned && parent.Faction == Faction.OfPlayer && NetworkEligible && IsPowered;

    // Prefer the same physical relay for all mechs on this route, even when
    // saving, rebuilding a map or changing the order of its building list.
    internal static CompAsteroidRelay FindProvider(PlanetTile target, Map wiredSource = null, Pawn commander = null)
    {
        var def = DataLinkDefOf.DMS2_DataLink_AsteroidRelay;
        if (def == null || !target.Valid) return null;
        CompAsteroidRelay best = null;
        foreach (Map map in Find.Maps)
        {
            if (wiredSource != null && map != wiredSource) continue;
            if (!PlaceWorker_AsteroidRelay.IsAsteroid(map) || target == map.Tile) continue;
            foreach (Thing thing in map.listerThings.ThingsOfDef(def))
            {
                var relay = thing.TryGetComp<CompAsteroidRelay>();
                if (relay == null || relay.destination != target || !relay.Available) continue;
                if (wiredSource != null && relay.dataNet?.HasPoweredSigFor(commander) != true) continue;
                if (best == null || thing.thingIDNumber < best.parent.thingIDNumber) best = relay;
            }
        }
        return best;
    }

    internal static bool HasCoverage(PlanetTile target) => FindProvider(target) != null;

    internal static List<CompAsteroidRelay> AvailableForAssignment()
    {
        var relays = new List<CompAsteroidRelay>();
        foreach (Map map in Find.Maps)
        {
            if (!PlaceWorker_AsteroidRelay.IsAsteroid(map)) continue;
            foreach (Thing thing in map.listerThings.ThingsOfDef(DataLinkDefOf.DMS2_DataLink_AsteroidRelay))
                if (thing.TryGetComp<CompAsteroidRelay>() is { Available: true } relay)
                    relays.Add(relay);
        }
        relays.Sort((a,b) => a.parent.thingIDNumber.CompareTo(b.parent.thingIDNumber));
        return relays;
    }

    internal string AssignmentLabel =>
        $"{parent.Map.Parent.LabelCap} ({parent.Position.x}, {parent.Position.z}) — {CompInspectStringExtra()}";

    private void Assign(PlanetTile tile)
    {
        if (tile == destination) return;
        StandBy();
        destination = tile;
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (!parent.Spawned || parent.Faction != Faction.OfPlayer || !NetworkEligible) yield break;
        yield return new Command_Action
        {
            defaultLabel = "DMS2_RelayAssign".Translate(),
            defaultDesc = "DMS2_RelayAssignDesc".Translate(),
            groupable = false,
            icon = parent.def.uiIcon,
            action = () => ChooseDestination(null)
        };
        if (destination.Valid)
        {
            yield return new Command_Action
            {
                defaultLabel = "DMS2_RelayClear".Translate(),
                defaultDesc = "DMS2_RelayClearDesc".Translate(),
                groupable = false,
                icon = TexCommand.ClearPrioritizedWork,
                action = () => Assign(PlanetTile.Invalid)
            };
        }
    }

    private static string TargetLabel(PlanetTile tile)
    {
        string name = Find.WorldObjects.MapParentAt(tile)?.LabelCap.ToString() ?? tile.LayerDef.LabelCap.ToString();
        return "DMS2_RelayLocation".Translate(name, tile.tileId.ToString());
    }

    internal void ChooseDestination(CompOrbitalAntenna antenna)
    {
        bool CanAssign() => parent.Spawned && parent.Faction == Faction.OfPlayer && NetworkEligible &&
            (antenna == null || (IsPowered && antenna.parent.Spawned &&
                antenna.parent.Faction == Faction.OfPlayer && antenna.IsPowered));
        if (!CanAssign()) return;
        Map origin = parent.Map;

        PlanetTile focus = destination;
        if (!focus.Valid && antenna != null && !antenna.parent.Map.IsPocketMap)
            focus = antenna.parent.Map.Tile;
        if (!focus.Valid || focus == origin.Tile)
            focus = Find.WorldGrid.Surface.GetClosestTile_NewTemp(origin.Tile);
        CameraJumper.TryJump(focus.Valid ? focus : origin.Tile);
        Find.WorldSelector.ClearSelection();
        bool Valid(GlobalTargetInfo t) => t.IsValid && t.Tile.Valid && t.Tile != origin.Tile &&
            Find.WorldGrid.InBounds(t.Tile) && t.WorldObject is not PocketMapParent;
        Find.WorldTargeter.BeginTargeting(t =>
        {
            if (!CanAssign() || parent.Map != origin) return true;
            if (!Valid(t)) return false;
            Assign(t.Tile);
            return true;
        }, canTargetTiles: true, mouseAttachment: parent.def.uiIcon, closeWorldTabWhenFinished: true,
            extraLabelGetter: t => Valid(t) ? "DMS2_RelaySelect".Translate(TargetLabel(t.Tile))
                : "DMS2_RelayChooseOther".Translate(), canSelectTarget: Valid, showCancelButton: true);
    }

    public override string CompInspectStringExtra()
    {
        if (!NetworkEligible) return "DMS2_AsteroidOnly".Translate();
        if (!destination.Valid) return "DMS2_RelayUnassigned".Translate();
        string key = !Available ? "DMS2_RelayOffline" : Transmitting ? "DMS2_RelayOnline" : "DMS2_RelayStandby";
        return key.Translate(TargetLabel(destination));
    }
}

// The condition is a short-lived UI indicator only. Commands always revalidate the building.
public sealed class GameCondition_AsteroidCoverage : GameCondition
{
    public override string TooltipString => $"{LabelCap}\n\n{Description}";
}
