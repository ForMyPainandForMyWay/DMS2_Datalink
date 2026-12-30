using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

// A single building with three stable berths along its long axis.
public sealed class Building_MaintenanceCabinetRow : Building_MechMaintenanceCabinet
{
    public Building_MaintenanceCabinetRow() : base(3) { }

    internal static Rot4 CabinetRotation(Rot4 rotation) => new Rot4((rotation.AsInt + 1) & 3);
    internal override Rot4 CabinetFacing => CabinetRotation(Rotation);

    internal override IntVec3 BayOffset(int index) => Rotation.IsHorizontal
        ? new IntVec3(index - 1, 0, 0)
        : new IntVec3(0, 0, 1 - index);

    protected internal override Vector3 BayDrawCenter(int index, Vector3 drawLoc)
    {
        drawLoc = base.BayDrawCenter(index, drawLoc);
        // Match the painted guides at 256 px per cell. Doors stay on the grid.
        IntVec3 slot = BayOffset(index);
        drawLoc.x += slot.x * (216f / 256f);
        drawLoc.z += slot.z * (236f / 256f);
        // In the side opening, nearer hulls cover the feet of taller mechs behind them.
        drawLoc.y = AltitudeLayer.BuildingBelowTop.AltitudeFor((1 - slot.z) * 0.25f);
        return drawLoc;
    }

    internal Pawn OccupantUnderMouse(Vector3 clickPos)
    {
        // Include empty bays so their clicks never spill over to a neighbor.
        Vector3 center = DrawPos;
        int nearest = 0;
        float best = float.MaxValue;
        for (int i = 0; i < Capacity; i++)
        {
            float distance = (BayDrawCenter(i, center) - clickPos).MagnitudeHorizontalSquared();
            if (distance >= best) continue;
            best = distance;
            nearest = i;
        }
        return OccupantAt(nearest);
    }
}

public sealed class PlaceWorker_MaintenanceCabinetRow : PlaceWorker
{
    public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot,
        Map map, Thing thingToIgnore = null, Thing thing = null)
    {
        Rot4 facing = Building_MaintenanceCabinetRow.CabinetRotation(rot);
        var worker = new PlaceWorker_PreventInteractionSpotOverlap();
        foreach (IntVec3 cell in GenAdj.OccupiedRect(loc, rot, checkingDef.Size))
        {
            IntVec3 spot = cell + facing.Opposite.FacingCell;
            if (!spot.InBounds(map) || !spot.Standable(map))
                return "DMS2_CabinetInteractionSpots".Translate();
            var report = worker.AllowsPlacing(MaintenanceDefOf.DMS2_MechMaintenanceCabinet,
                cell, facing, map, thingToIgnore, thing);
            if (!report.Accepted) return report;
        }
        return AcceptanceReport.WasAccepted;
    }
}
