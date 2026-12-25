using System.Collections.Generic;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

// Retains the vanilla bed's owner window and assignment overlay.
public sealed class CompAssignableToPawn_MechCabinet : CompAssignableToPawn
{
    public override IEnumerable<Pawn> AssigningCandidates
    {
        get
        {
            if (!parent.Spawned) yield break;
            foreach (Pawn pawn in parent.Map.mapPawns.AllPawnsSpawned)
                if (CanAssignTo(pawn).Accepted) yield return pawn;
            foreach (Building_MechMaintenanceCabinet cabinet in Building_MechMaintenanceCabinet.OnMap(parent.Map))
                if (cabinet.Occupant is Pawn pawn && CanAssignTo(pawn).Accepted) yield return pawn;
        }
    }

    public override AcceptanceReport CanAssignTo(Pawn pawn)
    {
        return pawn != null && !pawn.Dead && pawn.IsColonyMech && pawn.MapHeld == parent.MapHeld
            ? AcceptanceReport.WasAccepted
            : "只能指定本地图的殖民地机兵。";
    }

    public override bool AssignedAnything(Pawn pawn)
    {
        if (assignedPawns.Contains(pawn)) return true;
        foreach (Building_MechMaintenanceCabinet cabinet in Building_MechMaintenanceCabinet.OnMap(parent.MapHeld))
            if (cabinet.Assignment.AssignedPawnsForReading.Contains(pawn)) return true;
        return false;
    }

    public override void TryAssignPawn(Pawn pawn)
    {
        if (!CanAssignTo(pawn).Accepted || AssignedPawnsForReading.Contains(pawn)) return;
        var cabinet = (Building_MechMaintenanceCabinet)parent;
        // Keep all assignments intact if either occupied cabinet cannot release safely.
        if (cabinet.Occupant != null && !cabinet.TryRelease(false)) return;
        foreach (Building_MechMaintenanceCabinet other in Building_MechMaintenanceCabinet.OnMap(parent.Map))
        {
            if (other == cabinet || !other.Assignment.AssignedPawnsForReading.Contains(pawn)) continue;
            if (other.Occupant == pawn && !other.TryRelease(false)) return;
        }
        foreach (Building_MechMaintenanceCabinet other in Building_MechMaintenanceCabinet.OnMap(parent.Map))
            if (other != cabinet) other.Assignment.TryUnassignPawn(pawn);
        for (int i = assignedPawns.Count - 1; i >= 0; i--)
            base.TryUnassignPawn(assignedPawns[i]);
        base.TryAssignPawn(pawn);
    }

    public override void TryUnassignPawn(Pawn pawn, bool sort = true, bool uninstall = false)
    {
        var cabinet = (Building_MechMaintenanceCabinet)parent;
        if (cabinet.Spawned && cabinet.Occupant == pawn && !cabinet.TryRelease(false)) return;
        base.TryUnassignPawn(pawn, sort, uninstall);
    }

    protected override string GetAssignmentGizmoDesc() => "指定使用此维护柜的机兵；每名机兵只能拥有一个维护柜。";
    protected override bool CanSetUninstallAssignedPawn(Pawn pawn) => CanAssignTo(pawn).Accepted;
}
