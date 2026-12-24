using System.Collections.Generic;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

public sealed class RoyalTitlePermitWorker_FleetRelay : RoyalTitlePermitWorker
{
    public override IEnumerable<FloatMenuOption> GetRoyalAidOptions(Map map, Pawn pawn, Faction faction)
    {
        AcceptanceReport report = CanRequestRelay(map, pawn, faction, out _);
        if (!report.Accepted)
        {
            yield return new FloatMenuOption($"{def.LabelCap}（{report.Reason}）", null);
            yield break;
        }

        yield return new FloatMenuOption(def.LabelCap, () => ChooseDestination(map, pawn, faction),
            faction.def.FactionIcon, faction.Color);
    }

    private AcceptanceReport CanRequestRelay(Map sourceMap, Pawn pawn, Faction faction, out FactionPermit permit)
    {
        permit = pawn.royalty?.GetPermit(def, faction);
        if (permit == null)
            return "需要轨道中继设施许可";

        if (!pawn.Spawned || pawn.Map != sourceMap || !sourceMap.IsPlayerHome ||
            !sourceMap.Tile.Valid || sourceMap.IsPocketMap)
            return "需要在殖民地地图上请求中继";

        if (AidDisabled_NewTemp(sourceMap, pawn, faction, out string reason, temperatureMatters: false))
            return reason;

        int now = Find.TickManager.TicksGame;
        int remaining = permit.LastUsedTick + def.CooldownTicks - now;
        if (permit.LastUsedTick >= 0 && remaining > 0)
            return $"冷却中，剩余 {remaining.ToStringTicksToPeriod()}";

        var manager = sourceMap.GetComponent<DataLinkNetManager>();
        if (manager == null || !manager.GetAllNets.Exists(net => net.HasPoweredUplinkAntenna))
            return "需要通电的上行天线";

        return AcceptanceReport.WasAccepted;
    }

    private void ChooseDestination(Map sourceMap, Pawn pawn, Faction faction)
    {
        AcceptanceReport report = CanRequestRelay(sourceMap, pawn, faction, out _);
        if (!report.Accepted)
        {
            Messages.Message(report.Reason, MessageTypeDefOf.RejectInput, historical: false);
            return;
        }

        CameraJumper.TryJump(sourceMap.Tile);
        Find.WorldSelector.ClearSelection();
        Find.WorldTargeter.BeginTargeting(
            target =>
            {
                if (!target.IsValid || !target.Tile.Valid)
                    return false;

                AcceptanceReport confirmation = CanRequestRelay(sourceMap, pawn, faction, out FactionPermit permit);
                if (!confirmation.Accepted)
                {
                    Messages.Message(confirmation.Reason, MessageTypeDefOf.RejectInput, historical: false);
                    return false;
                }

                Find.World.GetComponent<OrbitalRelayWorld>()
                    .Activate(sourceMap.Tile, target.Tile, OrbitalRelayKind.RelayFacility);
                permit.Notify_Used();
                return true;
            },
            canTargetTiles: true,
            closeWorldTabWhenFinished: true);
    }
}
