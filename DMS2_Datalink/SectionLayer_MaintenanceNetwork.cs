using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

[StaticConstructorOnStartup]
public sealed class SectionLayer_MaintenanceNetwork : SectionLayer
{
    private static readonly Material WireMaterial = MaterialPool.MatFrom(
        BaseContent.WhiteTex, ShaderDatabase.MetaOverlay, new Color(1f, 0.55f, 0.15f), 3601);

    public SectionLayer_MaintenanceNetwork(Section section) : base(section)
    {
        relevantChangeTypes = MapMeshFlagDefOf.PowerGrid | MapMeshFlagDefOf.FogOfWar;
    }

    public override void DrawLayer()
    {
        if (Find.CurrentMap == Map && Map.GetComponent<MaintenanceNetManager>().OverlayActive)
            base.DrawLayer();
    }

    public override void Regenerate()
    {
        ClearSubMeshes(MeshParts.All);
        var cells = Map.GetComponent<MaintenanceNetManager>().OverlayCells;
        foreach (IntVec3 cell in section.CellRect)
        {
            if (!cells.Contains(cell) || cell.Fogged(Map)) continue;
            DataLinkOverlayRenderer.PrintNode(this, cell, WireMaterial);
            IntVec3 east = cell + IntVec3.East;
            IntVec3 north = cell + IntVec3.North;
            if (cells.Contains(east) && !east.Fogged(Map)) DataLinkOverlayRenderer.PrintWire(this, cell, east, WireMaterial);
            if (cells.Contains(north) && !north.Fogged(Map)) DataLinkOverlayRenderer.PrintWire(this, cell, north, WireMaterial);
        }
        FinalizeMesh(MeshParts.All);
    }
}
