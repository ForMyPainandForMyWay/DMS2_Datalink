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
            return "只能指定本地图的殖民地机兵。";
        return ((Building_MechMaintenanceCabinet)parent).Fits(pawn)
            ? AcceptanceReport.WasAccepted
            : "机兵体型与维护柜尺寸不匹配。";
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
        int preferred = cabinet.FreeBay(pawn);
        if (cabinet.Capacity > 1)
        {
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
        "指定使用此维护柜的机兵；每名机兵只能拥有一个维护柜。三联柜的绑定界面会按 1、2、3 号位显示对应机兵。";
    protected override bool CanSetUninstallAssignedPawn(Pawn pawn) => CanAssignTo(pawn).Accepted;
}
