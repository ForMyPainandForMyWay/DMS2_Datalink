using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

public class Building_DataLinkConsole : Building_CommsConsole
{
    public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
    {
        // 保留原版通讯台的所有右键选项
        foreach (FloatMenuOption option in base.GetFloatMenuOptions(selPawn))
            yield return option;
        if (!MechanitorUtility.IsMechanitor(selPawn)) yield break;
        // 为机械师追加操作数据链控制
        CompPowerTrader power = this.GetComp<CompPowerTrader>();
        if (power == null || !power.PowerOn)
        {
            yield return new FloatMenuOption("控制台未通电", null);
            yield break;
        }
        if (!selPawn.CanReach(this, PathEndMode.InteractionCell, Danger.Deadly))
        {
            yield return new FloatMenuOption("无法到达数据链控制台", null);
            yield break;
        }
        yield return new FloatMenuOption("接入数据链网络", () =>
        {
            Job job = JobMaker.MakeJob(DataLinkDefOf.DMS2_UseDataConsole, this);
            selPawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        });
    }
}