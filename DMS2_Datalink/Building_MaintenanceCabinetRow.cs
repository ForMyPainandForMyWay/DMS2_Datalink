using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

// The original three-bay cabinet has a shared, hand-drawn frame.
public class Building_MaintenanceCabinetRow : Building_MechMaintenanceCabinet
{
    public Building_MaintenanceCabinetRow() : this(3) { }
    protected Building_MaintenanceCabinetRow(int capacity) : base(capacity) { }

    internal static Rot4 CabinetRotation(Rot4 rotation) => new Rot4((rotation.AsInt + 1) & 3);
    internal override Rot4 CabinetFacing => CabinetRotation(Rotation);

    internal override IntVec3 BayOffset(int index) => Rotation.IsHorizontal
        ? new IntVec3(index - 1, 0, 0)
        : new IntVec3(0, 0, 1 - index);

    protected virtual Vector3 FrameOffset(int index)
    {
        // Match the painted guides at 256 px per cell. Doors stay on the grid.
        IntVec3 slot = BayOffset(index);
        return new Vector3(slot.x * (216f / 256f), 0, slot.z * (236f / 256f));
    }

    protected internal override Vector3 BayDrawCenter(int index, Vector3 drawLoc)
    {
        drawLoc = base.BayDrawCenter(index, drawLoc) + FrameOffset(index);
        // In the side opening, nearer hulls cover the feet of taller mechs behind them.
        drawLoc.y = AltitudeLayer.BuildingBelowTop.AltitudeFor(Rotation.IsHorizontal ? 0.25f : index * 0.25f);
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

// In a six-cell row the true center lies between cells. Use the same local
// door offsets as the placement ghost, and keep numbering left to right or back to front.
public abstract class Building_WideCabinetRow : Building_MaintenanceCabinetRow
{
    protected Building_WideCabinetRow(int capacity) : base(capacity) { }

    internal override IntVec3 SpotAt(int index)
    {
        int slot = Rotation == Rot4.East || Rotation == Rot4.South ? Capacity - 1 - index : index;
        return ThingUtility.InteractionCell(def.multipleInteractionCellOffsets[slot], Position, Rotation);
    }

    internal override IntVec3 BayOffset(int index) =>
        SpotAt(index) - Position + CabinetFacing.FacingCell * ((def.size.x + 1) / 2);

    protected override Vector3 FrameOffset(int index)
    {
        // The shared frame has a painted pad at the center of each 2- or 3-cell bay.
        float along = (index + 0.5f) * def.size.x - def.size.z * 0.5f;
        return Rotation.IsHorizontal ? new Vector3(along, 0, 0) : new Vector3(0, 0, -along);
    }
}

public sealed class Building_MediumCabinetRow : Building_WideCabinetRow
{
    public Building_MediumCabinetRow() : base(3) { }
}

public sealed class Building_LargeCabinetRow : Building_WideCabinetRow
{
    public Building_LargeCabinetRow() : base(2) { }
}

public sealed class PlaceWorker_MaintenanceCabinetRow : PlaceWorker
{
    public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot,
        Map map, Thing thingToIgnore = null, Thing thing = null)
    {
        if (checkingDef is not ThingDef def) return AcceptanceReport.WasAccepted;
        foreach (IntVec3 offset in def.multipleInteractionCellOffsets)
        {
            IntVec3 spot = ThingUtility.InteractionCell(offset, loc, rot);
            if (!spot.InBounds(map) || !spot.Standable(map))
                return "DMS2_CabinetInteractionSpots".Translate();
        }
        return new PlaceWorker_PreventInteractionSpotOverlap().AllowsPlacing(def, loc, rot, map, thingToIgnore, thing);
    }
}
