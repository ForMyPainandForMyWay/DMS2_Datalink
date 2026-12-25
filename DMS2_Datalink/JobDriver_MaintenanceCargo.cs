using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

public sealed class JobDriver_StartMaintenanceCargo : JobDriver
{
    private Building_MaintenanceTerminal Terminal => job.targetA.Thing as Building_MaintenanceTerminal;

    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        Terminal?.CanStart == true && pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => Terminal?.CanStart != true);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Wait(45, TargetIndex.A).WithProgressBarToilDelay(TargetIndex.A);
        yield return Toils_General.Do(() => Terminal.StartRaising());
    }
}

public sealed class WorkGiver_StartMaintenanceCargo : WorkGiver_Scanner
{
    public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForDef(MaintenanceDefOf.DMS2_MaintenanceTerminal);
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override Job JobOnThing(Pawn pawn, Thing thing, bool forced = false)
    {
        if (thing is not Building_MaintenanceTerminal terminal || !terminal.CanStart ||
            terminal.Faction != pawn.Faction || terminal.IsForbidden(pawn) ||
            !pawn.CanReserveAndReach(terminal, PathEndMode.Touch, Danger.Some)) return null;
        return JobMaker.MakeJob(MaintenanceDefOf.DMS2_StartMaintenanceCargo, terminal);
    }
}

public sealed class WorkGiver_LoadMaintenanceCargo : WorkGiver_Scanner
{
    public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForDef(MaintenanceDefOf.DMS2_MaintenanceTerminal);
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override Job JobOnThing(Pawn pawn, Thing thing, bool forced = false)
    {
        if (thing is not Building_MaintenanceTerminal terminal || !terminal.IsLoading ||
            terminal.Faction != pawn.Faction || terminal.IsForbidden(pawn) ||
            !pawn.CanReserveAndReach(terminal, PathEndMode.Touch, Danger.Some)) return null;
        foreach (ThingDef def in terminal.InboundTypes)
        {
            int wanted = Math.Min(terminal.InboundCount(def), pawn.carryTracker.MaxStackSpaceEver(def));
            if (wanted <= 0) continue;
            Thing source = GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, ThingRequest.ForDef(def),
                PathEndMode.ClosestTouch, TraverseParms.For(pawn), 9999f,
                stack => !stack.IsForbidden(pawn) && !stack.Position.Fogged(pawn.Map) && pawn.CanReserve(stack));
            if (source == null) continue;
            Job job = JobMaker.MakeJob(MaintenanceDefOf.DMS2_LoadMaintenanceCargo, terminal, source);
            job.count = Math.Min(wanted, source.stackCount);
            return job;
        }
        return null;
    }
}

public sealed class JobDriver_LoadMaintenanceCargo : JobDriver
{
    private Building_MaintenanceTerminal Terminal => job.targetA.Thing as Building_MaintenanceTerminal;

    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        Terminal?.IsLoading == true &&
        pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed) &&
        pawn.Reserve(job.targetB, job, 1, job.count, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => Terminal?.IsLoading != true || Terminal.Faction != pawn.Faction);
        this.FailOnDestroyedNullOrForbidden(TargetIndex.B);
        AddFinishAction(condition =>
        {
            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried != null && carried == job.targetB.Thing && pawn.Spawned)
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
        });
        yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.ClosestTouch);
        yield return Toils_Haul.StartCarryThing(TargetIndex.B, reserve: false);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Wait(30, TargetIndex.A);
        yield return Toils_General.Do(() =>
        {
            if (!Terminal.ReceiveLoad(pawn.carryTracker.CarriedThing))
                EndJobWith(JobCondition.Incompletable);
        });
    }
}
