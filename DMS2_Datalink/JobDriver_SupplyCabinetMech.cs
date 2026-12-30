using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

public sealed class WorkGiver_SupplyCabinetMech : WorkGiver_Scanner
{
    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn) =>
        Building_MechMaintenanceCabinet.OnMap(pawn.Map).Where(c => c.HasAmmoRequest);

    public override bool ShouldSkip(Pawn pawn, bool forced = false) => !CeAmmoAdapter.Available;

    private static bool CanVisit(Pawn worker, Building_MechMaintenanceCabinet cabinet) =>
        cabinet.Spawned && cabinet.Faction == worker.Faction && !cabinet.IsForbidden(worker) &&
        !cabinet.IsBurning() && worker.CanReserveAndReach(cabinet, PathEndMode.Touch, Danger.Some);

    public override Job JobOnThing(Pawn pawn, Thing thing, bool forced = false)
    {
        if (thing is not Building_MechMaintenanceCabinet { HasAmmoRequest: true } cabinet ||
            !CanVisit(pawn, cabinet)) return null;
        for (int i = 0; i < cabinet.Capacity; i++)
        {
            if (!cabinet.AmmoRequestedAt(i) || cabinet.OccupantAt(i) is not Pawn mech) continue;
            Job job = DeliveryJob(pawn, cabinet, mech);
            if (job != null) return job;
        }
        return null;
    }

    private static Job DeliveryJob(Pawn worker, Building_MechMaintenanceCabinet cabinet, Pawn mech)
    {
        ThingCount pickup = CabinetAmmoUtility.FindPickup(worker, mech);
        if (pickup.Count <= 0) return null;
        Job job = JobMaker.MakeJob(MaintenanceDefOf.DMS2_SupplyCabinetMech, cabinet, pickup.Thing, mech);
        job.count = pickup.Count;
        job.workGiverDef = MaintenanceDefOf.DMS2_CabinetAmmoHauling;
        return job;
    }

    internal static FloatMenuOption OrderOption(Pawn worker, Building_MechMaintenanceCabinet cabinet,
        Pawn mech, int index)
    {
        string label = cabinet.Capacity == 1 ? "DMS2_OrderAmmoHaul".Translate(mech.LabelShortCap) :
            "DMS2_OrderBayAmmoHaul".Translate(index + 1, mech.LabelShortCap);
        if (!CanVisit(worker, cabinet))
            return new FloatMenuOption(label + "DMS2_AmmoCabinetBusy".Translate(), null);
        if (CabinetAmmoUtility.FindPickup(worker, mech).Count <= 0)
            return new FloatMenuOption(label + "DMS2_AmmoHaulUnavailable".Translate(), null);
        return new FloatMenuOption(label, () =>
        {
            if (cabinet.OccupantAt(index) != mech || !CanVisit(worker, cabinet)) return;
            cabinet.RequestAmmo(index, true);
            Job job = DeliveryJob(worker, cabinet, mech);
            if (job != null) worker.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        });
    }
}

public sealed class JobDriver_SupplyCabinetMech : JobDriver
{
    private Building_MechMaintenanceCabinet Cabinet => job.targetA.Thing as Building_MechMaintenanceCabinet;
    private Pawn Mech => job.targetC.Thing as Pawn;

    // Keep the original pawn as the recipient even if the cabinet is reassigned.
    private int RecipientBay => Cabinet.Capacity == 1 ? 0 : Cabinet.BayOf(Mech);
    private bool StillWanted
    {
        get
        {
            if (Cabinet is not { Spawned: true } cabinet || cabinet.Faction != pawn.Faction ||
                Mech is not { Dead: false } mech) return false;
            int index = RecipientBay;
            return index >= 0 && cabinet.OccupantAt(index) == mech && cabinet.AmmoRequestedAt(index);
        }
    }

    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        StillWanted && pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed) &&
        pawn.Reserve(job.targetB, job, CabinetAmmoUtility.StackClaimants, job.count, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOnDestroyedNullOrForbidden(TargetIndex.B);
        this.FailOn(() => !StillWanted || Cabinet.IsBurning());
        AddFinishAction(condition =>
        {
            // Partial deliveries and interrupted trips leave all remaining rounds on the map.
            if (pawn.Spawned && pawn.carryTracker.CarriedThing is Thing carried && carried == job.targetB.Thing)
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
        });
        yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.ClosestTouch);
        yield return Toils_Haul.StartCarryThing(TargetIndex.B, reserve: false);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Wait(30, TargetIndex.A).FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Do(() =>
        {
            if (!StillWanted || pawn.carryTracker.CarriedThing != job.targetB.Thing) return;
            CabinetAmmoUtility.Deliver(Mech, pawn.carryTracker.CarriedThing);
            Cabinet.RefreshAmmoNeed(RecipientBay);
        });
    }
}
