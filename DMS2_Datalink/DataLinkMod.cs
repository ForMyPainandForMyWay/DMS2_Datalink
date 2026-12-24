using Fortified;
using HarmonyLib;
using Verse;

namespace DMS2_Datalink;


[StaticConstructorOnStartup]
public static class DataLinkMod
{
    public const string HarmonyId = "dongyu.dms2.datalink";

    static DataLinkMod()
    {
        new Harmony(HarmonyId).PatchAll(typeof(DataLinkMod).Assembly);
    }
}


[HarmonyPatch(typeof(MechanitorUtility), nameof(MechanitorUtility.InMechanitorCommandRange))]
public static class Patch_InMechanitorCommandRange
{
    // 供 RebuildLinks() 判断机兵是否仍在原版直接指挥范围内时跳过本补丁，避免把“当前位置在 AP 覆盖内”误当成“已受指挥”。
    [System.ThreadStatic]
    internal static bool skipDataLinkExtension;

    [HarmonyPostfix]
    public static void Postfix(Pawn mech, LocalTargetInfo target, ref bool __result)
    {
        if (skipDataLinkExtension) return;
        if (__result) return;
        if (mech == null || !mech.Spawned || !mech.IsColonyMech || !mech.Drafted) return;
        Pawn overseer = mech.GetOverseer();
        if (overseer == null) return;
        if (!target.IsValid || !target.Cell.InBounds(mech.Map)) return;
        Thing overseerThing = overseer.GetOverseerThing();
        Map sourceMap = (overseerThing ?? overseer).MapHeld;
        var relay = Find.World.GetComponent<OrbitalRelayWorld>();
        if (relay != null && relay.HasOrbCoverage(mech, overseer, sourceMap, target.Cell))
        {
            __result = true;
            return;
        }
        if (sourceMap != mech.Map) return;
        var manager = mech.Map.GetComponent<DataLinkNetManager>();
        if (manager == null) return;

        __result = target.HasThing
            ? manager.HasSigCoverage(mech, target.Cell)
            : DataLinkNetManager.HasNetworkAdapter(mech) && manager.TargetInCoverage(overseer, target.Cell);
    }
}
