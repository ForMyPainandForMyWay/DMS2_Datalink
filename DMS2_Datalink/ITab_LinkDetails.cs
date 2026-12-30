using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

public abstract class ITab_LinkDetails : ITab
{
    private static readonly Color Good = new(0.52f, 0.91f, 0.72f);
    private static readonly Color Warning = new(1f, 0.71f, 0.39f);
    private readonly List<(string key, string value, string tip, Color color)> rows = new();
    private Vector2 scroll;
    private int lastThing = -1;

    // Includes modded mech races and all three frequencies of the base station.
    internal static void Register()
    {
        foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            Type type;
            if (def.race?.IsMechanoid == true) type = typeof(ITab_MechLink);
            else if (def.comps != null && def.GetCompProperties<CompProperties_CompDataTrader>()?.nodeKind
                     is DataLinkNodeKind.AP24 or DataLinkNodeKind.AP5 or DataLinkNodeKind.AP6)
                type = typeof(ITab_RadioClients);
            else continue;
            def.inspectorTabs ??= new();
            def.inspectorTabsResolved ??= new();
            if (def.inspectorTabs.Contains(type)) continue;
            // RimWorld lays out tabs from right to left, like the relay tab.
            def.inspectorTabs.Add(type);
            def.inspectorTabsResolved.Add(InspectTabManager.GetSharedInstance(type));
        }
    }

    protected override void UpdateSize() =>
        size = new Vector2(550f, Mathf.Clamp(PaneTopY - 45f, 180f, 402f));

    protected static string T(string key) => ("DMS2_Link_" + key).Translate();
    protected static string Place(Thing thing) =>
        $"{thing.Map?.Parent?.LabelCap} ({thing.Position.x}, {thing.Position.z})";
    protected static string Band(CompDataTrader ap) => ap.Kind switch
    {
        DataLinkNodeKind.AP24 => "2.4 GHz",
        DataLinkNodeKind.AP5 => "5 GHz",
        _ => "6 GHz"
    };
    protected static string Latency(float level, bool orbital = false) =>
        T(level < 1 ? "VeryLow" : level < 2 ? "Low" : level >= 3 || orbital ? "High" : "Medium");
    protected void Row(string label, string value, string tip = null, Color? color = null) =>
        rows.Add((label, value, tip, color ?? Color.white));
    protected void Status(string state, bool working) =>
        Row(T("State"), T(state), null, working ? Good : Warning);
    protected abstract void Read();

    private int readTick = -1;
    public override void OnOpen() { scroll = Vector2.zero; readTick = -1; }

    protected override void FillTab()
    {
        if (SelThing == null) return;
        if (lastThing != SelThing.thingIDNumber)
        {
            lastThing = SelThing.thingIDNumber;
            OnOpen();
        }
        // A single inspector is shared by all objects. Avoid rerunning wall
        // traces and orbital searches for every GUI event between link ticks.
        int sample = Find.TickManager.TicksGame / DataLinkNetManager.LinkCheckInterval;
        if (sample != readTick)
        {
            rows.Clear();
            Read();
            readTick = sample;
        }
        Rect panel = new Rect(0, 0, size.x, size.y).ContractedBy(16f);
        using var font = new TextBlock(GameFont.Small);
        Widgets.ThingIcon(new Rect(panel.x, panel.y, 32f, 32f), SelThing);
        Widgets.Label(new Rect(panel.x + 42f, panel.y + 4f, panel.width - 68f, 26f),
            SelThing.LabelCap.Truncate(panel.width - 68f));
        Widgets.DrawLineHorizontal(panel.x, panel.y + 38f, panel.width);
        panel.yMin += 44f;
        const float step = 32f;
        var view = new Rect(0, 0, panel.width - 18f, rows.Count * step);
        Widgets.BeginScrollView(panel, ref scroll, view);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            Rect r = new(0, i * step, view.width, step);
            if (i % 2 == 0) Widgets.DrawLightHighlight(r);
            using (new TextBlock(TextAnchor.MiddleLeft, ColoredText.SubtleGrayColor))
                Widgets.Label(new Rect(8, r.y, 146, step), row.key.Truncate(146));
            using (new TextBlock(TextAnchor.MiddleLeft, row.color))
                Widgets.Label(new Rect(160, r.y, r.width - 168, step), row.value.Truncate(r.width - 168));
            TooltipHandler.TipRegion(r, $"{row.key}\n{row.value}" + (row.tip == null ? "" : "\n" + row.tip));
        }
        Widgets.EndScrollView();
    }
}

