using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

public sealed class ITab_MechMaintenance : ITab
{
    private const float Margin = 17f;
    private const float HeaderHeight = 49f;
    private const float RowHeight = 29f;
    private const float LabelWidth = 127f;
    private const float BayGap = 10f;
    private const float PaneBottomReserve = 230f;
    private const float MinTopMargin = 12f;
    private Vector2 scrollPosition;

    public ITab_MechMaintenance() => labelKey = "DMS2_MaintenanceTab";

    public override bool IsVisible => SelThing is Building_MechMaintenanceCabinet cabinet &&
        cabinet.Faction == Faction.OfPlayer;

    protected override void UpdateSize()
    {
        base.UpdateSize();
        float height = SelThing is Building_MechMaintenanceCabinet cabinet
            ? ContentHeight(cabinet)
            : 2f * Margin;
        float maxHeight = Mathf.Max(120f, UI.screenHeight - PaneBottomReserve - MinTopMargin);
        size = new Vector2(402f, Mathf.Min(height, maxHeight));
    }

    private static float ContentHeight(Building_MechMaintenanceCabinet cabinet)
    {
        float height = 2f * Margin;
        CompBuildingModifications mods = cabinet.Modifications;
        for (int i = 0; i < cabinet.Capacity; i++)
        {
            if (i > 0) height += BayGap;
            height += HeaderHeight + RowCount(cabinet, mods, i) * RowHeight;
        }
        return height;
    }

    private static int RowCount(Building_MechMaintenanceCabinet cabinet,
        CompBuildingModifications mods, int index)
    {
        int rows = 0;
        Pawn occupant = cabinet.OccupantAt(index);
        if (occupant?.needs?.energy != null) rows++;
        if (occupant != null) rows++;
        if (mods.HasRepairModule) rows++;
        if (mods.HasDataLink) rows++;
        if (mods.HasAmmoFeeder) rows++;
        if (cabinet.NeedsAmmoAt(index)) rows++;
        return rows;
    }

    protected override void FillTab()
    {
        if (SelThing is not Building_MechMaintenanceCabinet cabinet) return;
        CompBuildingModifications mods = cabinet.Modifications;
        float contentHeight = ContentHeight(cabinet);
        if (contentHeight > size.y + 0.01f)
        {
            scrollPosition.y = Mathf.Clamp(scrollPosition.y, 0f, contentHeight - size.y);
            scrollPosition.x = 0f;
            Widgets.BeginScrollView(new Rect(0f, 0f, size.x, size.y), ref scrollPosition,
                new Rect(0f, 0f, size.x, contentHeight), true);
            DrawContent(cabinet, mods, contentHeight);
            Widgets.EndScrollView();
        }
        else
        {
            DrawContent(cabinet, mods, contentHeight);
        }
    }

    private static void DrawContent(Building_MechMaintenanceCabinet cabinet,
        CompBuildingModifications mods, float contentHeight)
    {
        Rect content = new Rect(0f, 0f, 402f, contentHeight).ContractedBy(Margin);
        float y = content.y;
        for (int i = 0; i < cabinet.Capacity; i++)
        {
            if (i > 0) y += BayGap;
            y = DrawBay(cabinet, mods, i, content, y);
        }
    }

