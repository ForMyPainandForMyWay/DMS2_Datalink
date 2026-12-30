using System.Collections.Generic;
using Fortified;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS2_Datalink;

public sealed class JobDriver_EnterMaintenanceCabinet : JobDriver
{
    // A cabinet being modified is already reserved by its builder. Entering
    // does not consume or move the cabinet, so allow both jobs to coexist.
    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (job.targetA.Thing is not Building_MechMaintenanceCabinet cabinet) return false;
        if (!job.playerForced && cabinet.BayOf(pawn) < 0 && cabinet.Operational &&
            MechMaintenanceUtility.AutoMaintenance(pawn) && MechMaintenanceUtility.AssignedCabinet(pawn) == null &&
            cabinet.CanAccept(pawn, true).Accepted)
            cabinet.Assignment.TryAssignPawn(pawn);
        return cabinet.CanAccept(pawn).Accepted;
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => job.targetA.Thing is not Building_MechMaintenanceCabinet cabinet ||
            !cabinet.CanAccept(pawn).Accepted || pawn.Drafted || pawn.InMentalState || pawn.Downed ||
            (!job.playerForced && !MechMaintenanceUtility.AutoMaintenance(pawn)));
        if (job.targetA.Thing is Building_MaintenanceCabinetRow row)
            yield return Toils_Goto.GotoCell(row.EntryCell(pawn), PathEndMode.OnCell);
        else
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

    // Think-tree probes must not change ownership. Claim only when starting the job.
    public static Building_MechMaintenanceCabinet FindCabinet(Pawn pawn)
    {
        if (!pawn.Spawned) return null;
        var assigned = AssignedCabinet(pawn);
        if (assigned != null)
            return assigned.CanAccept(pawn).Accepted && !assigned.IsForbidden(pawn) &&
                pawn.CanReach(assigned.EntryCell(pawn), PathEndMode.OnCell, Danger.Some) ? assigned : null;

        Building_MechMaintenanceCabinet best = null;
        int nearest = int.MaxValue;
        foreach (var candidate in Building_MechMaintenanceCabinet.OnMap(pawn.Map))
        {
            if (!candidate.Operational || !candidate.CanAccept(pawn, true).Accepted || candidate.IsForbidden(pawn)) continue;
            IntVec3 spot = candidate.EntryCell(pawn);
            int distance = pawn.Position.DistanceToSquared(spot);
            if (distance >= nearest || !pawn.CanReach(spot, PathEndMode.OnCell, Danger.Some)) continue;
            best = candidate;
            nearest = distance;
        }
        return best;
    }

    public static Building_MechMaintenanceCabinet AssignedCabinet(Pawn pawn)
    {
        if (pawn?.MapHeld == null) return null;
        foreach (Building_MechMaintenanceCabinet cabinet in Building_MechMaintenanceCabinet.OnMap(pawn.MapHeld))
            if (cabinet.Assignment.AssignedPawnsForReading.Contains(pawn)) return cabinet;
        return null;
    }
}

public sealed class JobGiver_ReturnToMaintenanceCabinet : ThinkNode_JobGiver
{
    protected override Job TryGiveJob(Pawn pawn)
    {
        if (!pawn.Spawned || !pawn.IsColonyMech || pawn.Drafted || pawn.Downed || pawn.InMentalState ||
            pawn.IsFormingCaravan() || !MechMaintenanceUtility.AutoMaintenance(pawn)) return null;
        Building_MechMaintenanceCabinet cabinet = MechMaintenanceUtility.FindCabinet(pawn);
        if (cabinet == null) return null;
        return ReturnJob(pawn, cabinet);
    }

    internal static Job ReturnJob(Pawn pawn, Building_MechMaintenanceCabinet cabinet)
    {
        // Only automatic returns pass through this job giver. A failed search
        // falls through to docking, and each successful trip reduces the deficit.
        if (CeAmmoAdapter.Available && !cabinet.Modifications.HasOnlineAmmoSupply &&
            pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) &&
            pawn.needs?.energy?.CurLevel is not (<= JobGiver_GetEnergy.DefaultEnergyLevelThreshold) &&
            CabinetAmmoUtility.FindPickup(pawn, pawn) is { Thing: not null, Count: > 0 } pickup)
        {
            Job take = JobMaker.MakeJob(JobDefOf.TakeCountToInventory, pickup.Thing);
            take.count = pickup.Count;
            return take;
        }
        return JobMaker.MakeJob(MaintenanceDefOf.DMS2_EnterMaintenanceCabinet, cabinet);
    }
}

[HarmonyPatch(typeof(JobGiver_GetEnergy_SelfShutdown), "TryGiveJob")]
public static class Patch_AutoMaintenanceSkipsSelfShutdown
{
    public static bool Prefix(Pawn pawn, ref Job __result)
    {
        if (!MechMaintenanceUtility.AutoMaintenance(pawn) ||
            MechMaintenanceUtility.FindCabinet(pawn) == null) return true;
        __result = null;
        return false;
    }
}

[HarmonyPatch(typeof(ThinkNode_ConditionalLowEnergy), "Satisfied")]
public static class Patch_AutoMaintenanceLeavesSelfShutdown
{
    public static bool Prefix(Pawn pawn, ref bool __result)
    {
        if (pawn.needs?.energy == null || !pawn.needs.energy.IsLowEnergySelfShutdown ||
            !MechMaintenanceUtility.AutoMaintenance(pawn)) return true;
        Building_MechMaintenanceCabinet cabinet = MechMaintenanceUtility.FindCabinet(pawn);
        if (cabinet == null) return true;
        __result = false;
        return false;
    }
}
