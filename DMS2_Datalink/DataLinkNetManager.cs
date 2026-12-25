using System.Collections.Generic;
using Fortified;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

public class DataLinkNetManager : MapComponent
{
    private List<DataNet> allNets = new List<DataNet>(); // 管理地图所有子网
    public List<DataNet> GetAllNets => allNets; // 获取所有的子网
    // 管理机兵与所连接入点的连接
    private readonly Dictionary<Pawn, List<CompDataTrader>> mechLinks = new Dictionary<Pawn, List<CompDataTrader>>();
    private const int LinkCheckInterval = 10;  // 连接重建间隔
    private static readonly Color NetworkRangeColor = new Color(0.25f, 0.65f, 1f, 1f);
    private readonly HashSet<int> drawnNetworkRadios = new HashSet<int>();

    public DataLinkNetManager(Map map) : base(map) { }
    private bool overlayActive;
    
    // 创建子网并加入all net
    public DataNet MakeNet()
    {
        DataNet net = new DataNet(this);
        allNets.Add(net);
        return net;
    }

    
    // 删除子网
    private void DeleteNet(DataNet net)
    {
        net.manager = null;
        if (allNets.Contains(net)) allNets.Remove(net);
    }
    

    // 地图登记节点
    public void Register(CompDataNode node)
    {
        if (!node.NetworkEligible) return;

        // 寻找相邻位置的设施
        var things = findNeighbourNode(node.parent);
        var foundNets = new List<DataNet>(); // 相邻子网
        // 收集相邻子网
        foreach (var thing in things)
        {
            if (thing is not ThingWithComps twc) continue;
            foreach (CompDataNode other in twc.GetComps<CompDataNode>())
            {
                if (other == node ||
                    other.manager != this ||
                    other.dataNet == null ||
                    foundNets.Contains(other.dataNet)) continue;
                foundNets.Add(other.dataNet);
            }
        }
        // 根据子网数量决定接入方式
        if (foundNets.Count == 0)
        {
            // 创建新的子网,加入all并加入node
            DataNet newNet = MakeNet();
            newNet.RegisterNode(node);
        }
        else if (foundNets.Count == 1)
        {
            foundNets[0].RegisterNode(node); // 加入现有网
        }
        else
        {
            foundNets[0].RegisterNode(node); // 加入第一张
            for (int i = 1; i < foundNets.Count; i++){
                foundNets[0].Merge(foundNets[i]); // 合并其余网
                DeleteNet(foundNets[i]); // 删除被合并的子网
            }
        }
        MarkOverlayDirty(node.parent);  // 注销时所有节点都会自动重新注册,进而也就会自动执行这一句
    }

    
    // 地图注销节点
    public void Unregister(CompDataNode node)
    {
        // 这里要考虑拆除子网的情况
        DataNet oldNet = node.dataNet;
        if (oldNet == null) return;
        
        oldNet.UnRegisterNode(node);
        MarkOverlayDirty(node.parent);
        RebuildAllNets();  // 这里简单起见直接重新组网
    }
    
    
    // 查询机兵是否已连接到某个网络，并且目的地是否处于网络信号覆盖区
    public bool HasSigCoverage(Pawn mech, IntVec3 targetPos)
    {
        if (mech == null || !mech.Spawned || mech.Map != map ||
            !mechLinks.TryGetValue(mech, out List<CompDataTrader> links) ||
            links == null || links.Count == 0) return false;

        Pawn overseer = mech.GetOverseer();
        if (overseer == null) return false;

        foreach (CompDataTrader ap in links)
        {
            DataNet net = ap.dataNet;
            if (net == null || !net.HasPoweredSigFor(overseer)) continue;
            foreach (var radio in net.Radios)
            {
                if (!radio.IsPowered || radio.RadioRange <= 0) continue;
                if (radio.parent.Position.InHorDistOf(targetPos, radio.RadioRange))
                    return true;
            }
        }
        return false;
    }
    
    
    // 查询机兵目标位置是否在某个端点范围内，不要求机兵当前已接入
    public bool TargetInCoverage(Pawn overseer, IntVec3 targetPos)
    {
        if (overseer == null) return false;
        foreach (DataNet net in allNets)
        {
            if (!net.HasPoweredSigFor(overseer)) continue;
            foreach (CompDataTrader radio in net.Radios)
            {
                if (!radio.IsPowered || radio.RadioRange <= 0) continue;
                if (radio.parent.Position.InHorDistOf(targetPos, radio.RadioRange))
                    return true;
            }
        }
        return false;
    }
    
    
    private void MarkOverlayDirty(Thing thing)
    {
        if (thing == null || !thing.Spawned) return;
        foreach (IntVec3 cell in thing.OccupiedRect().ExpandedBy(1))
        {
            if (cell.InBounds(map))
            {
                map.mapDrawer.MapMeshDirty(
                    cell,
                    MapMeshFlagDefOf.PowerGrid,
                    true,
                    false);
            }
        }
    }


