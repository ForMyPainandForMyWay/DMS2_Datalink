using System.Collections.Generic;
using Fortified;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS2_Datalink;

public sealed class JobDriver_EnterMaintenanceCabinet : JobDriver
{
    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => job.targetA.Thing is not Building_MechMaintenanceCabinet cabinet ||
            !cabinet.CanAccept(pawn).Accepted || pawn.Drafted || pawn.InMentalState || pawn.Downed ||
            (!job.playerForced && !MechMaintenanceUtility.AutoMaintenance(pawn)));
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell);
        Toil enter = ToilMaker.MakeToil();
        enter.initAction = () => ((Building_MechMaintenanceCabinet)job.targetA.Thing).TryAccept(pawn);
        enter.defaultCompleteMode = ToilCompleteMode.Instant;
        yield return enter;
    }
}

public static class MechMaintenanceUtility
{
    // Fortified 的指挥型机兵通过自身 IOverseerMech.WorkMode 切换工作模式，
    // 不跟随原版控制组的 WorkMode；两者任一为自动维护即视为处于该模式。
    public static bool AutoMaintenance(Pawn pawn)
    {
        if (pawn == null) return false;
        if (pawn is IOverseerMech overseerMech && overseerMech.WorkMode == MaintenanceDefOf.DMS2_AutoMaintenance)
            return true;
        return pawn.GetOverseer()?.mechanitor?.GetControlGroup(pawn)?.WorkMode == MaintenanceDefOf.DMS2_AutoMaintenance;
    }

    public static Building_MechMaintenanceCabinet AssignedCabinet(Pawn pawn)
    {
        if (pawn?.MapHeld == null) return null;
        foreach (Building_MechMaintenanceCabinet cabinet in Building_MechMaintenanceCabinet.OnMap(pawn.MapHeld))
            if (cabinet.AssignedMech == pawn) return cabinet;
        return null;
    }
}

public sealed class JobGiver_ReturnToMaintenanceCabinet : ThinkNode_JobGiver
{
    protected override Job TryGiveJob(Pawn pawn)
    {
        if (!pawn.Spawned || !pawn.IsColonyMech || pawn.Drafted || pawn.Downed || pawn.InMentalState ||
            pawn.IsFormingCaravan() || !MechMaintenanceUtility.AutoMaintenance(pawn)) return null;
        Building_MechMaintenanceCabinet cabinet = MechMaintenanceUtility.AssignedCabinet(pawn);
        if (cabinet == null || !cabinet.CanAccept(pawn).Accepted || cabinet.IsForbidden(pawn) ||
            !pawn.CanReserveAndReach(cabinet, PathEndMode.InteractionCell, Danger.Some)) return null;
        return JobMaker.MakeJob(MaintenanceDefOf.DMS2_EnterMaintenanceCabinet, cabinet);
    }
}
