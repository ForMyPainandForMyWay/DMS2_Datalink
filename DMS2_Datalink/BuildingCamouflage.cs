using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

// One mapping per camouflage-capable building. Keeping the target and texture
// path together makes the six frequency-specific disguises data-driven and
// prevents the single shared retrofit item from being offered on other power
// consumers (maintenance cabinets, chargers, turrets, etc.).
public sealed class BuildingCamouflageDef : Def
{
    public ThingDef building;
    public string texPath;

    public static BuildingCamouflageDef For(ThingDef building)
    {
        if (building == null) return null;
        BuildingCamouflageDef result = null;
        List<BuildingCamouflageDef> all = DefDatabase<BuildingCamouflageDef>.AllDefsListForReading;
        for (int i = 0; i < all.Count; i++)
        {
            BuildingCamouflageDef def = all[i];
            if (def == null || def.building != building || def.texPath.NullOrEmpty()) continue;
            if (result != null && result != def)
            {
                Log.ErrorOnce($"[DMS2] Multiple camouflage mappings target {building.defName}; camouflage is disabled for that building.", building.shortHash ^ 0x43414D4F);
                return null;
            }
            result = def;
        }
        return result;
    }

    public override IEnumerable<string> ConfigErrors()
    {
        foreach (string error in base.ConfigErrors()) yield return error;
        if (building == null) yield return "building is required";
        if (texPath.NullOrEmpty()) yield return "texPath is required";
        if (building != null && building.graphicData == null)
            yield return $"building {building.defName} has no graphicData to derive camouflage draw settings from";
    }
}

public static class BuildingCamouflageUtility
{
    public static bool IsCamouflaged(Thing thing) =>
        thing?.TryGetComp<CompBuildingModifications>()?.IsCamouflaged == true;

    // Build a per-instance GraphicData copy. Never edit def.graphicData.texPath:
    // that would disguise every building of the same kind, including ones
    // without an installed module. The copy inherits drawSize, offsets, shader
    // and colours from the ordinary building.
    public static Graphic CreateGraphic(Thing parent, BuildingCamouflageDef mapping)
    {
        GraphicData original = parent?.def?.graphicData;
        if (original == null || original.graphicClass == null || mapping == null || mapping.texPath.NullOrEmpty())
            return null;
        GraphicData camouflageData = new GraphicData();
        camouflageData.CopyFrom(original);
        camouflageData.texPath = mapping.texPath;
        camouflageData.shaderParameters = original.shaderParameters;
        return camouflageData.GraphicColoredFor(parent);
    }

    internal static void NotifyChanged(CompBuildingModifications modifications, bool installed)
    {
        if (modifications?.parent is not Building building) return;
        Map map = building.Map;
        if (map == null) return;
        // These buildings are printed into the map mesh, and their tall / wide
        // silhouettes can cross section borders. Rebuild the things layer for
        // the whole map rather than dirtying only the 1x1 or 2x2 footprint.
        if (building.def.drawerType != DrawerType.RealtimeOnly)
            map.mapDrawer?.WholeMapChanged(MapMeshFlagDefOf.Things);
        if (installed) StopHostileTargeting(building);
    }

    // Vanilla raids remember a trash or breach target in both the pawn's job
    // and its mind state / breaching lord data. Predicate patches prevent new
    // acquisition; this also drops an attack that was already in progress.
    internal static void StopHostileTargeting(Building building)
    {
        Map map = building?.Map;
        IReadOnlyList<Pawn> pawns = map?.mapPawns?.AllPawnsSpawned;
        if (pawns == null) return;
        for (int i = 0; i < pawns.Count; i++)
        {
            Pawn pawn = pawns[i];
            if (pawn == null || !pawn.HostileTo(building)) continue;
            Pawn_MindState mind = pawn.mindState;
            if (mind != null)
            {
                if (mind.enemyTarget == building) mind.enemyTarget = null;
                if (mind.breachingTarget?.target == building) mind.breachingTarget = null;
            }
            if (JobTargets(pawn.jobs?.curJob, building))
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false);
        }
    }

    internal static bool JobTargets(Job job, Thing target)
    {
        if (job == null || target == null) return false;
        return job.targetA.Thing == target || job.targetB.Thing == target || job.targetC.Thing == target;
    }
}

