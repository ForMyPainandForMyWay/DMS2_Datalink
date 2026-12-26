using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

public static class BuildingPowerMath
{
    // Keep the host's own output intact. Retrofit consumption is added first,
    // energy saving halves the whole draw, and solar generation is added last.
    public static float AdjustedPowerOutput(float powerOutput, float extraConsumption,
        bool energySaving, float solarOutput)
    {
        float consumption = (powerOutput < 0f ? -powerOutput : 0f) +
                            (extraConsumption > 0f ? extraConsumption : 0f);
        if (energySaving) consumption *= 0.5f;
        float generation = (powerOutput > 0f ? powerOutput : 0f) +
                           (solarOutput > 0f ? solarOutput : 0f);
        return generation - consumption;
    }

    // Same scaling as the vanilla solar panel: only unroofed cells produce,
    // and sky glow scales their clear-sky maximum.
    public static float SolarOutput(float wattsPerCell, int area, float skyGlow, int unroofedCells)
    {
        if (wattsPerCell <= 0f || area <= 0 || unroofedCells <= 0) return 0f;
        float glow = skyGlow < 0f ? 0f : skyGlow > 1f ? 1f : skyGlow;
        float openCells = Math.Min(unroofedCells, area);
        return wattsPerCell * glow * openCells;
    }

    // Matches the vanilla mech charger's waste rate: one full 0-100% charge
    // produces the mech's WastepacksPerRecharge stat, prorated by energy added.
    public static float ChargeWaste(float energyAdded, float maxEnergy, float wastepacksPerRecharge)
    {
        if (energyAdded <= 0f || maxEnergy <= 0f || wastepacksPerRecharge <= 0f) return 0f;
        return energyAdded / maxEnergy * wastepacksPerRecharge;
    }
}

[HarmonyPatch(typeof(Building_MechCharger), "WasteProducedPerTick", MethodType.Getter)]
public static class Patch_EcoMechChargerWasteRate
{
    public static void Postfix(Building_MechCharger __instance, ref float __result)
    {
        if (__instance?.TryGetComp<CompBuildingModifications>()?.HasEcoModule == true) __result = 0f;
    }
}

[HarmonyPatch(typeof(Building_MechCharger), nameof(Building_MechCharger.GenerateWastePack))]
public static class Patch_EcoMechChargerWastePack
{
    public static bool Prefix(Building_MechCharger __instance) =>
        __instance?.TryGetComp<CompBuildingModifications>()?.HasEcoModule != true;
}
