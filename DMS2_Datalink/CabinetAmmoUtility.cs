using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

internal static class CabinetAmmoUtility
{
    // Use the same reservation limit as the vanilla TakeCountToInventory driver.
    internal const int StackClaimants = 10;

    // Each value is the maximum useful pickup of that ONE type. Alternatives
    // satisfy the same request, so always recalculate after picking up a stack.
    private static Dictionary<ThingDef, int> Demand(Pawn mech)
    {
        var result = new Dictionary<ThingDef, int>();
        if (mech?.inventory == null || !CeAmmoAdapter.Available) return result;
        foreach (var (allowed, count) in AmmoReservePlanner.Shortfalls(
            CeAmmoAdapter.ReserveRequests(mech), CeAmmoAdapter.Carried(mech)))
            foreach (ThingDef def in allowed)
                if (CeAmmoAdapter.IsAmmo(def)) result[def] = result.GetValueOrDefault(def) + count;
        return result;
    }

    internal static bool NeedsAmmo(Pawn mech)
    {
        try { return Demand(mech).Count != 0; }
        catch (Exception e) { ReportError(mech, e); return false; }
    }

    internal static ThingCount FindPickup(Pawn actor, Pawn mech)
    {
        if (!actor.Spawned || mech?.inventory == null || !CeAmmoAdapter.Available) return default;
        try
        {
            var demand = Demand(mech);
            if (demand.Count == 0) return default;
            Map map = actor.Map;
            int Count(Thing stack)
            {
                int free = map.reservationManager.CanReserveStack(actor, stack, StackClaimants);
                if (free <= 0 || !mech.inventory.innerContainer.CanAcceptAnyOf(stack)) return 0;
                int capacity = CeAmmoAdapter.Fits(mech, stack);
                if (actor != mech) capacity = Math.Min(capacity, actor.carryTracker.MaxStackSpaceEver(stack.def));
                return Math.Min(demand[stack.def], Math.Min(free, capacity));
            }

            Thing source = GenClosest.ClosestThing_Global_Reachable(actor.Position, map,
                demand.Keys.SelectMany(def => map.listerThings.ThingsOfDef(def)),
                PathEndMode.ClosestTouch, TraverseParms.For(actor, Danger.Some),
                validator: stack => !stack.IsForbidden(actor) && !stack.Position.Fogged(map) &&
                    !stack.IsBurning() && Count(stack) > 0);
            return source == null ? default : new ThingCount(source, Count(source));
        }
        catch (Exception e)
        {
            // A third-party weapon must never prevent a mech from docking.
            ReportError(mech, e);
            return default;
        }
    }

    internal static void Deliver(Pawn mech, Thing carried)
    {
        if (carried?.holdingOwner == null || mech?.inventory == null) return;
        try
        {
            // The terminal or another job may have supplied some rounds in transit.
            int wanted = Demand(mech).GetValueOrDefault(carried.def);
            if (wanted <= 0) return;
            int count = Math.Min(wanted, Math.Min(carried.stackCount, CeAmmoAdapter.Fits(mech, carried)));
            if (count <= 0) return;
            carried.holdingOwner.TryTransferToContainer(carried, mech.inventory.innerContainer, count);
            CeAmmoAdapter.RefreshInventory(mech);
        }
        catch (Exception e) { ReportError(mech, e); }
    }

    private static void ReportError(Pawn mech, Exception error) =>
        Log.ErrorOnce("[DMS2] 无法检查或补充机兵弹药：" + error, mech.thingIDNumber ^ 0xA17E);
}

// CE's periodic ammo job searches pawn.Map. A docked pawn has no map
// and receives ammo through its cabinet until deployed.
[HarmonyPatch]
internal static class Patch_DockedMechAmmoJob
{
    private static readonly MethodInfo target = AccessTools.TypeByName("CombatExtended.CompMechAmmo")?
        .GetMethod("TryMakeAmmoJob", new[] { typeof(bool) });

    private static bool Prepare() => target != null;
    private static MethodBase TargetMethod() => target;
    private static bool Prefix(ThingComp __instance) =>
        __instance.parent?.ParentHolder is not Building_MechMaintenanceCabinet;
}