public sealed class ITab_MechLink : ITab_LinkDetails
{
    public ITab_MechLink() => labelKey = "DMS2_Link_Tab";
    public override bool IsVisible => SelPawn is { Spawned: true, IsColonyMech: true, Dead: false };

    protected override void Read()
    {
        Pawn mech = SelPawn;
        var manager = mech.Map.GetComponent<DataLinkNetManager>();
        Pawn overseer = mech.GetOverseer();
        Thing owner = DataLinkNetManager.CommandSourceThing(overseer);
        Hediff adapter = DataLinkNetManager.GetNetworkAdapter(mech);
        Row(T("Overseer"), owner?.LabelCap ?? "—");
        Row(T("Adapter"), adapter?.def.LabelCap.ToString() ?? "—");
        if (overseer?.mechanitor == null) { Status("NoOwner", false); return; }
        if (!mech.Drafted) { Status("Standby", false); return; }
        if (DataLinkNetManager.DirectRange(mech))
        {
            Status("Direct", true);
            Row(T("Latency"), T("None"));
            return;
        }
        if (adapter?.Part == null) { Status("MissingAdapter", false); return; }
        var world = Find.World?.GetComponent<OrbitalRelayWorld>();
        var route = manager.Evaluate(mech, overseer, adapter, world);
        var source = route.Net?.SourceFor(overseer);
        if (source != null) Row(T("Signal"), source.SourceLabel(owner));
        if (route.Orbital != null)
        {
            Status("Orbital", true);
            if (route.Antenna != null) Row(T("Antenna"), route.Antenna.parent.LabelCap);
            if (route.Asteroid != null) Row(T("Relay"), route.Asteroid.parent.LabelCap);
            else
            {
                bool satellite = route.Orbital == DataLinkDefOf.DMS2_DataLink_WirelessLatency_SatelliteHijack;
                Row(T("Relay"), T(satellite ? "Hijack" : "Fleet"));
                var from = DataLinkNetManager.CommandSourceMap(overseer);
                var service = world.Links.FirstOrDefault(l => l.Source == from.Tile && l.Target == mech.Map.Tile &&
                    l.LatencyDef == route.Orbital && l.ExpiresAtTick > Find.TickManager.TicksGame);
                if (service != null) Row(T("Remaining"), (service.ExpiresAtTick - Find.TickManager.TicksGame).ToStringTicksToPeriod());
            }
            Row(T("Target"), Place(mech));
            Row(T("Latency"), Latency(route.Severity, true));
            return;
        }
        var radios = route.Radios;
        if (radios.Count == 0)
        {
            Status(Diagnose(mech, overseer, route.Net, world), false);
            return;
        }
        Status(radios.Count > 1 ? "MLO" : "Local", true);
        Row(T("Subnet"), $"#{manager.GetAllNets.IndexOf(route.Net) + 1}");
        for (int i = 0; i < radios.Count; i++)
        {
            var ap = radios[i];
            Row(Band(ap), ap.parent.LabelCap);
        }
        Row(T("Latency"), Latency(radios.Severity));
    }

