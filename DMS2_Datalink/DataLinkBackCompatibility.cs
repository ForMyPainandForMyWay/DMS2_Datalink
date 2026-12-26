using HarmonyLib;
using Verse;

namespace DMS2_Datalink;

// 数据链控制台已撤销，其功能并入原版通讯台。
// 读档时把旧存档中的控制台建筑、蓝图以及正在进行的接入工作重定向到新定义，
// 避免已有殖民地因为这次合并而丢失建筑或工作中断。
[HarmonyPatch(typeof(BackCompatibility), nameof(BackCompatibility.BackCompatibleDefName))]
internal static class Patch_LegacyDataLinkConsole
{
    private const string LegacyConsoleDefName = "DMS2_DataLink_Console";
    private const string LegacyUseJobDefName = "DMS2_UseDataConsole";

    [HarmonyPostfix]
    private static void Postfix(ref string __result)
    {
        if (__result == LegacyConsoleDefName)
            __result = "CommsConsole";
        else if (__result == LegacyUseJobDefName)
            __result = "DMS2_UseCommsConsoleDataLink";
    }
}
