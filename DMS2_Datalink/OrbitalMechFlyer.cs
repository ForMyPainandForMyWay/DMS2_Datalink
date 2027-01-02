using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace DMS2_Datalink;

// Both local legs use PawnFlyer's native progress curve, shadow and pawn renderer.
// Only the ascent has a route. The destination stays fixed even if the launch
// column contains a roof or a building that a normal jump would route around.
public sealed class OrbitalMechFlyer : PawnFlyer
{
    private const int Height = 25;
    private OrbitalArrival route;
    private Effecter jets;
    private bool follow;
    private int retryTicks;

    internal static bool TakeOff(Building_MechMaintenanceCabinet cabinet, int bay, Pawn pawn,
        Map destination, IntVec3 cell, bool follow)
    {
        if (!OrbitalDrop.InSpace(cabinet.Map) || !OrbitalDrop.CanTarget(destination)) return false;
        var start = cabinet.BayDrawCenter(bay, cabinet.DrawPos);
        var route = new OrbitalArrival(cabinet.Map, start.ToIntVec3(), destination, cell);
        return SpawnLeg(cabinet.GetDirectlyHeldThings(), pawn, cabinet.Map, start, route, follow);
    }

    internal static bool Descend(ActiveTransporterInfo pod, Map map, IntVec3 cell) =>
        pod.SingleContainedThing is Pawn pawn &&
        SpawnLeg(pod.innerContainer, pawn, map, cell.ToVector3Shifted(), null, false);

    private static bool SpawnLeg(ThingOwner source, Pawn pawn, Map map, Vector3 ground,
        OrbitalArrival route, bool follow)
    {
        var def = MaintenanceDefOf.DMS2_OrbitalMechFlyer;
        if (def == null || !ground.ToIntVec3().InBounds(map)) return false;
        var leg = (OrbitalMechFlyer)ThingMaker.MakeThing(def);
        var top = ground.ToIntVec3();
        top.z = Mathf.Min(top.z + Height, map.Size.z - 1);
        leg.route = route;
        leg.follow = follow;
        leg.startVec = route != null ? ground : top.ToVector3Shifted();
        leg.startVec.y = pawn.def.Altitude;
        CabinetMechFlyer.Destination(leg) = route != null ? top : ground.ToIntVec3();
        CabinetMechFlyer.FlightDistance(leg) = Height;
        leg.flightEffecterDef = MaintenanceDefOf.JumpMechFlightEffect;
        var cargo = leg.GetDirectlyHeldThings();
        if (!source.TryTransferToContainer(pawn, cargo)) return false;
        try
        {
            GenSpawn.Spawn(leg, leg.startVec.ToIntVec3(), map, Rot4.South);
            if (leg.Spawned) pawn.Rotation = Rot4.South;
            return leg.Spawned;
        }
        finally
        {
            if (!leg.Spawned) cargo.TryTransferToContainer(pawn, source);
        }
    }

    internal static void AddReservations(Map map, HashSet<IntVec3> cells)
    {
        var def = MaintenanceDefOf.DMS2_OrbitalMechFlyer;
        if (def == null) return;
        foreach (Map source in Find.Maps)
        {
            foreach (var item in source.listerThings.ThingsOfDef(def))
            {
                if (item is not OrbitalMechFlyer flyer) continue;
                if (flyer.route != null) flyer.route.Reserve(map, cells);
                else if (source == map) cells.Add(CabinetMechFlyer.Destination(flyer));
            }
        }
        if (Find.World?.worldObjects == null) return;
        foreach (var flight in Find.WorldObjects.TravellingTransporters)
            if (flight.arrivalAction is OrbitalArrival route) route.Reserve(map, cells);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref route, "orbitalRoute");
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        jets?.Cleanup();
        base.Destroy(mode);
    }

    protected override void TickInterval(int delta)
    {
        if (ticksFlying < ticksFlightTime)
        {
            if (ticksFlying == 0)
            {
                FleckMaker.ThrowDustPuff(startVec + Gen.RandomHorizontalVector(0.5f), Map, 2f);
                jets = flightEffecterDef?.Spawn();
                jets?.Trigger(this, TargetInfo.Invalid);
            }
            else if (DrawPos.ToIntVec3().InBounds(Map))
            {
                jets ??= flightEffecterDef?.Spawn();
                jets?.EffectTick(this, TargetInfo.Invalid);
            }
            ticksFlying = Mathf.Min(ticksFlightTime, ticksFlying + delta);
            return;
        }
        if (retryTicks > 0 && (retryTicks -= delta) > 0) return;
        jets?.Cleanup();
        jets = null;
        // Cache the final pose before moving the passenger into the next holder.
        _ = DrawPos;
        if (route != null)
        {
            if (route.TryDepart(this, follow))
            {
                Destroy();
                return;
            }
            // The surface map disappeared while the mech was taking off.
            CabinetMechFlyer.Destination(this) = startVec.ToIntVec3();
            route = null;
            Messages.Message("DMS2_DropMapMissing".Translate(), this, MessageTypeDefOf.RejectInput, false);
        }
        var target = CabinetMechFlyer.Destination(this);
        var pawn = FlyingPawn;
        foreach (var cell in GenRadial.RadialCellsAround(target, 6f, true))
        {
            if (!CabinetMechFlyer.CanLand(cell, Map, pawn) ||
                !GetDirectlyHeldThings().TryDrop(pawn, cell, Map, ThingPlaceMode.Direct, out _, playDropSound: false)) continue;
            Building_MechMaintenanceCabinet.CompleteDeployment(pawn, Rot4.South, true);
            FleckMaker.ThrowDustPuff(cell.ToVector3Shifted() + Gen.RandomHorizontalVector(0.5f), Map, 2f);
            MaintenanceDefOf.DropPod_Impact_Mechanoid.PlayOneShot(new TargetInfo(cell, Map));
            Destroy();
            return;
        }
        // Do not destroy a loaded flyer if a construction job blocked the whole area.
        retryTicks = 30;
    }
}
