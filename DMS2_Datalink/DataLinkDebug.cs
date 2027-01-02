using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using LudeonTK;
using RimWorld;
using Verse;
using RimWorld.Planet;

namespace DMS2_Datalink;

// Owned by one map. Never saved, and only allocated on explicit request.
internal sealed class LinkRefreshProfile
{
    private readonly double[] samples = new double[60];
    private long allocated;
    private int count;

    internal void Sample(DataLinkNetManager manager)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        manager.RebuildLinks();
        samples[count++] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        allocated += GC.GetAllocatedBytesForCurrentThread() - before;
        if (count == samples.Length) Finish(manager);
    }

    internal void Finish(DataLinkNetManager manager)
    {
        manager.DebugProfile = null;
        if (count == 0)
        {
            Messages.Message("DMS2 已取消采样", MessageTypeDefOf.NeutralEvent, false);
            return;
        }
        Array.Sort(samples, 0, count);
        double mean = samples.Take(count).Average();
        double p95 = samples[(int)Math.Ceiling(count * .95) - 1];
        string result = $"DMS2 链路刷新 {count} 次  平均 {mean:F3} ms  P95 {p95:F3} ms  峰值 {samples[count-1]:F3} ms  平均分配 {allocated/count} B";
        Log.Message(result + "\n" + DataLinkDebug.Summary(manager));
        Messages.Message(result, MessageTypeDefOf.NeutralEvent, false);
    }
}

internal static class DataLinkDebug
{
    private const string Category = "失能机关 - 战备";
    private const AllowedGameStates OnMap = AllowedGameStates.PlayingOnMap;
    private static DataLinkNetManager Manager => Find.CurrentMap.GetComponent<DataLinkNetManager>();

    private static void Report(string text)
    {
        Log.Message($"[DMS2] {text}");
        Find.WindowStack.Add(new Dialog_MessageBox(text, title: Category));
    }

    internal static string Summary(DataLinkNetManager manager)
    {
        var nets = manager.GetAllNets;
        var pawns = manager.map.mapPawns.SpawnedColonyMechs;
        var radios = nets.SelectMany(n => n.Radios).ToList();
        var active = manager.ActiveLinks.Values;
        return $"地图 {manager.map.uniqueID}  tick {Find.TickManager.TicksGame}\n" +
            $"子网 {nets.Count}  节点 {nets.Sum(n => n.Nodes.Count)}  信号源 {nets.Sum(n => n.Signal.Count)}\n" +
            $"机兵 {pawns.Count}  已征召 {pawns.Count(p => p.Drafted)}  已装适配器 {pawns.Count(DataLinkNetManager.HasNetworkAdapter)}\n" +
            $"单频 {active.Count(l => l.Count == 1)}  MLO 多频 {active.Count(l => l.Count > 1)}  轨道 {active.Count(l => l.Count == 0)}\n" +
            $"AP 在线 {radios.Count(r => r.IsPowered)}/{radios.Count}  占用链路 {radios.Sum(r => r.ActiveLinkCount)}";
    }

    [DebugAction(Category, "网络概况", allowedGameStates = OnMap)]
    private static void Status() => Report(Summary(Manager));

    [DebugAction(Category, "立即刷新链路", allowedGameStates = OnMap)]
    private static void Refresh()
    {
        var manager = Manager;
        manager.RefreshNow();
        Report(Summary(manager));
    }

    [DebugAction(Category, "采样 60 次链路刷新或提前结束", allowedGameStates = OnMap)]
    private static void Profile()
    {
        var manager = Manager;
        if (manager.DebugProfile != null) manager.DebugProfile.Finish(manager);
        else
        {
            manager.DebugProfile = new LinkRefreshProfile();
            Messages.Message("DMS2 采样已开始，运行游戏 600 tick 后自动报告", MessageTypeDefOf.NeutralEvent, false);
        }
    }

    [DebugAction(Category, "检查选中机兵或维护柜", allowedGameStates = OnMap)]
    private static void Inspect()
    {
        var text = new StringBuilder();
        switch (Find.Selector.SingleSelectedThing)
        {
            case Pawn { Spawned: true, IsColonyMech: true } pawn:
                InspectPawn(pawn, text);
                break;
            case Building_MechMaintenanceCabinet cabinet:
                text.AppendLine($"{cabinet.LabelCap}  运转 {cabinet.Operational}");
                for (int i = 0; i < cabinet.Capacity; i++)
                {
                    text.AppendLine($"{i+1} 号位  入口 {cabinet.SpotAt(i)}");
                    if (cabinet.OccupantAt(i) is Pawn held) text.AppendLine($"{held.LabelShortCap} 已驻屯");
                    else if (cabinet.OwnerAt(i) is Pawn owner && owner.Spawned) InspectPawn(owner, text);
                    else text.AppendLine(cabinet.OwnerAt(i) == null ? "未分配" : "机兵不在地图上");
                }
                break;
            default:
                Messages.Message("请单选一台机兵或一个维护柜", MessageTypeDefOf.RejectInput, false);
                return;
        }
        Report(text.ToString());
    }

