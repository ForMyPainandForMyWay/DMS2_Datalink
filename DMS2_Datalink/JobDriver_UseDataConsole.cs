using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;


// 数据控制台的接入数据链路网络的工作(AI)
public class JobDriver_UseDataConsole : JobDriver
{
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

        Toil work = Toils_General.Wait(60000);
        work.defaultCompleteMode = ToilCompleteMode.Never;
        yield return work;
    }
}