    private static float DrawBay(Building_MechMaintenanceCabinet cabinet,
        CompBuildingModifications mods, int index, Rect content, float y)
    {
        Pawn occupant = cabinet.OccupantAt(index);
        Pawn displayed = occupant ?? cabinet.OwnerAt(index);
        string bayLabel = cabinet.Capacity > 1
            ? "DMS2_CabinetBayName".Translate(index + 1).ToString()
            : null;
        DrawHeader(new Rect(content.x, y, content.width, HeaderHeight),
            displayed, bayLabel);

        y += HeaderHeight;
        Rect NextRow()
        {
            Rect row = new(content.x, y, content.width, RowHeight);
            y += RowHeight;
            Widgets.DrawHighlightIfMouseover(row);
            return row;
        }

        if (occupant?.needs?.energy is Need_MechEnergy energy)
            DrawProgress(NextRow(), "DMS2_CabinetEnergy".Translate(), energy.CurLevelPercentage);
        if (occupant != null)
        {
            HediffSet hediffs = occupant.health.hediffSet;
            string label = "DMS2_CabinetService".Translate();
            if (hediffs.HasHediff(MaintenanceDefOf.DMS2_MechReady))
                DrawStatus(NextRow(), label, "DMS2_CabinetMechReady".Translate());
            else
            {
                var service = hediffs.GetFirstHediffOfDef(MaintenanceDefOf.DMS2_MechMaintenance) as Hediff_MechMaintenance;
                DrawProgress(NextRow(), label, service?.Progress ?? 0f,
                    (cabinet.Operational ? "DMS2_CabinetServiceTip" : "DMS2_CabinetServicePaused").Translate());
            }
        }
        if (mods.HasRepairModule)
            DrawStatus(NextRow(), "DMS2_CabinetAutoRepair".Translate(), cabinet.RepairStatus(index));
        if (mods.HasDataLink)
            DrawStatus(NextRow(), "DMS2_CabinetCommand".Translate(),
                cabinet.GetComp<CompMaintenanceCabinetDataLink>().CommandStatus(index));
        if (mods.HasAmmoFeeder)
            DrawStatus(NextRow(), "DMS2_CabinetAmmoSupply".Translate(), AmmoStatus(cabinet, mods, index));
        if (cabinet.NeedsAmmoAt(index))
        {
            Rect row = NextRow();
            bool requested = cabinet.AmmoRequestedAt(index);
            DrawLabel(row, "DMS2_CabinetAmmoHaul".Translate());
            var button = new Rect(row.x + LabelWidth, row.y + 1f, row.width - LabelWidth - 12f, RowHeight - 2f);
            if (Widgets.ButtonText(button, (requested ? "DMS2_CancelAmmoHaul" : "DMS2_RequestAmmoHaul").Translate()))
                cabinet.RequestAmmo(index, !requested);
            TooltipHandler.TipRegion(row, "DMS2_AmmoHaulTip".Translate());
        }
        return y;
    }

    private static void DrawHeader(Rect content, Pawn displayed, string bayLabel = null)
    {
        Text.Font = GameFont.Small;
        bool hasMech = displayed != null;
        if (hasMech) Widgets.ThingIcon(new Rect(content.x, content.y, 44f, 44f), displayed);
        float x = content.x + (hasMech ? 51f : 4f);
        Rect name = new(x, content.y + 1f, content.xMax - x, 24f);
        string label = hasMech ? displayed.LabelShortCap : "DMS2_CabinetUnassigned".Translate();
        if (!string.IsNullOrEmpty(bayLabel)) label = $"{bayLabel} · {label}";
        Widgets.Label(name, label.Truncate(name.width));
        if (hasMech) TooltipHandler.TipRegion(name, label);

        Text.Font = GameFont.Small;
        Widgets.DrawLineHorizontal(content.x, content.y + HeaderHeight - 5f, content.width);
    }

    private static void DrawStatus(Rect row, string label, string value, string tip = null)
    {
        DrawLabel(row, label);
        Rect valueRect = new(row.x + LabelWidth, row.y + 3f, row.width - LabelWidth - 4f, 24f);
        Widgets.Label(valueRect, value.Truncate(valueRect.width));
        TooltipHandler.TipRegion(row, tip ?? "DMS2_MaintenanceStatusLine".Translate(label, value));
    }

    private static void DrawProgress(Rect row, string label, float fraction, string tip = null)
    {
        DrawLabel(row, label);
        fraction = Mathf.Clamp01(fraction);
        Widgets.FillableBar(new Rect(row.x + LabelWidth, row.y + 8f, row.width - LabelWidth - 55f, 13f), fraction);
        using (new TextBlock(TextAnchor.MiddleRight))
            Widgets.Label(new Rect(row.xMax - 51f, row.y, 47f, row.height), fraction.ToStringPercent());
        if (tip != null) TooltipHandler.TipRegion(row, tip);
    }

    private static void DrawLabel(Rect row, string label) =>
        Widgets.Label(new Rect(row.x + 4f, row.y + 3f, LabelWidth - 8f, 24f), label);

    private static string AmmoStatus(Building_MechMaintenanceCabinet cabinet, CompBuildingModifications mods, int index)
    {
        if (!CeAmmoAdapter.Available) return "DMS2_ModuleRequiresCE".Translate();
        if (cabinet.OccupantAt(index) == null) return "DMS2_CabinetWaitingForMech".Translate();
        if (!mods.Powered) return "DMS2_CabinetPaused".Translate();
        if (mods.net == null || mods.net.terminals.Count == 0) return "DMS2_CabinetNoAmmoTerminal".Translate();
        if (!mods.net.HasOnlineTerminal) return "DMS2_CabinetAmmoTerminalOffline".Translate();
        return mods.SupplyAt(index).Status ?? "DMS2_AmmoStandby".Translate();
    }
}
