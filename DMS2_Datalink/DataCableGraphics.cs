using HarmonyLib;
using Verse;

namespace DMS2_Datalink;

// Vanilla cuts linked atlas edges where a gravship foundation meets ordinary
// ground. Our network already links these cells. Only join actual data cables,
// never another mod's Custom1 texture, a blueprint, or an adjacent AP.
[HarmonyPatch(typeof(Graphic_Linked), nameof(Graphic_Linked.ShouldLinkWith))]
internal static class Patch_DataCableGraphic
{
    private static void Postfix(IntVec3 c, Thing parent, ref bool __result)
    {
        if (parent?.def?.defName != "DMS2_DataLink_DataCable" || !parent.Spawned || !c.InBounds(parent.Map)) return;
        __result = false;
        foreach (Thing other in c.GetThingList(parent.Map))
            if (other.def == parent.def || other.def.defName == "DMS2_DataLink_HiddenDataCable")
            {
                __result = true;
                break;
            }
    }
}