    // 每10tick重建连接
    public override void MapComponentTick()
    {
        base.MapComponentTick();
        if (Find.TickManager.TicksGame % LinkCheckInterval != 0) return;
        RebuildLinks();
    }

    
    // 重建接入点的连接(AI)
    private void RebuildLinks()
    {
        mechLinks.Clear();
        foreach (DataNet net in allNets)
        foreach (CompDataTrader radio in net.Radios)
            radio.ActiveLinkCount = 0;

        // SpawnedColonyMechs 返回的是内部复用列表，只读遍历，不要改动它
        var mechs = map.mapPawns.SpawnedColonyMechs;
        var relay = Find.World?.GetComponent<OrbitalRelayWorld>();
        Dictionary<Pawn, (HediffDef Def, float Severity)> orbitalLatencies = null;
        foreach (Pawn mech in mechs)
        {
            if (mech.Dead || !mech.Drafted) continue;
            // 只有安装了数据链路网络适配器的机兵才能接入数据链网络。
            Hediff adapter = GetNetworkAdapter(mech);
            if (adapter == null) continue;
            var overseer = mech.GetOverseer();
            if (overseer == null || overseer.mechanitor == null) continue;
            // 判断机兵当前是否仍在监管者指挥范围内
            // 必须跳过本模组的网络范围补丁，否则站的地方有AP信号会让这里误判为仍在直接指挥范围内，
            // 导致机兵永远不建立 mechLinks 链接。
            bool inDirectCommandRange;
            Patch_InMechanitorCommandRange.skipDataLinkExtension = true;
            try
            {
                inDirectCommandRange = MechanitorUtility.InMechanitorCommandRange(mech, mech.Position);
            }
            finally
            {
                Patch_InMechanitorCommandRange.skipDataLinkExtension = false;
            }
            if (inDirectCommandRange) continue;

            if (relay != null)
            {
                Map sourceMap = CommandSourceMap(overseer);
                OrbitalRelayLink orbitalLink = relay.GetUsableLink(mech, overseer, sourceMap, mech.Position,
                    out float severity);
                if (orbitalLink != null)
                {
                    orbitalLatencies ??= new Dictionary<Pawn, (HediffDef Def, float Severity)>();
                    orbitalLatencies.Add(mech, (orbitalLink.LatencyDef, severity));
                    continue;
                }
            }

            // 信号源只属于一张网络：MLO 的候选端点只能来自这一张网络
            DataNet signalNet = null;
            foreach (DataNet net in allNets)
            {
                if (!net.HasPoweredSigFor(overseer)) continue;
                signalNet = net; 
                break;
            }
            if (signalNet == null) continue;

            // 按有效延迟排序；MLO 可连接每种节点类型中最优的一台。
            bool supportsMlo = adapter.def == DataLinkDefOf.DMS2_DataLink_NetworkAdapter_MLO;
            var candidates = new List<CompDataTrader>();
            foreach (CompDataTrader radio in signalNet.Radios)
            {
                if (!radio.IsPowered) continue;
                if (!radio.parent.Position.InHorDistOf(mech.Position, radio.RadioRange)) continue;
                candidates.Add(radio);
            }
            if (candidates.Count == 0) continue;
            candidates.Sort((a, b) =>
            {
                int la = EffectiveLatency(a, mech.Position);
                int lb = EffectiveLatency(b, mech.Position);
                if (la != lb) return la.CompareTo(lb);
                return a.parent.Position.DistanceToSquared(mech.Position)
                    .CompareTo(b.parent.Position.DistanceToSquared(mech.Position));
            });
            var links = new List<CompDataTrader>();
            var usedKinds = new HashSet<DataLinkNodeKind>();
            foreach (CompDataTrader radio in candidates)
            {
                if (!usedKinds.Add(radio.Kind)) continue;
                links.Add(radio);
                radio.ActiveLinkCount++;
                if (!supportsMlo) break;
            }
            mechLinks[mech] = links;
        }
        foreach (DataNet net in allNets)
            foreach (CompDataTrader radio in net.Radios) radio.UpdatePowerDraw();  // 更新功耗
        // 更新延迟状态
        foreach (Pawn mech in mechs)
        {
            if (orbitalLatencies != null && orbitalLatencies.TryGetValue(mech, out var orbitalLatency))
            {
                SetLatency(mech, orbitalLatency.Def, orbitalLatency.Severity);
                continue;
            }

            if (mechLinks.TryGetValue(mech, out List<CompDataTrader> links) &&
                links != null && links.Count > 0)
            {
                CompDataTrader bestRadio = links[0];
                int best = Mathf.Min(3, EffectiveLatency(bestRadio, mech.Position));
                HediffDef latencyDef = links.Count > 1
                    ? DataLinkDefOf.DMS2_DataLink_WirelessLatency_MLO
                    : bestRadio.Kind switch
                    {
                        DataLinkNodeKind.AP24 => DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP24,
                        DataLinkNodeKind.AP5 => DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP5,
                        DataLinkNodeKind.AP6 => DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP6,
                        _ => DataLinkDefOf.DMS2_DataLink_WirelessLatency
                    };
                // 多链路聚合：每多一条链路降 1 档，最低进入 0.5 的 MLO 正向档
                SetLatency(mech, latencyDef, Mathf.Max(0.5f, best - (links.Count - 1)));
            }
            else
            {
                SetLatency(mech, null, 0f);
            }
        }
    }

