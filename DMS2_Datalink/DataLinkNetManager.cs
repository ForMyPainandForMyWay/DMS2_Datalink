using System.Collections.Generic;
using Verse;

namespace DMS2_Datalink;

public class DataLinkNetManager : MapComponent
{
    private List<DataNet> allNets = new List<DataNet>(); // 管理地图所有子网

    public List<DataNet> GetAllNets => allNets; // 获取所有的子网

    public DataLinkNetManager(Map map) : base(map) { }

    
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
                    !foundNets.Contains(other.dataNet)) continue;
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
    }

    
    // 地图注销节点
    public void Unregister(CompDataNode node)
    {
        // 这里要考虑拆除子网的情况
        DataNet oldNet = node.dataNet;
        if (oldNet == null) return;
        
        oldNet.UnRegisterNode(node);
        RebuildAllNets();  // 这里简单起见直接重新组网
    }
    
    
    // 查询是否处于信号覆盖区
    public bool HasSigCoverage(Pawn pawn)
    {
        if (pawn == null || !pawn.Spawned || pawn.Map != map) return false;
        foreach (var net in allNets)
        {
            if (!net.HasPoweredSig) continue;
            foreach (CompDataTrader radio in net.Radios)
            {
                if (!radio.IsPowered) continue;
                if (radio.parent.Position.InHorDistOf(pawn.Position, radio.RadioRange)) return true;
            }
        }
        return false;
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
                        if (!things.Contains(t))
                            things.Add(t);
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
}