[HarmonyPatch(typeof(Thing), nameof(Thing.Graphic), MethodType.Getter)]
public static class Patch_CamouflageGraphic
{
    public static bool Prefix(Thing __instance, ref Graphic __result)
    {
        if (__instance is not Building) return true;
        Graphic graphic = __instance.TryGetComp<CompBuildingModifications>()?.CamouflageGraphic;
        if (graphic == null) return true;
        __result = graphic;
        return false;
    }
}

// Vanilla's raid / sapper / breacher target acquisition funnels through
// TrashUtility. Patch both overloads because callers use both forms.
[HarmonyPatch(typeof(TrashUtility), nameof(TrashUtility.ShouldTrashBuilding), new[] { typeof(Building) })]
public static class Patch_CamouflageNoTrash_Building
{
    public static void Postfix(Building b, ref bool __result)
    {
        if (BuildingCamouflageUtility.IsCamouflaged(b)) __result = false;
    }
}

[HarmonyPatch(typeof(TrashUtility), nameof(TrashUtility.ShouldTrashBuilding), new[] { typeof(Pawn), typeof(Building), typeof(bool) })]
public static class Patch_CamouflageNoTrash_Pawn
{
    public static void Postfix(Building b, ref bool __result)
    {
        if (BuildingCamouflageUtility.IsCamouflaged(b)) __result = false;
    }
}

// Covers a lord's direct "trash this duty focus" path, which calls TrashJob
// without asking ShouldTrashBuilding first.
[HarmonyPatch(typeof(TrashUtility), nameof(TrashUtility.TrashJob))]
public static class Patch_CamouflageNoTrash_Job
{
    public static bool Prefix(Thing t, ref Job __result)
    {
        if (!BuildingCamouflageUtility.IsCamouflaged(t)) return true;
        __result = null;
        return false;
    }
}

// Normal camouflage targets are plain Buildings and are not IAttackTargets in
// vanilla. These defensive patches also cover hybrid/custom hostile AI that
// routes an eligible target through AttackTargetFinder.
[HarmonyPatch(typeof(AttackTargetFinder), nameof(AttackTargetFinder.BestAttackTarget))]
public static class Patch_CamouflageNotAttackTarget
{
    public static void Postfix(ref IAttackTarget __result)
    {
        if (BuildingCamouflageUtility.IsCamouflaged(__result?.Thing)) __result = null;
    }
}

[HarmonyPatch(typeof(AttackTargetFinder), nameof(AttackTargetFinder.IsAutoTargetable))]
public static class Patch_CamouflageNotAutoTargetable
{
    public static void Postfix(IAttackTarget target, ref bool __result)
    {
        if (__result && BuildingCamouflageUtility.IsCamouflaged(target?.Thing)) __result = false;
    }
}

// Breaching lords cache a selected building outside any individual pawn's job.
// Drop a now-camouflaged cached target and let the normal selector choose a
// different valid wall/door on its next pass.
[HarmonyPatch(typeof(LordToil_AssaultColonyBreaching), nameof(LordToil_AssaultColonyBreaching.UpdateCurrentBreachTarget))]
public static class Patch_CamouflageBreachTarget
{
    public static void Postfix(LordToil_AssaultColonyBreaching __instance)
    {
        LordToilData_AssaultColonyBreaching data = __instance?.Data;
        if (data == null || !BuildingCamouflageUtility.IsCamouflaged(data.currentTarget)) return;
        data.currentTarget = null;
        data.soloAttacker = null;
    }
}
