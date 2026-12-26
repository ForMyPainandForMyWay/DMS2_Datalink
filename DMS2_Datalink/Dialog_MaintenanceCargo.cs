using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

public sealed class Dialog_MaintenanceCargo : Window
{
    private readonly Building_MaintenanceTerminal terminal;
    private readonly List<CargoRow> rows;
    private readonly bool adjusting;
    private Vector2 scroll;

    public Dialog_MaintenanceCargo(Building_MaintenanceTerminal terminal)
    {
        this.terminal = terminal;
        forcePause = true;
        absorbInputAroundWindow = true;
        doCloseX = true;
        adjusting = terminal.HasActiveCargoPlan;

        var colony = CountByType(Building_MaintenanceTerminal.MapAmmo(terminal.Map));
        var stored = CountByType(terminal.StoredAmmo);
        if (!adjusting)
        {
            rows = colony.Keys.Concat(stored.Keys).Concat(terminal.Draft.Keys).Distinct()
                .OrderBy(def => def.label)
                .Select(def => new CargoRow(def, colony.GetValueOrDefault(def), stored.GetValueOrDefault(def),
                    terminal.Draft.GetValueOrDefault(def), -stored.GetValueOrDefault(def),
                    colony.GetValueOrDefault(def)))
                .ToList();
            foreach (CargoRow row in rows) Save(row);
            return;
        }

        // The running plan is shown as what is still outstanding: positive is
        // cargo still to be loaded, negative is cargo still waiting to be
        // withdrawn from the terminal.
        var withdrawing = CountByType(terminal.WithdrawingCargo);
        rows = colony.Keys.Concat(stored.Keys).Concat(withdrawing.Keys).Concat(terminal.InboundTypes).Distinct()
            .OrderBy(def => def.label)
            .Select(def =>
            {
                int pendingLoad = terminal.InboundCount(def);
                int pendingWithdraw = withdrawing.GetValueOrDefault(def);
                int stock = stored.GetValueOrDefault(def);
                return new CargoRow(def, colony.GetValueOrDefault(def), stock + pendingWithdraw,
                    pendingLoad - pendingWithdraw, -(stock + pendingWithdraw),
                    pendingLoad + colony.GetValueOrDefault(def));
            })
            .ToList();
    }

    internal Building_MaintenanceTerminal Terminal => terminal;

    public override Vector2 InitialSize => new(760f, 540f);

    private static Dictionary<ThingDef, int> CountByType(IEnumerable<Thing> things) =>
        things.GroupBy(thing => thing.def).ToDictionary(group => group.Key, group => group.Sum(thing => thing.stackCount));

