using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

// Let the vanilla pod own the mech as a world pawn for the entire journey.
// The arrival action is stored on the outbound flyer and then on the world object.
public sealed class OrbitalArrival : TransportersArrivalAction
{
    private int sourceId, destinationId;
    private IntVec3 origin, landing;
    internal bool follow;
    public override bool GeneratesMap => false;

    public OrbitalArrival() { }

    internal OrbitalArrival(Map source, IntVec3 origin, Map destination, IntVec3 landing)
    {
        sourceId = source.uniqueID;
        destinationId = destination.uniqueID;
        this.origin = origin;
        this.landing = landing;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref sourceId, "sourceId");
        Scribe_Values.Look(ref destinationId, "destinationId");
        Scribe_Values.Look(ref origin, "origin");
        Scribe_Values.Look(ref landing, "landing");
    }

    internal void Reserve(Map map, HashSet<IntVec3> cells)
    {
        if (map.uniqueID == destinationId) cells.Add(landing);
    }

    internal bool TryDepart(OrbitalMechFlyer flyer, bool watch)
    {
        Map destination = Find.Maps.Find(m => m.uniqueID == destinationId);
        if (!OrbitalDrop.CanTarget(destination)) return false;
        var tile = destination.Tile;
        var entry = tile.Layer.GetClosestTile_NewTemp(flyer.Map.Tile);
        if (!entry.Valid) entry = tile;
        var pod = (OrbitalTransport)WorldObjectMaker.MakeWorldObject(
            WorldObjectDefOf.TravellingTransporters, new OrbitalTransport());
        pod.SetFaction(Faction.OfPlayer);
        pod.Tile = entry;
        pod.destinationTile = tile;
        pod.arrivalAction = this;
        var cargo = new ActiveTransporterInfo();
        if (!flyer.GetDirectlyHeldThings().TryTransferToContainer(flyer.FlyingPawn, cargo.innerContainer))
            return false;
        Find.WorldObjects.Add(pod);
        // The cabinet already despawned its occupant. Calling ExitMap a second
        // time would also run the pawn's normal map-exit jobs and notifications.
        pod.AddTransporter(cargo, justLeftTheMap: false);
        if (watch && Find.CurrentMap == flyer.Map && !WorldRendererUtility.WorldSelected &&
            !Find.Targeter.IsTargeting && Find.CameraDriver.CurrentViewRect.Contains(origin))
        {
            CameraJumper.TryJump(entry);
            Find.WorldSelector.ClearSelection();
            Find.WorldSelector.Select(pod, playSound: false);
            follow = true;
        }
        return true;
    }

    public override void Arrived(List<ActiveTransporterInfo> transporters, PlanetTile tile)
    {
        Map map = Find.Maps.Find(m => m.uniqueID == destinationId && m.Tile == tile);
        IntVec3 cell = landing;
        if (!OrbitalDrop.CanTarget(map))
        {
            // A temporary destination may close in transit. Recover the mech at
            // its source or another loaded home instead of losing the passenger.
            map = Find.Maps.Find(m => !m.Disposed && m.uniqueID == sourceId)
                ?? Find.Maps.Find(m => !m.Disposed && m.IsPlayerHome)
                ?? Find.Maps.Find(m => !m.Disposed);
            cell = map.uniqueID == sourceId && origin.InBounds(map) ? origin : map.Center;
            Messages.Message("DMS2_DropDiverted".Translate(), new TargetInfo(cell, map), MessageTypeDefOf.CautionInput);
        }
        TransportersArrivalActionUtility.RemovePawnsFromWorldPawns(transporters);
        foreach (var pod in transporters)
        {
            if (!OrbitalMechFlyer.Descend(pod, map, cell))
                DropPodUtility.MakeDropPodAt(cell, map, pod);
        }
        if (follow) CameraJumper.TryJump(cell, map, CameraJumper.MovementMode.Cut);
    }
}

// Keep the standard transport-pod art, ticking, world-pawn handling and saves.
// A directly overhead drop has identical start and end tiles. Vanilla completes
// that trip in one tick, so give very short trips a visible final approach.
public sealed class OrbitalTransport : TravellingTransporters
{
    private const int MinTicks = 90;
    private const float MinArc = MinTicks * 0.00025f;
    private int approachTicks = -1;

    public override void PostAdd()
    {
        base.PostAdd();
        var start = Find.WorldGrid.GetTileCenter(Tile).normalized;
        var end = Find.WorldGrid.GetTileCenter(destinationTile).normalized;
        if (GenMath.SphericalDistance(start, end) < MinArc) approachTicks = 0;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref approachTicks, "approachTicks", -1);
    }

    public override Vector3 DrawPos
    {
        get
        {
            if (approachTicks < 0) return base.DrawPos;
            Vector3 end = Find.WorldGrid.GetTileCenter(destinationTile);
            Vector3 start = Find.WorldGrid.GetTileCenter(Tile);
            Vector3 tangent = Vector3.ProjectOnPlane(start - end, end.normalized);
            if (tangent.sqrMagnitude < 0.0001f)
                tangent = Vector3.Cross(end, Mathf.Abs(end.normalized.y) < 0.95f ? Vector3.up : Vector3.forward);
            float remaining = 1f - Mathf.Clamp01(approachTicks / (float)MinTicks);
            return (end.normalized + tangent.normalized * (remaining * MinArc)).normalized * end.magnitude;
        }
    }

    protected override void TickInterval(int delta)
    {
        if (arrivalAction is OrbitalArrival route && route.follow)
        {
            route.follow = WorldRendererUtility.WorldSelected && Find.WorldSelector.SingleSelectedObject == this
                && !Find.WorldTargeter.IsTargeting;
            // Leave room for the icon to cross the view. Pan on long trips
            // only after it has moved away from the camera's center.
            if (route.follow)
            {
                var camera = Find.WorldCameraDriver;
                var center = camera.CurrentlyLookingAtPointOnSphere;
                var heading = DrawPos.normalized;
                const float margin = 0.04f;
                float separation = GenMath.SphericalDistance(center, heading);
                if (separation > margin)
                    camera.JumpTo(Vector3.Slerp(heading, center, margin / separation));
            }
        }
        // A world with no open map has nowhere to deliver the passenger yet.
        if (!Find.Maps.Exists(m => !m.Disposed)) return;
        if (approachTicks >= 0)
        {
            approachTicks += delta;
            if (approachTicks < MinTicks) return;
            delta = approachTicks;
            approachTicks = -1;
        }
        base.TickInterval(delta);
    }
}
