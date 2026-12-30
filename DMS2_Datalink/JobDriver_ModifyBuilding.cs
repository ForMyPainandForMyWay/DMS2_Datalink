using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

public sealed class WorkGiver_ModifyBuilding : WorkGiver_Scanner
{
    public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.BuildingArtificial);
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override bool HasJobOnThing(Pawn pawn, Thing thing, bool forced = false)
    {
        CompBuildingModifications comp = thing.TryGetComp<CompBuildingModifications>();
        if (comp == null || thing.Faction != pawn.Faction || thing.IsForbidden(pawn) || thing.IsBurning() ||
            !pawn.CanReserveAndReach(thing, PathEndMode.Touch, Danger.Some)) return false;
        return TryFindPending(pawn, comp, out _, out _);
    }

    internal static bool TryFindPending(Pawn pawn, CompBuildingModifications comp,
        out BuildingModificationDef modification, out Thing item)
    {
        modification = null;
        item = null;
        foreach (BuildingModificationDef def in comp.Available)
        {
            if (comp.Installed(def) == comp.Desired(def) ||
                (pawn.skills?.GetSkill(SkillDefOf.Construction).Level ?? pawn.RaceProps.mechFixedSkillLevel) < def.constructionSkill)
                continue;
            if (!comp.Desired(def))
            {
                modification = def;
                return true;
            }
            if (!comp.CanInstall(def)) continue;
            Thing found = FindItem(pawn, def);
            if (found == null) continue;
            modification = def;
            item = found;
            return true;
        }
        return false;
    }

    internal static Thing FindItem(Pawn pawn, BuildingModificationDef modification) =>
        GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, ThingRequest.ForDef(modification.installationItem),
            PathEndMode.ClosestTouch, TraverseParms.For(pawn), 9999f,
            thing => !thing.IsForbidden(pawn) && pawn.CanReserve(thing));

    public override Job JobOnThing(Pawn pawn, Thing thing, bool forced = false)
    {
        CompBuildingModifications comp = thing.TryGetComp<CompBuildingModifications>();
        if (comp == null || thing.Faction != pawn.Faction || thing.IsForbidden(pawn) || thing.IsBurning() ||
            !pawn.CanReserveAndReach(thing, PathEndMode.Touch, Danger.Some) ||
            !TryFindPending(pawn, comp, out _, out Thing item)) return null;
        Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("DMS2_ModifyBuilding"), thing, item);
        job.count = 1;
        return job;
    }
}

public sealed class JobDriver_ModifyBuilding : JobDriver
{
    private BuildingModificationDef modification;
    private bool installing;
    private float workDone;
    private CompBuildingModifications Comp => job.targetA.Thing?.TryGetComp<CompBuildingModifications>();

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        CompBuildingModifications comp = Comp;
        if (comp == null) return false;
        installing = job.targetB.Thing != null;
        modification = installing ? comp.PendingInstallFor(job.targetB.Thing) : comp.PendingUninstall();
        if (modification == null) return false;
        return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed) &&
            (!installing || pawn.Reserve(job.targetB, job, 1, 1, null, errorOnFailed));
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() => modification == null || Comp == null || (installing && !Comp.CanInstall(modification)) ||
            Comp.Desired(modification) != installing ||
            Comp.Installed(modification) == installing || job.targetA.Thing.Faction != pawn.Faction);
        AddFinishAction(condition =>
        {
            if (installing && pawn.carryTracker.CarriedThing?.def == modification?.installationItem)
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
        });
        if (installing)
        {
            this.FailOnDestroyedNullOrForbidden(TargetIndex.B);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.ClosestTouch);
            yield return Toils_Haul.StartCarryThing(TargetIndex.B);
        }
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        Toil work = ToilMaker.MakeToil();
        work.defaultCompleteMode = ToilCompleteMode.Never;
        work.tickAction = () =>
        {
            pawn.rotationTracker.FaceTarget(job.targetA);
            workDone += pawn.GetStatValue(StatDefOf.ConstructionSpeed);
            pawn.skills?.Learn(SkillDefOf.Construction, 0.1f);
            if (workDone >= (installing ? modification.workToInstall : modification.workToUninstall)) ReadyForNextToil();
        };
        work.WithProgressBar(TargetIndex.A, () => workDone /
            (installing ? modification.workToInstall : modification.workToUninstall));
        work.WithEffect(() => job.targetA.Thing?.Stuff?.stuffProps?.constructEffect ??
            job.targetA.Thing?.def.constructEffect ?? EffecterDefOf.ConstructMetal, TargetIndex.A);
        yield return work;
        Toil finish = ToilMaker.MakeToil();
        finish.defaultCompleteMode = ToilCompleteMode.Instant;
        finish.initAction = () =>
        {
            if (installing)
            {
                Thing item = pawn.carryTracker.CarriedThing;
                if (item?.def != modification.installationItem || !Comp.CanInstall(modification))
                { EndJobWith(JobCondition.Incompletable); return; }
                item.SplitOff(1).Destroy();
            }
            else
            {
                Thing item = ThingMaker.MakeThing(modification.installationItem);
                if (!GenPlace.TryPlaceThing(item, job.targetA.Cell, pawn.Map, ThingPlaceMode.Near))
                { item.Destroy(); EndJobWith(JobCondition.Incompletable); return; }
            }
            Comp.FinishModification(modification, installing);
        };
        yield return finish;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Defs.Look(ref modification, "buildingModification");
        Scribe_Values.Look(ref installing, "installingModification");
        Scribe_Values.Look(ref workDone, "modificationWorkDone");
    }
}
