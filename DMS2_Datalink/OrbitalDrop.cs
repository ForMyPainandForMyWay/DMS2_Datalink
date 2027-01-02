using System;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

internal static class OrbitalDrop
{
    internal const int FuelCost = 50;
    internal const int MetalCost = 10;

    internal static string MissingMetal => "DMS2_DropMetal".Translate(MetalCost);

    internal static bool InSpace(Map map) =>
        map is { Disposed: false, IsPocketMap: false } && map.Tile.Valid && map.Tile.LayerDef.isSpace;

    private static bool Surface(Map map) =>
        map is { Disposed: false, IsPocketMap: false } && map.Tile.Valid && map.Tile.Layer.IsRootSurface;

    internal static bool CanTarget(Map map) => Surface(map) && Find.Maps.Contains(map);

    // Mirror transport-pod targeting with mech cargo: only an already loaded
    // surface map can accept the drop. Empty or unloaded regions show the
    // vanilla "contents will be lost" warning.
    internal static bool Targetable(PlanetTile tile, out string reason)
    {
        if (!tile.Valid || !tile.Layer.IsRootSurface)
        {
            reason = "DMS2_DropTargetSurfaceOnly".Translate();
            return false;
        }
        Map map = Current.Game.FindMap(tile);
        if (map == null || !CanTarget(map))
        {
            reason = "TransportPodsContentsWillBeLost".Translate();
            return false;
        }
        reason = null;
        return true;
    }

    private static TaggedString TargetLabel(GlobalTargetInfo target)
    {
        if (!target.IsValid || !target.Tile.Valid) return null;
        PlanetTile tile = target.Tile;
        if (!tile.Layer.IsRootSurface)
        {
            GUI.color = ColorLibrary.RedReadable;
            return "DMS2_DropTargetSurfaceOnly".Translate();
        }
        Map map = Current.Game.FindMap(tile);
        if (map == null || !CanTarget(map))
            return "TransportPodsContentsWillBeLost".Translate();
        string label = Find.WorldObjects.MapParentAt(tile)?.LabelCap.ToString() ?? tile.tileId.ToString();
        return "LandInExistingMap".Translate(label);
    }

    internal static void ChooseDestination(Map source, Action<Map> onReady, Func<string> validate = null)
    {
        if (source == null || source.Disposed)
        {
            Messages.Message("DMS2_DropSourceLost".Translate(), MessageTypeDefOf.RejectInput, false);
            return;
        }
        if (!InSpace(source))
        {
            Messages.Message("DMS2_DropSpaceOnly".Translate(), MessageTypeDefOf.RejectInput, false);
            return;
        }
        PlanetTile origin = source.Tile;
        PlanetTile focus = origin;
        if (!origin.Layer.IsRootSurface)
        {
            PlanetLayer surface = Find.WorldGrid.Surface;
            PlanetTile closest = surface?.GetClosestTile_NewTemp(origin) ?? PlanetTile.Invalid;
            if (closest.Valid) focus = closest;
        }
        CameraJumper.TryJump(focus);
        Find.WorldSelector.ClearSelection();
        Messages.Message("DMS2_DropSelectRegion".Translate(), MessageTypeDefOf.NeutralEvent, false);
        Find.WorldTargeter.BeginTargeting(
            target =>
            {
                if (validate?.Invoke() is string invalid)
                {
                    Messages.Message(invalid, MessageTypeDefOf.RejectInput, false);
                    return true;
                }
                if (!target.IsValid || !target.Tile.Valid)
                {
                    Messages.Message("DMS2_DropTargetInvalid".Translate(), MessageTypeDefOf.RejectInput, false);
                    return false;
                }
                PlanetTile tile = target.Tile;
                if (!Targetable(tile, out string reason))
                {
                    Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
                    return false;
                }
                Map destination = Current.Game.FindMap(tile);
                Current.Game.CurrentMap = destination;
                CameraJumper.TryJump(destination.Center, destination);
                Find.WorldSelector.ClearSelection();
                onReady(destination);
                return true;
            },
            canTargetTiles: true,
            mouseAttachment: CompLaunchable.TargeterMouseAttachment,
            closeWorldTabWhenFinished: false,
            extraLabelGetter: TargetLabel,
            originForClosest: focus,
            showCancelButton: true);
    }
}
