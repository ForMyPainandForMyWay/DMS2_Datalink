using System.Collections.Generic;
using Fortified;
using Verse;

namespace DMS2_Datalink;

public class DataNet
{
    public DataLinkNetManager manager;

    public List<CompDataNode> connectors = new List<CompDataNode>();  // 子网物理线缆等
    
    public List<CompDataTrader> Signal = new List<CompDataTrader>();  // 子网信号源设施
    public bool Hasig = false;  // 子网是否接入数据源的缓存
    
    public List<CompDataTrader> Radios = new List<CompDataTrader>();  // 子网无线设施
    public int RadioCount = 0;  // 子网无线设施数量

    // 是否有通电的监管者信号源
    public bool HasPoweredSigFor(Pawn overseer)
    {
        if (overseer == null || !Hasig) return false;
        Thing overseerThing = overseer.GetOverseerThing();
        foreach (var sig in Signal)
        {
            if (!sig.parent.Spawned || !sig.IsPowered) continue;
            // 常规监管者接入数据控制台
            if (sig.IsWorkedBy(overseer)) return true;
            // 中央司令核心在线(考虑到目前只有司令核心加了CompDataTrader，目前还不会误判其他指挥中枢)
            if (overseerThing != null && sig.parent == overseerThing) return true;
            // 下面这段是用来指定司令核心的，当出现其他指挥中枢时使用
            /*
            if (overseerThing != null &&
                overseerThing.def.defName == "DMS_GestaltEngine" &&
                sig.parent == overseerThing)
                return true;
            */
        }
        return false;
    }
    
    public DataNet(DataLinkNetManager manager)
    {
        this.manager = manager;
    }

    // 将节点加入到当前网络
    public void RegisterNode(CompDataNode node)
    {
        node.dataNet = this;
        if (node.IsConn)
        {
            if (!connectors.Contains(node)) connectors.Add(node);
        }
        else if (node is CompDataTrader trader)
        {
            if (trader.Kind == DataLinkNodeKind.Console)
            {
                if (!Signal.Contains(trader))
                {
                    Signal.Add(trader);
                    Hasig = true;
                }
            }
            else
            {
                if (!Radios.Contains(trader))
                {
                    Radios.Add(trader);
                    RadioCount++;
                }
            }
        }
    }

    // 将节点从当前网络删除
    public void UnRegisterNode(CompDataNode node)
    {
        if (node.IsConn) connectors.Remove(node);
        else if(node is CompDataTrader trader)
        {
            if (trader.Kind == DataLinkNodeKind.Console)
            {
                Signal.Remove(trader);
                Hasig = Signal.Count > 0;
            }
            else
            {
                Radios.Remove(trader);
                RadioCount--;
            }
        }
        if (node.dataNet == this) node.dataNet = null;
    }


    // 合并两个子网
    public void Merge(DataNet net)
    {
        // 将另一个子网合并到当前子网
        if (net == null || net == this) return;
        foreach (var node in net.connectors)
        {
            if (!connectors.Contains(node)) connectors.Add(node);
            node.dataNet = this;
        }
        foreach (var sig in net.Signal)
        {
            if (!Signal.Contains(sig)) Signal.Add(sig);
            sig.dataNet = this;
        }
        foreach (var radio in net.Radios)
        {
            if (!Radios.Contains(radio)) Radios.Add(radio);
            radio.dataNet = this;
        }
        Hasig = Signal.Count > 0;
        RadioCount = Radios.Count;
        // 由manager删除该子网
    }

    
    internal bool HasPoweredUplinkAntenna => connectors.Exists(static node =>
        node.Kind == DataLinkNodeKind.UplinkAntenna && node.parent.Spawned && node.IsPowered);

    // 查询子网是否支持上行链路
    public bool CanUpLinkFor(Pawn overseer, bool requiresTelevision)
    {
        return HasPoweredSigFor(overseer) && HasPoweredUplinkAntenna &&
               (!requiresTelevision || connectors.Exists(static node =>
                   node.Kind == DataLinkNodeKind.Television && node.parent.Spawned && node.IsPowered));
    }
}