    private static void InspectPawn(Pawn pawn, StringBuilder text)
    {
        var overseer = pawn.GetOverseer();
        var mode = overseer?.mechanitor?.GetControlGroup(pawn)?.WorkMode;
        var cabinet = MechMaintenanceUtility.AssignedCabinet(pawn);
        bool auto = MechMaintenanceUtility.AutoMaintenance(pawn);
        text.AppendLine($"{pawn.LabelShortCap}  控制组 {mode?.label ?? "无"}  当前任务 {pawn.CurJobDef?.defName ?? "无"}");
        text.AppendLine($"自动维护 {auto}  征召 {pawn.Drafted}  倒地 {pawn.Downed}  精神异常 {pawn.InMentalState}  编队 {pawn.IsFormingCaravan()}");
        if (cabinet != null)
        {
            var report = cabinet.CanReturn(pawn);
            text.AppendLine($"绑定 {cabinet.LabelCap}  入口 {cabinet.SpotAt(cabinet.BayOf(pawn))}  {(report.Accepted ? "可手动返回" : report.Reason)}");
        }
        else text.AppendLine(MechMaintenanceUtility.FindCabinet(pawn) == null ? "未绑定，无可用机位" : "未绑定，有可用机位");
        var adapter = DataLinkNetManager.GetNetworkAdapter(pawn);
        text.AppendLine($"适配器 {adapter?.def.label ?? "无"}  监管者 {DataLinkNetManager.CommandSourceThing(overseer)?.LabelShortCap.ToString() ?? "无"}");
        if (overseer?.mechanitor == null || !pawn.Drafted) return;
        if (DataLinkNetManager.DirectRange(pawn)) { text.AppendLine("直接指挥"); return; }
        if (adapter?.Part == null) return;
        var world = Find.World?.GetComponent<OrbitalRelayWorld>();
        var route = pawn.Map.GetComponent<DataLinkNetManager>().Evaluate(pawn, overseer, adapter, world);
        if (route.Orbital != null) text.AppendLine($"轨道 {route.Orbital.defName}  延迟 {route.Severity}");
        else if (route.Radios.Count > 0) Describe(route.Radios, text);
        else text.AppendLine(("DMS2_Link_" + ITab_MechLink.Diagnose(pawn, overseer, route.Net, world)).Translate());
    }

    private static void Describe(RadioLinks links, StringBuilder text)
    {
        text.Append($"延迟 {links.Severity}");
        for (int i = 0; i < links.Count; i++)
            text.Append($"  {links[i].Kind} #{links[i].parent.thingIDNumber}");
        text.AppendLine();
    }

    [DebugAction(Category, "点选位置检查 AP 覆盖", actionType = DebugActionType.ToolMap, allowedGameStates = OnMap)]
    private static void Probe()
    {
        var manager = Manager;
        var cell = UI.MouseCell();
        if (!cell.InBounds(manager.map)) return;
        var text = new StringBuilder($"位置 {cell}  仅检查无线覆盖\n");
        int found = 0;
        var nets = manager.GetAllNets;
        for (int i = 0; i < nets.Count; i++)
        {
            var links = manager.SelectRadios(nets[i], cell, true);
            if (links.Count == 0) continue;
            found++;
            text.Append($"子网 #{i+1}  单频 ");
            Describe(manager.SelectRadios(nets[i], cell, false), text);
            text.Append("MLO  ");
            Describe(links, text);
        }
        if (found == 0) text.Append("无在线 AP 覆盖");
        Report(text.ToString());
    }

    [DebugAction(Category, "模拟 1000 个无线接入点位", allowedGameStates = OnMap)]
    private static void Simulate()
    {
        var manager = Manager;
        var nets = manager.GetAllNets;
        var selected = Find.Selector.SingleSelectedThing?.TryGetComp<CompDataNode>()?.dataNet;
        var net = selected ?? nets.MaxBy(n => n.Radios.Count);
        SimulateNetwork(manager, net);
    }

    internal static void SimulateNetwork(DataLinkNetManager manager, DataNet net)
    {
        if (net == null || net.Radios.Count == 0)
        {
            Messages.Message("当前子网没有 AP", MessageTypeDefOf.RejectInput, false);
            return;
        }
        // Use a private RNG so a debug probe cannot change game randomness.
        var random = new System.Random(7401);
        var cells = new IntVec3[1000];
        for (int i = 0; i < cells.Length; i++)
        {
            var ap = net.Radios[random.Next(net.Radios.Count)];
            int r = ap.RadioRange;
            cells[i] = new IntVec3(Math.Clamp(ap.parent.Position.x + random.Next(-r, r+1), 0, manager.map.Size.x-1),
                0, Math.Clamp(ap.parent.Position.z + random.Next(-r, r+1), 0, manager.map.Size.z-1));
        }
        Report(Benchmark(manager, net, cells));
    }

    internal static string Benchmark(DataLinkNetManager manager, DataNet net, IntVec3[] cells)
    {
        int hits = 0, multi = 0;
        for (int i = 0; i < 32; i++) manager.SelectRadios(net, cells[i % cells.Length], (i & 1) != 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < cells.Length; i++)
        {
            var links = manager.SelectRadios(net, cells[i], (i & 1) != 0);
            if (links.Count > 0) hits++;
            if (links.Count > 1) multi++;
        }
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        return $"子网 #{manager.GetAllNets.IndexOf(net)+1}  AP {net.Radios.Count}\n" +
            $"无线选路 {cells.Length} 次  单频与 MLO 各半\n覆盖 {hits}  多频 {multi}\n耗时 {ms:F3} ms  分配 {bytes} B";
    }
}