    private static void SetLatency(Pawn mech, HediffDef activeDef, float severity)
    {
        HediffSet hediffSet = mech.health.hediffSet;
        BodyPartRecord adapterPart = GetNetworkAdapter(mech)?.Part;
        Hediff active = null;
        var hediffs = hediffSet.hediffs;
        for (int i = hediffs.Count - 1; i >= 0; i--)
        {
            Hediff hediff = hediffs[i];
            if (active == null && hediff.def == activeDef && adapterPart != null && hediff.Part == adapterPart)
            {
                active = hediff;
            }
            else if (hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP24 ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP5 ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP6 ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_MLO ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_SatelliteHijack ||
                     hediff.def == DataLinkDefOf.DMS2_DataLink_WirelessLatency_RelayFacility)
            {
                mech.health.RemoveHediff(hediff);
            }
        }

        if (activeDef == null || adapterPart == null) return;

        active ??= mech.health.AddHediff(activeDef, adapterPart);
        active.Severity = severity;
        active.TryGetComp<HediffComp_Disappears>()?.ResetElapsedTicks();
    }

    
    // 绘制数据网络图层(AI)
    public override void MapComponentUpdate()
    {
        base.MapComponentUpdate();
        if (Find.CurrentMap != map) return;
        bool active = false;
        foreach (object selected in Find.Selector.SelectedObjectsListForReading)
        {
            if (selected is Building building && building.Map == map &&
                building.TryGetComp<CompDataNode>() is { Kind: DataLinkNodeKind.Cable })
            {
                active = true;
                break;
            }
        }
        if (active)
        {
            DataLinkOverlayState.Activate();
            if (!overlayActive) map.mapDrawer.WholeMapChanged(MapMeshFlagDefOf.PowerGrid);
        }
        overlayActive = active;
    }
    
    
    // 绘制和接入点机兵的连接线
    public override void MapComponentDraw()
    {
        base.MapComponentDraw();
        if (Find.CurrentMap != map) return;

        DrawSelectedMechRanges();
        DrawSelectedRadioLinks();

        foreach (KeyValuePair<Pawn, List<CompDataTrader>> link in mechLinks)
        {
            Pawn mech = link.Key;
            List<CompDataTrader> links = link.Value;
            if (mech == null || mech.Dead || !mech.Spawned || mech.Map != map || !mech.Drafted) continue;
            if (!Find.Selector.IsSelected(mech)) continue;
            if (links == null) continue;
            foreach (CompDataTrader radio in links)
            {
                if (radio == null || radio.parent == null || !radio.parent.Spawned || radio.parent.Map != map) continue;
                DataLinkOverlayRenderer.DrawMechLink(mech, radio.parent);
            }
        }
    }

