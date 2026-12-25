using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

[StaticConstructorOnStartup]
internal static class DataLinkOverlayRenderer
{
    private static readonly Material WireMat = MaterialPool.MatFrom(
        BaseContent.WhiteTex,
        ShaderDatabase.MetaOverlay,
        new Color(1f, 0.85f, 0.05f, 1f),
        3600);


    // (绘制网络信号网格AI)
    public static void Print(SectionLayer layer, CompDataNode node)
    {
        if (node == null ||
            node.dataNet == null ||
            node.parent == null ||
            !node.parent.Spawned) return;

        Thing parent = node.parent;
        CellRect rect = parent.OccupiedRect();

        // 每个占用格画一个小方块
        foreach (IntVec3 cell in rect)
        {
            PrintNode(layer, cell);
        }

        // 多格设施内部：相邻占用格之间画线，形成网格
        foreach (IntVec3 cell in rect)
        {
            if (cell.x < rect.maxX)
                PrintWire(layer, cell, new IntVec3(cell.x + 1, 0, cell.z));

            if (cell.z < rect.maxZ)
                PrintWire(layer, cell, new IntVec3(cell.x, 0, cell.z + 1));
        }

        // 设施/线缆到外部相邻节点的连线
        foreach (IntVec3 cell in rect)
        {
            for (int d = 0; d < 4; d++)
            {
                IntVec3 adj = cell + GenAdj.CardinalDirections[d];
                if (!adj.InBounds(parent.Map)) continue;

                // 自己设施内部的格子已经画过
                if (adj.x >= rect.minX && adj.x <= rect.maxX &&
                    adj.z >= rect.minZ && adj.z <= rect.maxZ)
                    continue;

                List<Thing> things = adj.GetThingList(parent.Map);
                for (int i = 0; i < things.Count; i++)
                {
                    CompDataNode other = things[i].TryGetComp<CompDataNode>();
                    if (other == null || other == node) continue;
                    if (other.dataNet != node.dataNet) continue;

                    // 两个 Thing 之间的边只由一个方向画，避免重复
                    if (parent.thingIDNumber >= other.parent.thingIDNumber) continue;

                    PrintWire(layer, cell, adj);
                }
            }
        }
    }


    internal static void PrintNode(SectionLayer layer, IntVec3 cell, Material material = null)
    {
        Vector3 pos = cell.ToVector3ShiftedWithAltitude(AltitudeLayer.MapDataOverlay);

        Printer_Plane.PrintPlane(
            layer, pos, new Vector2(0.3f, 0.3f), material ?? WireMat, 0f,
            false, null, null, 0.01f, 0f);
    }


    internal static void PrintWire(SectionLayer layer, IntVec3 a, IntVec3 b, Material material = null)
    {
        Vector3 va = a.ToVector3ShiftedWithAltitude(AltitudeLayer.MapDataOverlay);
        Vector3 vb = b.ToVector3ShiftedWithAltitude(AltitudeLayer.MapDataOverlay);

        Vector3 diff = vb - va;
        float length = GenGeo.MagnitudeHorizontal(diff);
        if (length < 0.01f) return;

        Vector3 center = (va + vb) / 2f;
        float angle = Vector3Utility.AngleFlat(diff);

        Printer_Plane.PrintPlane(
            layer, center, new Vector2(0.18f, length), material ?? WireMat,
            angle, false, null, null, 0.01f, 0f);
    }
    
    
    // 绘制机兵到所接入端点的直线
    public static void DrawMechLink(Thing mech, Thing ap)
    {
        if (mech == null || ap == null || !mech.Spawned || !ap.Spawned) return;
        GenDraw.DrawLineBetween(mech.DrawPos, ap.DrawPos, SimpleColor.Green);
    }
}
