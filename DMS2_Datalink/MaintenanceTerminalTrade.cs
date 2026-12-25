using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

[HarmonyPatch(typeof(Pawn_TraderTracker), nameof(Pawn_TraderTracker.ColonyThingsWillingToBuy))]
internal static class MaintenanceTerminalTrade
{
    private static IEnumerable<Building_MaintenanceTerminal> ReachableTerminals(Pawn trader, Pawn negotiator)
    {
        Map map = trader.Map;
        if (map == null || negotiator?.Map != map) yield break;

        foreach (Building building in map.listerBuildings.AllBuildingsColonistOfDef(MaintenanceDefOf.DMS2_MaintenanceTerminal))
        {
            if (building is Building_MaintenanceTerminal terminal && terminal.Spawned &&
                terminal.Faction == Faction.OfPlayer && !terminal.Position.Fogged(map) &&
                map.reachability.CanReach(trader.Position, terminal, PathEndMode.Touch, TraverseMode.PassDoors, Danger.Some))
                yield return terminal;
        }
    }

    private static void Postfix(Pawn ___pawn, Pawn playerNegotiator, ref IEnumerable<Thing> __result)
    {
        // Trade the real stacks. The vanilla sale splits them out of their
        // holder, while outgoing and incoming cargo stay in separate holds.
        var stock = ReachableTerminals(___pawn, playerNegotiator).SelectMany(terminal => terminal.StoredAmmo)
            .Where(thing => TradeUtility.PlayerSellableNow(thing, ___pawn));
        __result = __result.Concat(stock).Distinct();
    }

    [HarmonyPatch(typeof(TradeDeal), "InSellablePosition")]
    private static class CheckTerminalPosition
    {
        private static void Prefix(ref Thing t)
        {
            // This method checks location only. Keep the actual ammo stack in
            // the trade deal while letting vanilla validate its holder's cell.
            if (TradeSession.trader is Pawn trader && trader.Spawned &&
                t.ParentHolder is Building_MaintenanceTerminal terminal && terminal.Map == trader.Map &&
                terminal.Faction == Faction.OfPlayer)
                t = terminal;
        }
    }
}
