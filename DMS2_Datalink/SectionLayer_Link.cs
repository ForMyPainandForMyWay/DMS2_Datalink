using RimWorld;
using Verse;

namespace DMS2_Datalink;


public class SectionLayer_Link : SectionLayer_Things
{
    public SectionLayer_Link(Section section) : base(section)
    {
        requireAddToMapMesh = false;
        relevantChangeTypes = MapMeshFlagDefOf.PowerGrid;
    }

    public override void DrawLayer()
    {
        if (!DataLinkOverlayState.ShouldDraw) return;
        base.DrawLayer();
    }

    protected override void TakePrintFrom(Thing t)
    {
        if (t is not ThingWithComps twc) return;
        CompDataNode node =  twc.TryGetComp<CompDataNode>();
        if (node == null || !DataLinkOverlayState.IsVisible(node)) return;
        node.CompPrintForDataGrid(this);
    }
}