    internal static string Diagnose(Pawn mech, Pawn overseer, DataNet local, OrbitalRelayWorld world)
    {
        var from = DataLinkNetManager.CommandSourceMap(overseer);
        if (from == null) return "NoOwner";
        if (from == mech.Map)
        {
            if (local == null) return "NoSource";
            if (local.Radios.Any(ap => ap.parent.Position.InHorDistOf(mech.Position, ap.RadioRange) && !ap.IsPowered))
                return "NoPower";
            return local.Radios.Count == 0 ? "NoRadio" : "OutOfRange";
        }
        if (from.IsPocketMap || mech.Map.IsPocketMap || !from.Tile.Valid || !mech.Map.Tile.Valid) return "NoService";
        var nets = from.GetComponent<DataLinkNetManager>().GetAllNets.Where(n => n.HasPoweredSigFor(overseer)).ToList();
        if (nets.Count == 0) return "NoSource";
        bool asteroid = CompAsteroidRelay.HasCoverage(mech.Map.Tile);
        bool fleet = false, satellite = false;
        if (world != null)
            foreach (var link in world.Links)
            {
                if (link.Source != from.Tile || link.Target != mech.Map.Tile || link.ExpiresAtTick <= Find.TickManager.TicksGame) continue;
                if (link.Kind == OrbitalRelayKind.SatelliteHijack) satellite = true;
                else fleet = true;
            }
        if (!asteroid && !fleet)
        {
            if (!satellite)
            {
                var def = DataLinkDefOf.DMS2_DataLink_AsteroidRelay;
                if (def != null && Find.Maps.Any(m => m.listerThings.ThingsOfDef(def).Any(t =>
                    t.Faction == Faction.OfPlayer && t.TryGetComp<CompAsteroidRelay>()?.IsDestination(mech.Map) == true)))
                    return "RelayOff";
                return "NoService";
            }
            if (mech.Map.roofGrid.RoofAt(mech.Position)?.isThickRoof == true) return "Roof";
        }
        if (!nets.Any(n => n.HasUplinkAntenna)) return "NoAntenna";
        if (!nets.Any(n => n.HasPoweredUplinkAntenna)) return "AntennaOff";
        return satellite && !fleet && !asteroid ? "NoTV" : "NoService";
    }
}

public sealed class ITab_RadioClients : ITab_LinkDetails
{
    public ITab_RadioClients() => labelKey = "DMS2_Link_Clients";
    public override bool IsVisible => SelThing is { Spawned: true } t && t.Faction == Faction.OfPlayer &&
        t.TryGetComp<CompDataTrader>() is { IsSignalSource: false, RadioRange: > 0 };

    protected override void Read()
    {
        var ap = SelThing.TryGetComp<CompDataTrader>();
        var nets = ap.manager.GetAllNets;
        var net = ap.dataNet;
        Status(!ap.IsPowered ? "NoPower" : net == null ? "Unwired" : "Online", ap.IsPowered && net != null);
        if (net == null) return;
        Row(T("Subnet"), $"#{nets.IndexOf(net) + 1}  {Band(ap)}");
        float watts = (SelThing.TryGetComp<CompPowerTrader>()?.Props.PowerConsumption ?? 0f) * ap.PowerFactor;
        Row(T("Power"), "DMS2_Link_Watts".Translate(watts.ToString("0.#"), (ap.ActiveLinkCount * ap.LinkWatts).ToString("0.#")));
        if (net.Signal.Count == 0) Row(T("Signal"), T("NoSource"));
        foreach (var source in net.Signal)
        {
            if (!source.parent.Spawned) continue;
            bool online = false;
            if (source.IsPowered)
                foreach (var (proxy, commander) in source.Commanders())
                {
                    if (proxy == null || !source.ProvidesSignalFor(proxy)) continue;
                    online = true;
                    Row(T("Signal"), source.SourceLabel(commander), T("Ready"));
                }
            if (!online)
                Row(T("Signal"), source.parent.LabelCap, T(source.IsPowered ? "Idle" : "Off"), ColoredText.SubtleGrayColor);
        }
        Row(T("Clients"), ap.ActiveLinkCount.ToString());
        foreach (var (mech, links) in ap.manager.ActiveLinks)
        {
            if (!links.Contains(ap) || !mech.Spawned || mech.Map != SelThing.Map || mech.Dead || !mech.Drafted) continue;
            Row(mech.LabelShortCap, $"{(links.Count > 1 ? "MLO " : "")}{Latency(links.Severity)}  +{ap.LinkWatts:0.#} W");
        }
    }
}
