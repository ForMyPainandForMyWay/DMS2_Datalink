using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using DMS2_Datalink;
using HarmonyLib;
using RimWorld;
using Verse;

// Run from the mod root. No player settings, game saves or graphics runtime.
static void Set(object obj, string field, object value) =>
    AccessTools.Field(obj.GetType(), field).SetValue(obj, value);
static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
var prefs = new PrefsData();
AccessTools.Field(typeof(Prefs), "data").SetValue(null, prefs);
var game = Current.Game = Blank<Game>();
var map = new Map();
Set(game, "maps", new List<Map> { map });
const int size = 240;
map.info.Size = new IntVec3(size, 1, size);
map.cellIndices = new CellIndices(map);
map.edificeGrid = new EdificeGrid(map);
var wall = new ThingDef { building = new BuildingProperties { isWall = true } };
for (int x = 7; x < size; x += 13)
for (int z = 0; z < size; z++)
    if (z % 5 != 0) map.edificeGrid.InnerArray[map.cellIndices.CellToIndex(x,z)] = new Building { def = wall };

var configs = Directory.GetFiles("Defs", "*.xml").OrderBy(f => f, StringComparer.Ordinal)
    .SelectMany(f => XDocument.Load(f).Descendants("li"))
    .Where(e => (string)e.Element("nodeKind") is "AP24" or "AP5" or "AP6")
    .Select(e => new CompProperties_CompDataTrader {
        nodeKind = Enum.Parse<DataLinkNodeKind>((string)e.Element("nodeKind")),
        RadioRange = (int)e.Element("RadioRange"),
        LatencyLevel = (int)e.Element("LatencyLevel"),
        WallLatencyPenalty = (bool?)e.Element("WallLatencyPenalty") ?? true
    }).ToArray();
