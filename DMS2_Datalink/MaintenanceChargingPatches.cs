using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

[HarmonyPatch(typeof(RestUtility), nameof(RestUtility.IsCharging))]
public static class Patch_MaintenanceChargingState
{
    public static void Postfix(Pawn p, ref bool __result)
    {
        if (p?.ParentHolder is Building_MechMaintenanceCabinet { Operational: true } cabinet && cabinet.Occupant == p)
            __result = true;
    }
}

// Match a vanilla charger: powered charging suppresses ordinary energy drain.
// An unpowered cabinet does not suspend the pawn or its energy need.
[HarmonyPatch(typeof(Need_MechEnergy), "get_FallPerDay")]
public static class Patch_MaintenanceChargingEnergyDrain
{
    public static void Postfix(Pawn ___pawn, ref float __result)
    {
        if (___pawn?.ParentHolder is Building_MechMaintenanceCabinet { Operational: true })
            __result = 0f;
    }
}

[HarmonyPatch(typeof(Need_MechEnergy), "get_GUIChangeArrow")]
public static class Patch_MaintenanceChargingArrow
{
    public static void Postfix(Need_MechEnergy __instance, Pawn ___pawn, ref int __result)
    {
        if (___pawn?.ParentHolder is Building_MechMaintenanceCabinet { Operational: true })
            __result = __instance.CurLevel < __instance.MaxLevel ? 1 : 0;
    }
}
