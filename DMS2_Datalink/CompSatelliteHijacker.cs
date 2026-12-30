

using RimWorld;
using Verse;

namespace DMS2_Datalink;

public sealed class CompProperties_SatelliteHijacker : CompProperties_UseEffect
{
    public CompProperties_SatelliteHijacker()
    {
        compClass = typeof(CompSatelliteHijacker);
    }
}

// 轨道卫星劫持器
public sealed class CompSatelliteHijacker : CompUseEffect
{
    public override AcceptanceReport CanBeUsedBy(Pawn pawn)
    {
        if (!pawn.IsColonistPlayerControlled)
            return "DMS2_HijackerRequiresColonist".Translate();

        Map map = parent.Map;
        if (map == null || !map.IsPlayerHome || !map.Tile.Valid || map.IsPocketMap)
            return "DMS2_HijackerRequiresColonyMap".Translate();

        return AcceptanceReport.WasAccepted;
    }

    public override void DoEffect(Pawn usedBy)
    {
        Map sourceMap = parent.Map;
        CameraJumper.TryJump(sourceMap.Tile);
        Find.WorldSelector.ClearSelection();
        Find.WorldTargeter.BeginTargeting(
            target =>
            {
                if (!target.IsValid || !target.Tile.Valid || parent.Map != sourceMap)
                    return false;
                Find.World.GetComponent<OrbitalRelayWorld>()
                    .Activate(sourceMap.Tile, target.Tile, OrbitalRelayKind.SatelliteHijack);
                parent.SplitOff(1).Destroy();
                return true;
            },
            canTargetTiles: true,
            closeWorldTabWhenFinished: true);
    }
}
