using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

// A recharger holds a batch of wastepacks ready for hauling while the next
// batch accumulates. All bays of a cabinet share these two limits.
public sealed class CompCabinetWasteContainer : CompThingContainer
{
    private double pendingWaste;
    internal bool IsFullOfWaste => pendingWaste >= Props.stackLimit && !Empty;

    internal void Accumulate(float amount)
    {
        if (amount <= 0f) return;
        pendingWaste += amount;
        // Match the charger's float threshold and cap each cycle. Otherwise
        // a rounding remainder can become an extra pack on deconstruction.
        if ((float)pendingWaste < Props.stackLimit) return;
        pendingWaste = Props.stackLimit;
        if (Empty) PackBatch();
    }

    public override void CompTick()
    {
        base.CompTick();
        // The previous batch may have been removed while the cabinet was idle.
        if (pendingWaste >= Props.stackLimit && Empty) PackBatch();
    }

    private void PackBatch()
    {
        parent.GetComp<CompWasteProducer>().ProduceWaste(Props.stackLimit);
        pendingWaste -= TotalStackCount;
        EffecterDefOf.MechChargerWasteProduced.Spawn(parent.Position, parent.Map).Cleanup();
    }

    public override string CompInspectStringExtra()
    {
        string level = Mathf.Clamp01((float)pendingWaste / Props.stackLimit).ToStringPercent();
        if (!Empty) level += " · " + LabelCapWithTotalCount;
        if (IsFullOfWaste) level += " · " + "WasteContainerFull".Translate();
        return "DMS2_MaintenanceStatusLine".Translate("WasteLevel".Translate(), level);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        // Comps share the building's save node. Preserve the previous fractional
        // progress and create the separate waste holder for pre-container saves.
        Scribe_Values.Look(ref pendingWaste, "chargeWasteProduced");
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            innerContainer ??= new ThingOwner<Thing>(this);
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        if (parent.BeingTransportedOnGravship || mode == DestroyMode.WillReplace) return;
        if (pendingWaste > 0)
        {
            parent.GetComp<CompWasteProducer>().ProduceWaste(Mathf.CeilToInt((float)pendingWaste));
            pendingWaste = 0;
        }
        base.PostDeSpawn(map, mode);
    }
}

// CompWasteProducer and JobDriver_EmptyThingContainer both use this accessor.
// Its vanilla first choice would be the building's pawn holder, which the
// emptying job would then drop in its entirety. Keep pawn selection separate.
[HarmonyPatch(typeof(ThingOwnerUtility), nameof(ThingOwnerUtility.TryGetInnerInteractableThingOwner))]
internal static class Patch_CabinetWasteOwner
{
    private static bool Prefix(Thing thing, ref ThingOwner __result)
    {
        if (thing is not Building_MechMaintenanceCabinet cabinet) return true;
        __result = cabinet.WasteContainer?.innerContainer;
        return false;
    }
}

[HarmonyPatch(typeof(Alert_MechChargerFull), "GetTargets")]
internal static class Patch_CabinetWasteAlert
{
    private static void Postfix(List<GlobalTargetInfo> ___targets)
    {
        foreach (Map map in Find.Maps)
        foreach (Building_MechMaintenanceCabinet cabinet in Building_MechMaintenanceCabinet.OnMap(map))
            if (cabinet.Faction == Faction.OfPlayer && cabinet.WasteContainer?.IsFullOfWaste == true)
                ___targets.Add(cabinet);
    }
}