if (configs.Length != 6) throw new Exception("Expected three AP and three base station definitions");
var basic = new Hediff { def = new HediffDef() };
var mlo = new Hediff { def = DataLinkDefOf.DMS2_DataLink_NetworkAdapter_MLO = new HediffDef() };
var mechDef = new ThingDef { race = new RaceProperties(), category = ThingCategory.Pawn };
var source = new Pawn { def = mechDef, thingIDNumber = 1 };
Console.WriteLine("mechs AP links MLO candidates avg_ms p95_ms bytes/batch scan_ms speedup");
foreach (var (count, aps) in new[] { (100,15), (100,16), (500,128), (1000,512), (2000,1024) })
{
    var rng = new System.Random(7401);
    var manager = new DataLinkNetManager(map);
    var indexed = new DataNet();
    var full = new DataNet();
    manager.GetAllNets.Add(indexed);
    var used = new HashSet<IntVec3>();
    for (int i = 0; i < aps; i++)
    {
        IntVec3 pos;
        do pos = new IntVec3(rng.Next(size), 0, rng.Next(size)); while (!used.Add(pos));
        var box = new Building { thingIDNumber = 20000+i, Position = pos };
        Set(box, "mapIndexOrState", (sbyte)0);
        var ap = new CompDataTrader { parent = box, props = configs[i % configs.Length] };
        var power = new CompPowerTrader { parent = box };
        Set(power, "powerOnInt", i % 11 != 0);
        Set(box, "comps", new List<ThingComp> { ap, power });
        indexed.RegisterNode(ap);
        full.Radios.Add(ap); // Same radios, deliberately bypass the spatial index.
    }
    indexed.RegisterNode(new TestSource { parent = indexed.Radios[0].parent, props = new CompProperties_CompDataTrader() });
    var pawns = new Pawn[count];
    for (int i = 0; i < count; i++)
    {
        var center = indexed.Radios[rng.Next(aps)].parent.Position;
        int Near(int n) => Math.Clamp(n + rng.Next(-8,9), 0, size - 1);
        var cell = i % 4 == 0 ? new IntVec3(rng.Next(size), 0, rng.Next(size))
            : new IntVec3(Near(center.x), 0, Near(center.z));
        pawns[i] = new Pawn { def = mechDef, thingIDNumber = 100+i, Position = cell };
        Set(pawns[i], "mapIndexOrState", (sbyte)0);
    }
    int hits = 0, multi = 0, candidates = 0;
    var links = new RadioLinks[count];
    var cache = (Dictionary<Pawn,DataNet>)AccessTools.Field(typeof(DataLinkNetManager),"signalNets").GetValue(manager);
    void Batch(bool scan)
    {
        cache.Clear();
        manager.GetAllNets[0] = scan ? full : indexed;
        for (int i = 0; i < count; i++)
            links[i] = manager.Evaluate(pawns[i], source, (i & 1) == 0 ? basic : mlo, null, refresh:true).Radios;
    }
    full.Signal.AddRange(indexed.Signal);
    Batch(false);
    for (int i = 0; i < count; i++)
    {
        var cell = pawns[i].Position;
        var reference = manager.SelectRadios(full, cell, (i & 1) != 0);
        var actual = links[i];
        if (actual.Count != reference.Count || actual.Severity != reference.Severity ||
            Enumerable.Range(0, actual.Count).Any(k => actual[k] != reference[k]))
            throw new Exception($"Index mismatch at {aps} AP, mech {i}");
        candidates += indexed.RadiosNear(cell).Count;
        if (actual.Count > 0) hits++;
        if (actual.Count > 1) multi++;
    }
    if (hits == 0 || (aps >= 512 && (multi == 0 || candidates >= count * aps / 4)))
        throw new Exception("Missing coverage, MLO or spatial pruning");
    (double mean, double p95, long bytes) Measure(bool scan, int n)
    {
        for (int i = 0; i < 5; i++) Batch(scan);
        var samples = new double[n];
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < n; i++)
        {
            long t = Stopwatch.GetTimestamp();
            Batch(scan);
            samples[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Array.Sort(samples);
        return (samples.Average(), samples[(int)Math.Ceiling(.95*n)-1], bytes/n);
    }
    var fast = Measure(false, 100);
    var slow = Measure(true, 20);
    manager.GetAllNets[0] = indexed;
    if (aps == 512)
    {
        var report = DataLinkDebug.Benchmark(manager, indexed, pawns.Select(p => p.Position).ToArray());
        if (!report.Contains($"覆盖 {hits}  多频 {multi}")) throw new Exception("Debug probe disagrees with routes");
    }
    if (indexed.Radios.Any(ap => ap.ActiveLinkCount != 0)) throw new Exception("Preview mutated power counters");
    Console.WriteLine($"{count} {aps} {hits} {multi} {(double)candidates/count:F1} {fast.mean:F3} {fast.p95:F3} {fast.bytes} {slow.mean:F3} {slow.mean/fast.mean:F1}x");
}
Console.WriteLine("PASS: all routes, bands and latency match full scans.");

// Exercise the real cable topology while crossing the 16-radio index threshold.
// A gap splits off two otherwise reachable bands. The first query after an
// edit must respect that split even before the next scheduled refresh.
{
    map.thingGrid = new ThingGrid(map);
    var manager = new DataLinkNetManager(map);
    var singleCell = new ThingDef { size = new IntVec2(1, 1) };
    void Add(int x, CompDataNode node, CompProperties_DataLinkNode props)
    {
        var box = new Building { def = singleCell, thingIDNumber = 30000+x, Position = new IntVec3(x,0,80) };
        Set(box, "mapIndexOrState", (sbyte)0);
        var power = new CompPowerTrader { parent = box };
        Set(power, "powerOnInt", true);
        node.parent = box;
        node.props = props;
        node.manager = manager;
        Set(box, "comps", new List<ThingComp> { node, power });
        map.thingGrid.ThingsListAt(box.Position).Add(box);
        manager.Register(node);
    }
    var sender = new TestSource { Owner = source };
    Add(79, sender, new CompProperties_CompDataTrader());
    CompDataTrader Radio(int x, DataLinkNodeKind kind)
    {
        var ap = new CompDataTrader();
        Add(x, ap, configs.Single(c => c.nodeKind == kind && c.WallLatencyPenalty));
        return ap;
    }
    var lowRadios = Enumerable.Range(80, 15).Select(x => Radio(x, DataLinkNodeKind.AP24)).ToList();
    var mid = Radio(96, DataLinkNodeKind.AP5);
    var high = Radio(97, DataLinkNodeKind.AP6);
    var client = new Pawn { def = mechDef, Position = new IntVec3(96,0,80) };
    var far = new IntVec3(80,0,80);
    void Expect(int nets, params DataLinkNodeKind[] bands)
    {
        var links = manager.Evaluate(client, source, mlo, null).Radios;
        if (manager.GetAllNets.Count != nets || links.Count != bands.Length ||
            bands.Where((band,i) => links[i].Kind != band).Any() ||
            manager.HasSigCoverage(source, client.Position, far) != (bands.Length > 0) ||
            manager.HasSigCoverage(client, client.Position, far))
            throw new Exception($"Topology mismatch: expected {nets} networks, bands {string.Join(",", bands)}");
    }
    const DataLinkNodeKind lowBand = DataLinkNodeKind.AP24, midBand = DataLinkNodeKind.AP5, highBand = DataLinkNodeKind.AP6;
    Expect(2, lowBand);
    var bridge = new CompDataNode();
    Add(95, bridge, new CompProperties_DataLinkNode());
    Expect(1, lowBand, midBand, highBand);
    Set(high.parent.GetComp<CompPowerTrader>(), "powerOnInt", false);
    Expect(1, lowBand, midBand);
    Set(mid.parent.GetComp<CompPowerTrader>(), "powerOnInt", false);
    Expect(1, lowBand);
    foreach (var ap in lowRadios) Set(ap.parent.GetComp<CompPowerTrader>(), "powerOnInt", false);
    Expect(1);
    foreach (var ap in lowRadios) Set(ap.parent.GetComp<CompPowerTrader>(), "powerOnInt", true);
    Set(high.parent.GetComp<CompPowerTrader>(), "powerOnInt", true);
    Set(mid.parent.GetComp<CompPowerTrader>(), "powerOnInt", true);
    manager.Unregister(bridge);
    Expect(2, lowBand);
    manager.Register(bridge);
    Expect(1, lowBand, midBand, highBand);
    manager.Unregister(mid);
    manager.Unregister(bridge);
    Expect(2, lowBand);
    manager.Register(bridge);
    manager.Register(mid);
    Expect(1, lowBand, midBand, highBand);
    sender.Online = false;
    Expect(1);
    sender.Online = true;
    Expect(1, lowBand, midBand, highBand);
    Console.WriteLine("PASS: network split/rejoin, batched removals, overseer isolation, MLO power loss and recovery.");
}

// Check developer controls using per-instance comps and the real roof grid.
game.InitData = new GameInitData { playerFaction = Blank<Faction>() };
game.InitData.playerFaction.def = new FactionDef();
game.tickManager = Blank<TickManager>();
var ui = new Harmony("dongyu.dms2.networkchecks");
ui.Patch(AccessTools.PropertyGetter(typeof(Find), nameof(Find.Selector)),
    prefix: new HarmonyMethod(typeof(HeadlessSelection), nameof(HeadlessSelection.GetSelector)));
map.roofGrid = new RoofGrid(map);
map.designationManager = Blank<DesignationManager>();
Set(map.designationManager, "thingDesignations", new Dictionary<Thing,List<Designation>>());
map.events = new MapEvents(map);
map.listerThings = new ListerThings(ListerThingsUse.Global);
var roofs = (RoofDef[])AccessTools.Field(typeof(RoofGrid), "roofGrid").GetValue(map.roofGrid);
var defs = XDocument.Load("Defs/DMS2_MechMaintenance.xml").Root.Elements("ThingDef").ToList();
var types = defs.Where(d => ((string)d.Element("defName"))?.StartsWith("DMS2_MechMaintenanceCabinet") == true).ToList();
if (types.Count != 6) throw new Exception("Expected six cabinets");
var rowTextures = new HashSet<string>();
foreach (var xml in types)
{
    var basis = defs.Single(d => (string)d.Attribute("Name") == (string)xml.Attribute("ParentName"));
    var type = (string)xml.Element("thingClass") ?? typeof(Building_MechMaintenanceCabinet).FullName;
    var cabinet = (Building_MechMaintenanceCabinet)Activator.CreateInstance(typeof(Building_MechMaintenanceCabinet).Assembly.GetType(type, true));
    cabinet.def = new ThingDef {
        size = IntVec2.FromString((string)xml.Element("size") ?? "(1,1)"),
        multipleInteractionCellOffsets = xml.Element("multipleInteractionCellOffsets")?.Elements("li")
            .Select(li => IntVec3.FromString(li.Value)).ToList()
    };
    cabinet.Position = new IntVec3(10,0,10);
    Set(cabinet, "mapIndexOrState", (sbyte)0);
    Set(cabinet, "factionInt", game.InitData.playerFaction);
    var tank = new CompCabinetLauncher { parent = cabinet };
    var mods = new CompBuildingModifications { parent = cabinet };
    Set(cabinet, "comps", new List<ThingComp> { mods, tank });
    tank.Initialize(new CompProperties_CabinetLauncher());
    var launch = new BuildingModificationDef { onMaintenanceCabinets = true, enablesLaunch = true };
    if (cabinet is Building_MaintenanceCabinetRow row)
    {
        var graphics = xml.Element("graphicData");
        string texture = (string)graphics.Element("texPath");
        if (!rowTextures.Add(texture) || !texture.EndsWith("Row", StringComparison.Ordinal) ||
            !File.Exists($"Textures/{xml.Element("uiIconPath").Value}.png"))
            throw new Exception($"Missing row artwork or icon for {type}");
        foreach (string view in new[] { "north", "east", "south", "west" })
        foreach (string layer in new[] { "", "_Front" })
        {
            string png = $"Textures/{texture}{layer}_{view}.png";
            if (!File.Exists(png)) throw new Exception($"Missing row texture {png}");
        }
        var comps = xml.Element("comps") ?? basis.Element("comps");
        int capacity = row.Capacity;
        if ((int)comps.Descendants("maxAssignedPawnsCount").Single() != capacity ||
            (int)comps.Descendants("basePowerConsumption").Single() != capacity*50 ||
            row.def.size.z != capacity * row.def.size.x) throw new Exception("Wrong slot count, size or idle power");
        var bays = (Array)AccessTools.Field(typeof(Building_MechMaintenanceCabinet), "bays").GetValue(row);
        for (int i = 0; i < capacity; i++)
        {
            var pawn = new Pawn { def = mechDef, thingIDNumber = 7000+i };
            Set(bays.GetValue(i), "owner", pawn);
            if (!row.GetDirectlyHeldThings().TryAdd(pawn)) throw new Exception("Cannot fill all bays");
        }
        foreach (var rotation in new[] { Rot4.North, Rot4.East, Rot4.South, Rot4.West })
        {
            Set(row, "rotationInt", rotation);
            var rect = row.OccupiedRect();
            var doors = ThingUtility.InteractionCellsWhenAt(row.def, row.Position, rotation, map).ToHashSet();
            for (int i = 0; i < capacity; i++)
            {
                var door = row.SpotAt(i);
                if (!doors.Remove(door) || rect.Contains(door) || !rect.Contains(door + row.CabinetFacing.FacingCell))
                    throw new Exception($"Bad entrance for {type} {rotation} bay {i}");
                var bayCenter = row.BayDrawCenter(i, row.DrawPos);
                if (!rect.Contains(bayCenter.ToIntVec3()) || !rect.Contains(row.Position + row.BayOffset(i)) ||
                    row.OccupantUnderMouse(bayCenter) != row.OwnerAt(i))
                    throw new Exception($"Bad position or selection for {type} {rotation} bay {i}");
                if (row is Building_WideCabinetRow)
                {
                    float lift = row.def.size.x == 3 ? .35f : .12f;
                    float pad = rotation.IsHorizontal ? bayCenter.x : bayCenter.z - lift;
                    float start = rotation.IsHorizontal ? rect.minX : rect.maxZ + 1;
                    float step = rotation.IsHorizontal ? row.def.size.x : -row.def.size.x;
                    float doorCenter = (rotation.IsHorizontal ? door.x : door.z) + .5f;
                    if (Math.Abs(pad - (start + (i + .5f) * step)) > .001f || Math.Abs(pad - doorCenter) > .501f)
                        throw new Exception($"Misaligned bay {type} {rotation} {i}");
                }
            }
            if (doors.Count != 0) throw new Exception("Extra door");
        }
    }
    HeadlessSelection.Select(cabinet);
    prefs.devMode = false;
    BuildingDebugWindow.SetFuel(tank, 100);
    if (tank.Fuel != 0) throw new Exception("Fuel preset active in normal mode");
    if (mods.DebugSetInstalled(launch,true) || mods.CompGetGizmosExtra().Any())
        throw new Exception("Dev actions visible or active in normal mode");
    prefs.devMode = true;
    if (mods.CompGetGizmosExtra().Single() is not Command_Action { action: not null })
        throw new Exception("Missing cabinet command");
    if (mods.DebugSetInstalled(new BuildingModificationDef { onMechChargers = true },true))
        throw new Exception("Unsupported module installed");
    int center = map.cellIndices.CellToIndex(cabinet.Position);
    roofs[center] = new RoofDef();
    if (mods.DebugSetInstalled(launch,true) || mods.Desired(launch)) throw new Exception("Roof bypass");
    roofs[center] = null;
    if (!mods.DebugSetInstalled(launch,true) || !mods.Desired(launch) || !tank.Props.showFuelGizmo)
        throw new Exception("Direct install failed");
    BuildingDebugWindow.SetFuel(tank, 100);
    if (tank.Fuel != 100) throw new Exception("Full tank preset failed");
    BuildingDebugWindow.SetFuel(tank, 20);
    if (tank.Fuel != 20) throw new Exception("Single launch preset failed");
    if (!mods.DebugSetInstalled(launch,false) || mods.Desired(launch) || tank.Props.showFuelGizmo ||
        mods.PendingUninstall() != null) throw new Exception("Direct removal left UI or pending work");
}
Console.WriteLine("PASS: developer mode, compatibility, roof, install, fuel and removal on all six cabinet types, bay selection and all rotations.");
foreach (bool relay in new[] { false, true })
{
    Building station = new() { def = new ThingDef() };
    Set(station, "mapIndexOrState", (sbyte)0);
    Set(station, "factionInt", game.InitData.playerFaction);
    var power = new CompPowerTrader { parent = station, props = new CompProperties_Power() };
    Set(power.props, "basePowerConsumption", relay ? 80f : 50f);
    Set(power, "powerOnInt", true);
    CompOrbitalTransmitter antenna = relay ? new CompAsteroidRelay() : new CompOrbitalAntenna();
    antenna.parent = station;
    antenna.props = relay ? new CompProperties_AsteroidRelay { activePowerConsumption = 800 } :
        new CompProperties_OrbitalAntenna { activePowerConsumption = 700 };
    var mods = new CompBuildingModifications { parent = station };
    Set(station, "comps", new List<ThingComp> { power, antenna, mods });
    HeadlessSelection.Select(station);
    prefs.devMode = false;
    antenna.DebugSetTransmitting(true);
    if (power.powerOutputInt != 0 || mods.CompGetGizmosExtra().Any())
        throw new Exception("Transmitter diagnostics active in normal mode");
    prefs.devMode = true;
    if (mods.CompGetGizmosExtra().Count() != 1) throw new Exception("Missing transmitter command");
    antenna.DebugSetTransmitting(true);
    if (power.powerOutputInt != (relay ? -800 : -700)) throw new Exception("Active draw");
    antenna.DebugSetTransmitting(false);
    if (power.powerOutputInt != (relay ? -80 : -50)) throw new Exception("Standby draw");
}
var terminal = new Building_MaintenanceTerminal { def = new ThingDef() };
Set(terminal, "mapIndexOrState", (sbyte)0);
Set(terminal, "factionInt", game.InitData.playerFaction);
HeadlessSelection.Select(terminal);
var terminalParts = new List<ThingComp> { new CompMaintenancePort { parent = terminal },
    new CompBuildingModifications { parent = terminal } };
Set(terminal, "comps", terminalParts);
if (terminalParts.SelectMany(c => c.CompGetGizmosExtra()).Count() != 1)
    throw new Exception("Duplicate or missing terminal command");
Console.WriteLine("PASS: one terminal command, antenna and relay test power cycles.");

static class HeadlessSelection
{
    private static readonly Selector CurrentSelection = new();
    public static void Select(Thing thing)
    {
        CurrentSelection.SelectedObjects.Clear();
        CurrentSelection.SelectedObjects.Add(thing);
    }
    public static bool GetSelector(ref Selector __result)
    {
        __result = CurrentSelection;
        return false;
    }
}

sealed class TestSource : CompDataTrader
{
    public Pawn Owner;
    public bool Online = true;
    public override bool IsPowered => Online;
    public override bool ProvidesSignalFor(Pawn overseer) => Owner == null || overseer == Owner;
}
