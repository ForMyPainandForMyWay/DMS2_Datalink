using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

public sealed class JobDriver_RepairCabinetMech : JobDriver
{
    private int ticksToNextRepair;
    private Building_MechMaintenanceCabinet Cabinet => job.targetA.Thing as Building_MechMaintenanceCabinet;
    private Pawn Mech => job.targetB.Thing as Pawn;

    internal static bool CanWorkOn(Pawn mechanitor, Building_MechMaintenanceCabinet cabinet, Pawn mech) =>
        cabinet is { Spawned: true } && cabinet.Faction == Faction.OfPlayer &&
        mechanitor is { Spawned: true } && mechanitor.Faction == cabinet.Faction && mechanitor.Map == cabinet.Map &&
        cabinet.Holds(mech) && mech is { Dead: false, IsColonyMech: true, InAggroMentalState: false } &&
        mech.needs?.energy != null &&
        MechanitorUtility.IsMechanitor(mechanitor) &&
        mechanitor.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);

    // Path to and reserve the cabinet, while keeping the original occupant as the repair target.
    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        CanWorkOn(pawn, Cabinet, Mech) && MechRepairUtility.CanRepair(Mech) &&
        pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => !CanWorkOn(pawn, Cabinet, Mech));
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);

        Toil repair = ToilMaker.MakeToil();
        repair.defaultCompleteMode = ToilCompleteMode.Never;
        repair.handlingFacing = true;
        repair.activeSkill = () => SkillDefOf.Crafting;
        repair.initAction = () => ticksToNextRepair = TicksPerRepair();
        repair.tickAction = RepairTick;
        repair.FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        repair.WithEffect(EffecterDefOf.MechRepairing, TargetIndex.A);
        repair.PlaySustainerOrSound(SoundDefOf.RepairMech_Touch);
        repair.AddEndCondition(() => Mech is Pawn mech && MechRepairUtility.CanRepair(mech)
            ? JobCondition.Ongoing
            : JobCondition.Succeeded);
        yield return repair;
    }

    private int TicksPerRepair() =>
        Mathf.Max(1, Mathf.RoundToInt(120f / Mathf.Max(0.001f, pawn.GetStatValue(StatDefOf.MechRepairSpeed))));

    private void RepairTick()
    {
        pawn.rotationTracker.FaceTarget(job.targetA);
        pawn.skills?.Learn(SkillDefOf.Crafting, 0.05f);
        if (--ticksToNextRepair > 0 || !MechRepairUtility.CanRepair(Mech)) return;

        Pawn mech = Mech;
        mech.needs.energy.CurLevel -= mech.GetStatValue(StatDefOf.MechEnergyLossPerHP);
        MechRepairUtility.RepairTick(mech);
        ticksToNextRepair = TicksPerRepair();
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref ticksToNextRepair, "ticksToNextRepair");
    }
}
