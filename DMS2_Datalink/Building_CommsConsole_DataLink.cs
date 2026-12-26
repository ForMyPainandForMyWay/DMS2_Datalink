using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

// 原版通讯台在无法进行常规通讯时只返回一条失败提示就结束枚举。
// 数据链接入与原版通讯相互独立，因此这里在原版选项之后追加接入选项。
[HarmonyPatch(typeof(Building_CommsConsole), nameof(Building_CommsConsole.GetFloatMenuOptions))]
internal static class Patch_CommsConsoleDataLinkFloatMenu
{
    private static bool callingOriginal;

    [HarmonyPrefix]
    private static bool Prefix(Building_CommsConsole __instance, Pawn myPawn, ref IEnumerable<FloatMenuOption> __result)
    {
        if (callingOriginal) return true;
        CompDataTrader node = __instance.GetComp<CompDataTrader>();
        if (node == null || node.Kind != DataLinkNodeKind.Console) return true;

        IEnumerable<FloatMenuOption> vanillaOptions;
        callingOriginal = true;
        try
        {
            vanillaOptions = __instance.GetFloatMenuOptions(myPawn);
        }
        finally
        {
            callingOriginal = false;
        }

        __result = AppendDataLinkOptions(vanillaOptions, node, myPawn);
        return false;
    }

    private static IEnumerable<FloatMenuOption> AppendDataLinkOptions(
        IEnumerable<FloatMenuOption> vanillaOptions, CompDataTrader node, Pawn selPawn)
    {
        foreach (FloatMenuOption option in vanillaOptions)
            yield return option;
        foreach (FloatMenuOption option in node.GetCommsConsoleFloatMenuOptions(selPawn))
            yield return option;
    }
}
