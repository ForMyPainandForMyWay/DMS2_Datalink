using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

// The vanilla owner dialog lists assigned mechs alphabetically and hides which
// physical bay they occupy. A row cabinet shows one fixed row per bay instead.
public sealed class Dialog_AssignMechCabinetBays : Dialog_AssignBuildingOwner
{
    private const float EntryHeight = 35f;
    private const float AssignButtonWidth = 140f;

    private readonly CompAssignableToPawn_MechCabinet assignment;
    private readonly Building_MechMaintenanceCabinet cabinet;
    private Vector2 scrollPosition;

    public Dialog_AssignMechCabinetBays(CompAssignableToPawn_MechCabinet assignment) : base(assignment)
    {
        this.assignment = assignment;
        cabinet = (Building_MechMaintenanceCabinet)assignment.parent;
    }

    public override Vector2 InitialSize => cabinet.Capacity > 1 ? new Vector2(580f, 560f) : base.InitialSize;

    public override void DoWindowContents(Rect inRect)
    {
        if (cabinet.Capacity <= 1)
        {
            base.DoWindowContents(inRect);
            return;
        }

        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0f, 0f, inRect.width, 32f),
            cabinet is Building_WideCabinetRow
                ? "DMS2_CabinetRowBindingTitle".Translate(cabinet.def.LabelCap)
                : "DMS2_CabinetBindingTitle".Translate());
        Text.Font = GameFont.Small;
        using (new TextBlock(ColoredText.SubtleGrayColor))
            Widgets.Label(new Rect(0f, 31f, inRect.width, 24f),
                "DMS2_CabinetBindingHint".Translate());
        Text.Font = GameFont.Small;

        List<Pawn> candidates = assignment.AssigningCandidates
            .Where(pawn => !assignment.AssignedPawnsForReading.Contains(pawn))
            .OrderBy(pawn => pawn.LabelCap.ToString())
            .ToList();
        float contentHeight = cabinet.Capacity * EntryHeight + 16f + 28f
            + Mathf.Max(1, candidates.Count) * EntryHeight + 8f;
        Rect viewRect = new Rect(0f, 0f, inRect.width - 16f, contentHeight);
        Rect outRect = new Rect(0f, 62f, inRect.width, inRect.height - 62f - 46f);
        Widgets.BeginScrollView(outRect, ref scrollPosition, viewRect, true);

        float y = 0f;
        for (int i = 0; i < cabinet.Capacity; i++)
        {
            DrawBayRow(new Rect(0f, y, viewRect.width, EntryHeight), i);
            y += EntryHeight;
        }

        y += 8f;
        using (new TextBlock(Widgets.SeparatorLineColor))
            Widgets.DrawLineHorizontal(0f, y, viewRect.width);
        y += 8f;
        Text.Font = GameFont.Tiny;
        using (new TextBlock(ColoredText.SubtleGrayColor))
            Widgets.Label(new Rect(4f, y, viewRect.width - 8f, 28f),
                "DMS2_CabinetAssignableMechs".Translate());
        Text.Font = GameFont.Small;
        y += 28f;

        if (candidates.Count == 0)
        {
            Text.Font = GameFont.Tiny;
            using (new TextBlock(ColoredText.SubtleGrayColor))
                Widgets.Label(new Rect(8f, y, viewRect.width - 16f, EntryHeight),
                    "DMS2_CabinetNoAssignableMechs".Translate());
            Text.Font = GameFont.Small;
        }
        else
        {
            bool hasFreeBay = cabinet.FreeBay() >= 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                DrawCandidateRow(new Rect(0f, y, viewRect.width, EntryHeight), candidates[i], i, hasFreeBay);
                y += EntryHeight;
            }
        }

        Widgets.EndScrollView();
        Text.Font = GameFont.Small;
    }

    private void DrawBayRow(Rect row, int index)
    {
        if (index % 2 == 1) Widgets.DrawLightHighlight(row);
        string bayLabel = "DMS2_CabinetBayName".Translate(index + 1);
        Pawn owner = cabinet.OwnerAt(index);
        Rect buttonRect = new Rect(row.xMax - AssignButtonWidth, row.y + 2f,
            AssignButtonWidth, EntryHeight - 4f);
        Rect labelRect = new Rect(row.x + row.height + 6f, row.y,
            buttonRect.x - row.x - row.height - 14f, row.height);
        if (owner != null)
        {
            Widgets.ThingIcon(new Rect(row.x, row.y, row.height, row.height), owner);
            Widgets.LabelEllipses(labelRect, "DMS2_CabinetBindingRow".Translate(bayLabel, owner.LabelCap));
            if (Widgets.ButtonText(buttonRect, "BuildingUnassign".Translate()))
                assignment.TryUnassignPawn(owner, true, false);
        }
        else
        {
            using (new TextBlock(ColoredText.SubtleGrayColor))
                Widgets.LabelEllipses(labelRect,
                    "DMS2_CabinetBindingRow".Translate(bayLabel, "DMS2_CabinetBayUnbound".Translate()));
        }
    }

    private void DrawCandidateRow(Rect row, Pawn pawn, int index, bool hasFreeBay)
    {
        if (index % 2 == 1) Widgets.DrawLightHighlight(row);
        Widgets.ThingIcon(new Rect(row.x, row.y, row.height, row.height), pawn);
        Rect buttonRect = new Rect(row.xMax - AssignButtonWidth, row.y + 2f,
            AssignButtonWidth, EntryHeight - 4f);
        Rect labelRect = new Rect(row.x + row.height + 6f, row.y,
            buttonRect.x - row.x - row.height - 14f, row.height);
        Widgets.LabelEllipses(labelRect, pawn.LabelCap);
        string buttonLabel = assignment.AssignedAnything(pawn)
            ? "BuildingReassign".Translate()
            : "BuildingAssign".Translate();
        if (Widgets.ButtonText(buttonRect, buttonLabel, true, true, hasFreeBay))
            assignment.TryAssignPawn(pawn);
        if (!hasFreeBay) TooltipHandler.TipRegion(buttonRect, (cabinet.Capacity == 2 ? "DMS2_DoubleBaysFull" : "DMS2_CabinetBaysFull").Translate());
    }
}
