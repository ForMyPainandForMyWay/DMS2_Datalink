using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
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
                for (int i = 0; i < cabinet.Capacity; i++)
                    if (cabinet.OccupantAt(i) is Pawn pawn && CanAssignTo(pawn).Accepted) yield return pawn;
        }
    }

    public override AcceptanceReport CanAssignTo(Pawn pawn)
    {
        if (pawn == null || pawn.Dead || !pawn.IsColonyMech || pawn.MapHeld != parent.MapHeld)
            return "DMS2_AssignInvalidPawn".Translate();
        return ((Building_MechMaintenanceCabinet)parent).Fits(pawn)
            ? AcceptanceReport.WasAccepted
            : "DMS2_CabinetWrongSize".Translate();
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
        int preferred = -1;
        if (cabinet.Capacity > 1)
        {
            preferred = cabinet.FreeBay(pawn);
            if (preferred < 0) preferred = cabinet.FreeBay();
            if (preferred < 0) return;
        }
        else if (cabinet.Occupant != null && !cabinet.TryRelease(false)) return;
        foreach (Building_MechMaintenanceCabinet other in Building_MechMaintenanceCabinet.OnMap(parent.Map))
        {
            if (other == cabinet || !other.Assignment.AssignedPawnsForReading.Contains(pawn)) continue;
            if (other.Holds(pawn) && !other.TryRelease(pawn, false)) return;
        }
        foreach (Building_MechMaintenanceCabinet other in Building_MechMaintenanceCabinet.OnMap(parent.Map))
            if (other != cabinet && other.Assignment.AssignedPawnsForReading.Contains(pawn))
                other.Assignment.TryUnassignPawn(pawn);
        if (cabinet.Capacity == 1)
            for (int i = assignedPawns.Count - 1; i >= 0; i--)
                base.TryUnassignPawn(assignedPawns[i]);
        base.TryAssignPawn(pawn);
        cabinet.SyncBays(pawn, preferred);
    }

    public override void TryUnassignPawn(Pawn pawn, bool sort = true, bool uninstall = false)
    {
        var cabinet = (Building_MechMaintenanceCabinet)parent;
        if (cabinet.Spawned && cabinet.Holds(pawn) && !cabinet.TryRelease(pawn, false)) return;
        base.TryUnassignPawn(pawn, sort, uninstall);
        if (cabinet.Spawned) cabinet.SyncBays();
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (!ShouldShowAssignmentGizmo()) yield break;
        var command = new Command_Action
        {
            defaultLabel = GetAssignmentGizmoLabel(),
            icon = ContentFinder<Texture2D>.Get("UI/Commands/AssignOwner", true),
            defaultDesc = GetAssignmentGizmoDesc(),
            action = () => Find.WindowStack.Add(new Dialog_AssignMechCabinetBays(this)),
            hotKey = KeyBindingDefOf.Misc4
        };
        if (!Props.noAssignablePawnsDesc.NullOrEmpty() && !AssigningCandidates.Any())
            command.Disable(Props.noAssignablePawnsDesc);
        yield return command;
    }

    protected override string GetAssignmentGizmoDesc() =>
        (parent is Building_MechMaintenanceCabinet { Capacity: 2 }
            ? "DMS2_DoubleAssignGizmoDesc" : "DMS2_AssignGizmoDesc").Translate();
    protected override bool CanSetUninstallAssignedPawn(Pawn pawn) => CanAssignTo(pawn).Accepted;
}