    // 选中接入点时，画出它当前连接的所有机兵(AI)
    private void DrawSelectedRadioLinks()
    {
        var selected = Find.Selector.SelectedObjectsListForReading;
        for (int i = 0; i < selected.Count; i++)
        {
            if (selected[i] is not Thing t) continue;
            CompDataTrader radio = t.TryGetComp<CompDataTrader>();
            if (radio == null || radio.Kind == DataLinkNodeKind.Console || radio.RadioRange <= 0) continue;
            if (radio.parent == null || !radio.parent.Spawned || radio.parent.Map != map) continue;
            foreach (KeyValuePair<Pawn, List<CompDataTrader>> link in mechLinks)
            {
                Pawn mech = link.Key;
                List<CompDataTrader> links = link.Value;
                if (mech == null || mech.Dead || !mech.Spawned || mech.Map != map || !mech.Drafted) continue;
                if (links == null || !links.Contains(radio)) continue;
                // 选中机兵时下面原有的逻辑已经会画它的全部链路
                if (Find.Selector.IsSelected(mech)) continue;
                DataLinkOverlayRenderer.DrawMechLink(mech, radio.parent);
            }
        }
    }

    // 选中已征召的机兵时，把该机兵当前可用的网络信号覆盖范围画成蓝圈(AI)
    private void DrawSelectedMechRanges()
    {
        var selectedPawns = Find.Selector.SelectedPawns;
        if (selectedPawns == null || selectedPawns.Count == 0) return;
        drawnNetworkRadios.Clear();
        for (int i = 0; i < selectedPawns.Count; i++)
        {
            Pawn mech = selectedPawns[i];
            if (mech == null || mech.Dead || !mech.Spawned || mech.Map != map ||
                !mech.IsColonyMech || !mech.Drafted) continue;
            if (!HasNetworkAdapter(mech)) continue;  // 没有适配器的机兵不处理
            Pawn overseer = mech.GetOverseer();
            if (overseer == null) continue;
            if (CommandSourceMap(overseer) != map) continue;
            // 可达性只看目标格，因此所有对该监管者有效的 AP 覆盖范围都画出来
            foreach (DataNet net in allNets)
                DrawNetRings(net, overseer);
        }
    }

    
    // 绘制可达地区的信号范围(AI)
    private void DrawNetRings(DataNet net, Pawn overseer)
    {
        if (net == null || !net.HasPoweredSigFor(overseer)) return;
        foreach (CompDataTrader radio in net.Radios)
        {
            if (radio == null || radio.parent == null || !radio.parent.Spawned || radio.parent.Map != map) continue;
            if (!radio.IsPowered || radio.RadioRange <= 0) continue;
            if (!drawnNetworkRadios.Add(radio.parent.thingIDNumber)) continue;
            GenDraw.DrawRadiusRing(radio.parent.Position, radio.RadioRange, NetworkRangeColor);
        }
    }


    // 适配器是机兵接入数据链路的硬件前提；拆除后会在下一次重建连接时自动断链。
    internal static bool HasNetworkAdapter(Pawn mech) => GetNetworkAdapter(mech) != null;

    private static Hediff GetNetworkAdapter(Pawn mech)
    {
        HediffSet hediffSet = mech?.health?.hediffSet;
        return hediffSet?.GetFirstHediffOfDef(DataLinkDefOf.DMS2_DataLink_NetworkAdapter_MLO) ??
               hediffSet?.GetFirstHediffOfDef(DataLinkDefOf.DMS2_DataLink_NetworkAdapter);
    }

