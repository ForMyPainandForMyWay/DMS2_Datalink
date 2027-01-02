using Fortified;
using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS2_Datalink;


[StaticConstructorOnStartup]
public static class DataLinkMod
{
    public const string HarmonyId = "dongyu.dms2.readiness";

    static DataLinkMod()
    {
        new Harmony(HarmonyId).PatchAll(typeof(DataLinkMod).Assembly);
        // Static startup occurs after the first implied-def pass. Also register
        // here so existing retrofit targets receive their components on this startup.
        Patch_RegisterRetrofitTargets.Postfix();
        ITab_LinkDetails.Register();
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
        if (__result) return;
        if (mech == null || !mech.Spawned || !mech.IsColonyMech || !mech.Drafted) return;
        Pawn overseer = mech.GetOverseer();
        if (overseer == null) return;
        Map map = mech.Map;
        if (!target.IsValid || !target.Cell.InBounds(map)) return;

        if (DataLinkNetManager.CommandSourceThing(overseer) is Pawn commander &&
            CompMaintenanceCabinetDataLink.InDockedDirectRange(commander, map, target.Cell))
        {
            __result = true;
            return;
        }
        if (skipDataLinkExtension) return;
        if (!DataLinkNetManager.HasNetworkAdapter(mech)) return;

        Map sourceMap = DataLinkNetManager.CommandSourceMap(overseer);
        var relay = Find.World?.GetComponent<OrbitalRelayWorld>();
        if (relay != null && relay.GetUsableLink(mech, overseer, sourceMap, target.Cell, out _, out _, out _) != null)
        {
            __result = true;
            return;
        }
        if (sourceMap != mech.Map) return;
        var manager = mech.Map.GetComponent<DataLinkNetManager>();
        if (manager == null) return;

        __result = manager.HasSigCoverage(overseer, mech.Position, target.Cell);
    }
}

// Despawned mechs leave SpawnedColonyMechs immediately. In a container or
// caravan their health ticks may pause, so a timed expiry alone is insufficient.
[HarmonyPatch(typeof(Pawn), nameof(Pawn.DeSpawn))]
internal static class Patch_ClearWirelessLatencyOnDespawn
{
    private static void Postfix(Pawn __instance)
    {
        if (!__instance.Spawned && __instance.def?.race?.IsMechanoid == true)
            DataLinkNetManager.ClearLatency(__instance);
    }
}

// The game uses the same acceptance check for both sides of the draft toggle.
// Releasing a mech must still be possible after its commander goes offline.
[HarmonyPatch(typeof(MechanitorUtility), nameof(MechanitorUtility.CanDraftMech))]
internal static class Patch_AllowUndraftWithoutSignal
{
    internal static void Postfix(Pawn mech, ref AcceptanceReport __result)
    {
        if (!__result.Accepted && mech is { Spawned: true, Drafted: true, IsColonyMech: true })
            __result = AcceptanceReport.WasAccepted;
    }
}

[HarmonyPatch(typeof(Pawn_DraftController), nameof(Pawn_DraftController.ShowDraftGizmo), MethodType.Getter)]
internal static class Patch_ShowUndraftWithoutGroup
{
    internal static void Postfix(Pawn_DraftController __instance, ref bool __result)
    {
        if (!__result && __instance.pawn is { Spawned: true, Drafted: true, IsColonyMech: true })
            __result = true;
    }
}

// 指挥机兵驻屯在维护柜内时，Fortified 的监管者仍在，但原本的
// CanControlMechs 会因 dummy pawn 不在场而拒绝征召/编组。安装了
// 数据链组件并接入网络后，允许通过数据链继续指挥其下属。
[HarmonyPatch(typeof(Pawn_MechanitorTracker), nameof(Pawn_MechanitorTracker.CanControlMechs), MethodType.Getter)]
public static class Patch_CanControlMechs_DockedCommand
{
    [HarmonyPostfix]
    public static void Postfix(Pawn_MechanitorTracker __instance, ref AcceptanceReport __result)
    {
        if (__result.Accepted) return;
        Pawn dummy = __instance?.Pawn;
        if (dummy?.GetOverseerThing() is not Pawn commander) return;
        if (CompMaintenanceCabinetDataLink.IsDockedCommandActive(commander))
            __result = AcceptanceReport.WasAccepted;
    }
}
