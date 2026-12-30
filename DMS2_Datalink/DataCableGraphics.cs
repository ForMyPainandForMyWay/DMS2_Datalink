using HarmonyLib;
using Verse;

namespace DMS2_Datalink;

// Vanilla cuts linked atlas edges where a gravship foundation meets ordinary
// ground. Our networks already link these cells. Only join segments from
// the same network family, even when other mods share Custom1 or Custom2.
[HarmonyPatch(typeof(Graphic_Linked), nameof(Graphic_Linked.ShouldLinkWith))]
internal static class Patch_DataCableGraphic
{
    private static void Postfix(IntVec3 c, Thing parent, ref bool __result)
    {
        string hidden = parent?.def?.defName switch
        {
            "DMS2_DataLink_DataCable" => "DMS2_DataLink_HiddenDataCable",
            "DMS2_MaintenancePipe" => "DMS2_MaintenanceHiddenPipe",
            _ => null
        };
        if (hidden == null || !parent.Spawned || !c.InBounds(parent.Map)) return;
        __result = false;
        foreach (Thing other in c.GetThingList(parent.Map))
            if (other.def == parent.def || other.def.defName == hidden)
            {
                __result = true;
                break;
            }
    }
}
