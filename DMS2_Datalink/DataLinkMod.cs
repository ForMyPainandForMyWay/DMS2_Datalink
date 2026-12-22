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
    [HarmonyPostfix]
    public static void Postfix(Pawn mech, LocalTargetInfo target, ref bool __result)
    {
        if (__result) return;
        if (mech == null || !mech.Spawned || !mech.IsColonyMech || !mech.Drafted) return;
        Pawn overseer = mech.GetOverseer();
        if (overseer == null || mech.Map != overseer.Map) return;
        if (!target.IsValid || !target.Cell.InBounds(mech.Map)) return;
        
        DataLinkNetManager manager = mech.Map.GetComponent<DataLinkNetManager>();
        if (manager != null && manager.HasSigCoverage(mech, target.Cell)) __result = true;
    }
}