    public override void DoWindowContents(Rect rect)
    {
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width, 32),
            (adjusting ? "DMS2_AdjustCargoPlan" : "DMS2_CargoPlan").Translate());
        float width = rect.width - 18;
        float middle = width - 390;
        Text.Font = GameFont.Tiny;
        using (new TextBlock(ColoredText.SubtleGrayColor))
        {
            Widgets.Label(new Rect(32, 46, middle - 32, 22), "DMS2_CargoAmmo".Translate());
            Widgets.Label(new Rect(middle, 46, 72, 22), "DMS2_CargoColonyStock".Translate());
            Rect transferHeader = new(middle + 96, 46, 210, 22);
            using (new TextBlock(TextAnchor.MiddleCenter))
                Widgets.Label(transferHeader, "DMS2_CargoTransfer".Translate());
            TooltipHandler.TipRegion(transferHeader, "DMS2_CargoTransferTip".Translate());
            Widgets.Label(new Rect(width - 72, 46, 72, 22), "DMS2_CargoTerminalStock".Translate());
        }
        Widgets.DrawLineHorizontal(0, 69, width);
        Text.Font = GameFont.Small;
        Rect outer = new(0, 72, rect.width, rect.height - 124);
        Rect view = new(0, 0, width, Mathf.Max(outer.height, rows.Count * 32f));
        Widgets.BeginScrollView(outer, ref scroll, view);
        if (rows.Count == 0) Widgets.Label(new Rect(0, 6, width, 32), "DMS2_CargoEmpty".Translate());
        for (int i = 0; i < rows.Count; i++)
            if ((i + 1) * 32f >= scroll.y && i * 32f <= scroll.y + outer.height)
                DrawRow(rows[i], i, width, middle);
        Widgets.EndScrollView();

        Widgets.DrawLineHorizontal(0, rect.height - 48, rect.width);
        if (Widgets.ButtonText(new Rect(0, rect.height - 38, 120, 34), "CancelButton".Translate()))
        {
            Close();
            return;
        }
        if (Widgets.ButtonText(new Rect(rect.width - 120, rect.height - 38, 120, 34), "AcceptButton".Translate()))
        {
            AcceptanceReport report = adjusting ? terminal.AdjustCargoPlan(EditedPlan()) : terminal.ConfirmDraft();
            if (report.Accepted) Close();
            else Messages.Message(report.Reason, terminal, MessageTypeDefOf.RejectInput, false);
        }
    }

    private Dictionary<ThingDef, int> EditedPlan()
    {
        var plan = new Dictionary<ThingDef, int>();
        foreach (CargoRow row in rows)
            if (row.CountToTransfer != 0) plan[row.Def] = row.CountToTransfer;
        return plan;
    }

    private void DrawRow(CargoRow row, int index, float width, float middle)
    {
        float y = index * 32f;
        Rect line = new(0, y, width, 32);
        if (index % 2 != 0) Widgets.DrawLightHighlight(line);
        Widgets.DrawHighlightIfMouseover(line);
        Widgets.ThingIcon(new Rect(0, y, 28, 28), row.Def);
        Rect label = new(32, y + 4, middle - 36, 26);
        Widgets.Label(label, row.Def.LabelCap.ToString().Truncate(label.width));
        TooltipHandler.TipRegion(label, row.Def.LabelCap);
        Widgets.Label(new Rect(middle, y + 4, 70, 26), row.Colony.ToString());
        Widgets.Label(new Rect(width - 72, y + 4, 72, 26), row.Terminal.ToString());

        TransferableUIUtility.DoCountAdjustInterface(
            new Rect(middle + 96, y + 3, 210, 25), row, index,
            row.GetMinimumToTransfer(), row.GetMaximumToTransfer());
        Save(row);
    }

    private void Save(CargoRow row)
    {
        // While a run is active the rows are a local edit buffer; edits only
        // take effect when the player confirms them.
        if (adjusting) return;
        if (row.CountToTransfer == 0) terminal.Draft.Remove(row.Def);
        else terminal.Draft[row.Def] = row.CountToTransfer;
    }

    private sealed class CargoRow : Transferable
    {
        public readonly ThingDef Def;
        public readonly int Colony;
        public readonly int Terminal;
        private readonly int minimum;
        private readonly int maximum;
        private int countToTransfer;

        public CargoRow(ThingDef def, int colony, int terminal, int count, int minimum, int maximum)
        {
            Def = def;
            Colony = colony;
            Terminal = terminal;
            this.minimum = minimum;
            this.maximum = maximum;
            ForceTo(ClampAmount(count));
        }

        public override Thing AnyThing => null;
        public override ThingDef ThingDef => Def;
        public override bool Interactive => true;
        public override bool HasAnyThing => false;
        public override string Label => Def.label;
        public override string TipDescription => Def.description;
        public override TransferablePositiveCountDirection PositiveCountDirection =>
            TransferablePositiveCountDirection.Destination;
        public override int CountToTransfer
        {
            get => countToTransfer;
            protected set
            {
                countToTransfer = value;
                EditBuffer = value.ToString();
            }
        }
        public override int GetMinimumToTransfer() => minimum;
        public override int GetMaximumToTransfer() => maximum;
    }
}

public sealed class ITab_MaintenanceCargo : ITab_ContentsBase
{
    public ITab_MaintenanceCargo()
    {
        labelKey = "TabCasketContents";
        containedItemsKey = "ContainedItems";
        canRemoveThings = false;
    }

    public override bool IsVisible => SelThing is Building_MaintenanceTerminal terminal && terminal.Faction == Faction.OfPlayer;

    public override IList<Thing> container => SelThing is Building_MaintenanceTerminal terminal
        ? terminal.VisibleCargo.OrderBy(thing => thing.def.label).ToList()
        : new List<Thing>();
}
