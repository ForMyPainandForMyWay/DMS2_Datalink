using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;


// 机械师在原版通讯台上接入数据链网络的工作(AI)
public class JobDriver_UseCommsConsoleDataLink : JobDriver
{
    private Toil operate;

    // The walking toil already has the console as target A. Only the second
    // toil, including one reconstructed on load, can actually send commands.
    internal bool IsOperating(Thing console) =>
        !ended && operate != null && HaveCurToil && CurToil == operate &&
        job.targetA.Thing == console && pawn.Spawned && pawn.Map == console.Map &&
        !pawn.DeadOrDowned && !pawn.InMentalState && pawn.Position == console.InteractionCell;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOn(() =>
        {
            CompPowerTrader power = job.targetA.Thing.TryGetComp<CompPowerTrader>();
            return power == null || !power.PowerOn;
        });

        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell);

        operate = Toils_General.Wait(60000);
        // 操作期间始终朝向通讯台
        operate.tickAction = () => pawn.rotationTracker.FaceTarget(job.targetA);
        operate.defaultCompleteMode = ToilCompleteMode.Never;
        yield return operate;
    }
}
