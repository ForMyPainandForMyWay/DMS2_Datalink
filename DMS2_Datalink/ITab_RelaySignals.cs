using System.Collections.Generic;
using Fortified;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

public sealed class ITab_RelaySignals : ITab
{
    private const float RowHeight = 50f;
    private Vector2 scroll;
    private readonly List<Row> rows = new();
    private readonly record struct Row(Thing Source, string Name, bool Wired, string Status, Color Color);

    public ITab_RelaySignals()
    {
        labelKey = "DMS2_RelaySignals";
        size = new Vector2(550f, 350f);
    }

    public override bool IsVisible => SelThing is { Spawned: true } thing && thing.Faction == Faction.OfPlayer &&
        thing.TryGetComp<CompAsteroidRelay>() != null;

    private void ReadSources(CompAsteroidRelay relay, Map map)
    {
        if (map.IsPocketMap || !map.Tile.Valid || relay.IsDestination(map)) return;
        var manager = map.GetComponent<DataLinkNetManager>();
        if (manager == null) return;
        foreach (DataNet net in manager.GetAllNets)
        {
            bool wired = net == relay.dataNet;
            if (!wired && !net.HasUplinkAntenna) continue;
            bool online = wired || net.HasPoweredUplinkAntenna;
            foreach (var signal in net.Signal)
            {
                var source = signal.parent;
                if (!source.Spawned || source.Faction != Faction.OfPlayer) continue;
                void Add(Pawn proxy, Pawn commander = null)
                {
                    bool ready = online && signal.IsPowered && proxy != null && signal.ProvidesSignalFor(proxy);
                    int count = ready ? relay.ForwardingCount(proxy) : 0;
                    string name = commander == null ? source.LabelCap.ToString() : $"{source.LabelCap} · {commander.LabelShortCap}";
                    string status = !online ? "DMS2_NoUplink".Translate() :
                        !signal.IsPowered ? "DMS2_SourceOff".Translate() :
                        !ready ? "DMS2_SourceIdle".Translate() :
                        count > 0 ? "DMS2_ForwardedMechs".Translate(count) : "DMS2_SourceReady".Translate();
                    Color color = count > 0 ? new Color(0.47f, 0.94f, 0.61f) :
                        ready ? new Color(0.52f, 0.81f, 1f) : ColoredText.SubtleGrayColor;
                    rows.Add(new Row(source, name, wired, status, color));
                }

                if (source is Building_MechMaintenanceCabinet cabinet)
                {
                    int before = rows.Count;
                    for (int i = 0; i < cabinet.Capacity; i++)
                        if (cabinet.OccupantAt(i) is Pawn pawn && pawn.GetComp<CompOverseer>() is { } comp)
                            Add(comp.dummyPawn ?? pawn, pawn);
                    if (rows.Count == before) Add(null);
                }
                else if (source.GetComp<CompOverseer>() is { } gestalt)
                    Add(gestalt.dummyPawn);
                else
                {
                    Pawn worker = null;
                    if (source.InteractionCell.InBounds(map))
                        foreach (Thing thing in source.InteractionCell.GetThingList(map))
                            if (thing is Pawn pawn && signal.IsWorkedBy(pawn)) { worker = pawn; break; }
                    Add(worker, worker);
                }
            }
        }
    }

    protected override void FillTab()
    {
        var relay = SelThing?.TryGetComp<CompAsteroidRelay>();
        if (relay == null) return;
        rows.Clear();
        ReadSources(relay, SelThing.Map);
        foreach (Map map in Find.Maps)
            if (map != SelThing.Map) ReadSources(relay, map);

        Rect panel = new Rect(0, 0, size.x, size.y).ContractedBy(16f);
        using var font = new TextBlock(GameFont.Small);
        Widgets.Label(new Rect(panel.x, panel.y, panel.width, 27f), relay.CompInspectStringExtra().Truncate(panel.width));
        Widgets.DrawLineHorizontal(panel.x, panel.y + 30f, panel.width);
        panel.yMin += 36f;
        if (rows.Count == 0)
        {
            Widgets.Label(panel, "DMS2_NoRelaySources".Translate());
            return;
        }
        Rect view = new(0f, 0f, panel.width - 18f, RowHeight * rows.Count);
        Widgets.BeginScrollView(panel, ref scroll, view);
        for (int i = 0; i < rows.Count; i++)
        {
            Row r = rows[i];
            Rect rect = new(0f, i * RowHeight, view.width, RowHeight);
            if (i % 2 == 0) Widgets.DrawLightHighlight(rect);
            Widgets.ThingIcon(new Rect(6f, rect.y + 7f, 36f, 36f), r.Source);
            Widgets.Label(new Rect(50f, rect.y + 3f, 278f, 24f), r.Name.Truncate(278f));
            string route = (r.Wired ? "DMS2_SourceWired" : "DMS2_SourceUplink").Translate();
            string location = $"{route} · {r.Source.Map.Parent.LabelCap} ({r.Source.Position.x}, {r.Source.Position.z})";
            using (new TextBlock(GameFont.Tiny, ColoredText.SubtleGrayColor))
                Widgets.Label(new Rect(50f, rect.y + 26f, 278f, 21f), location.Truncate(278f));
            using (new TextBlock(TextAnchor.MiddleRight, r.Color))
                Widgets.Label(new Rect(330f, rect.y, rect.width - 338f, RowHeight), r.Status);
            TooltipHandler.TipRegion(rect, $"{r.Name}\n{location}\n{r.Status}");
        }
        Widgets.EndScrollView();
        rows.Clear();
    }
}