    // 指挥源可能是一个 Fortified 代理监管者（dummy pawn），其 OverseerThing
    // 才是真正的指挥建筑或机兵。MapHeld / PositionHeld 会沿持有链解析，
    // 因而柜内驻屯的指挥机兵仍以维护柜所在位置作为指挥源。
    internal static Thing CommandSourceThing(Pawn overseer)
    {
        if (overseer == null) return null;
        return overseer.GetOverseerThing() ?? overseer;
    }

    // 柜内驻屯的指挥机兵没有 Spawned，MapHeld 也找不到包含它的建筑
    // （建筑的 IThingHolder.ParentHolder 并不指向 Map）。沿持有链取
    // 最近的已生成持有者，才能得到柜体所在的真实地图。
    internal static Map CommandSourceMap(Pawn overseer)
    {
        Thing source = CommandSourceThing(overseer);
        if (source == null) return null;
        if (source.Spawned) return source.Map;
        return ThingOwnerUtility.SpawnedParentOrMe(source.ParentHolder)?.Map ?? source.MapHeld;
    }


    // 寻找附近节点的things
    private List<Thing> findNeighbourNode(Thing thing)
    {
        List<Thing> things = new List<Thing>();
        // 收集节点所在矩形外圈坐标
        var adjCells = GenAdjFast.AdjacentCellsCardinal(thing);
        for (int i = 0; i < adjCells.Count; i++)
        {
            var adj = adjCells[i];
            if (adj.InBounds(map))
            {
                // 取出该位置所有的thing
                var thingsAt = map.thingGrid.ThingsListAt(adj);
                for (int j = 0; j < thingsAt.Count; j++)
                {
                    var t = thingsAt[j];
                    if (!things.Contains(t))
                        things.Add(t);
                }
            }
        }
        // 收集节点自身所在的矩形区域
        var rect = thing.OccupiedRect();
        for (var z = rect.minZ; z <= rect.maxZ; z++)
        {
            for (var x = rect.minX; x <= rect.maxX; x++)
            {
                var cell = new IntVec3(x, 0, z);
                if (cell.InBounds(map))
                {
                    var thingsAt = map.thingGrid.ThingsListAt(cell);
                    for (int i = 0; i < thingsAt.Count; i++)
                    {
                        var t = thingsAt[i];
                        if (!things.Contains(t)) things.Add(t);
                    }
                }
            }
        }
        return things;
    }

    
    // 重新组网
    private void RebuildAllNets()
    {
        var allNodes = new HashSet<CompDataNode>();

        foreach (DataNet net in allNets)
        {
            allNodes.UnionWith(net.connectors);
            allNodes.UnionWith(net.Signal);
            allNodes.UnionWith(net.Radios);
        }
        allNets.Clear();  // 清空旧网
        foreach (CompDataNode node in allNodes) node.dataNet = null;
        foreach (CompDataNode node in allNodes) Register(node);  // 所有节点重新注册组网
    }
    
    
    // 检查网络接入点是否可连接
    // private bool IsLinkUsable(CompDataTrader trader)
    // {
    //     return trader != null && trader.parent.Spawned && trader.parent.Map == map && 
    //            trader.IsPowered && trader.dataNet != null && trader.dataNet.HasPoweredSig;
    // }
    
    
    // 计算端点到机兵的墙壁数量
    private int CountWalls(IntVec3 from, IntVec3 to)
    {
        int walls = 0;
        var counted = new HashSet<Building>();
        foreach (IntVec3 cell in GenSight.PointsOnLineOfSight(from, to))
        {
            if (cell == from || cell == to) continue;
            Building edi = cell.GetEdifice(map);
            if (edi != null && edi.def.IsWall && counted.Add(edi)) walls++;
        }
        return walls;
    }

    // 端点对机兵的有效延迟：基站等不计穿墙惩罚的端点只使用自身延迟等级
    private int EffectiveLatency(CompDataTrader radio, IntVec3 mechPosition)
    {
        int latency = radio.LatencyLevel;
        if (radio.WallLatencyPenalty) latency += CountWalls(radio.parent.Position, mechPosition);
        return latency;
    }
}
