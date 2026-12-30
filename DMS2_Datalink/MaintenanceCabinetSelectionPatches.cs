using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

// Vanilla uses the shared holder's center for every contained pawn's bracket.
[HarmonyPatch(typeof(Thing), nameof(Thing.DrawPosHeld), MethodType.Getter)]
internal static class Patch_CabinetRowDrawPosHeld
{
    public static void Postfix(Thing __instance, ref Vector3? __result)
    {
        if (__result is not Vector3 center || __instance is not Pawn pawn ||
            pawn.ParentHolder is not Building_MaintenanceCabinetRow { Spawned: true } row) return;

        int index = row.BayOf(pawn);
        if (index >= 0) __result = row.BayDrawCenter(index, center);
    }
}

[HarmonyPatch(typeof(GenUI), nameof(GenUI.ThingsUnderMouse))]
internal static class Patch_CabinetRowSelection
{
    public static void Postfix(Vector3 clickPos, TargetingParameters clickParams, List<Thing> __result)
    {
        if (!clickParams.mustBeSelectable) return;
        for (int i = 0; i < __result.Count; i++)
        {
            if (__result[i] is not Building_MaintenanceCabinetRow row) continue;

            // Keep vanilla's eligibility checks and let a repeat click select the cabinet.
            Pawn hit = row.OccupantUnderMouse(clickPos);
            bool selectable = hit != null && __result.Contains(hit);
            __result.RemoveAll(t => t is Pawn && t.ParentHolder == row);
            if (selectable) __result.Insert(__result.IndexOf(row), hit);
            return;
        }
    }
}
