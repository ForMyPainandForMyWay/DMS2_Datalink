using RimWorld;
using Verse;
using Verse.AI;
using UnityEngine;

namespace DMS2_Datalink;

public enum DataLinkNodeKind
{
    Cable,
    Console,
    AP24,
    AP5,
    AP6,
    UplinkAntenna,  // 上行天线
    Television,  // 巨屏电视
}

public class CompProperties_DataLinkNode : CompProperties
{
    public DataLinkNodeKind nodeKind = DataLinkNodeKind.Cable;

    public CompProperties_DataLinkNode()
    {
        compClass = typeof(CompDataNode);
    }
}

public class CompProperties_CompDataTrader : CompProperties_DataLinkNode
{
    public int RadioRange = 10;  // 接入端点的无限电广播范围
    public float ExtraPowerPerLink = 10;  // 每个连接增加的功耗
    public int LatencyLevel = 1;  // 通信延迟DeBuff水平,越高debuff越强
    public bool WallLatencyPenalty = true;  // 延迟判定是否计入路径上穿过的墙的数量
    
    public CompProperties_CompDataTrader()
    {
    nodeKind = DataLinkNodeKind.Console; 
    compClass = typeof(CompDataTrader);
    }
}

// 数据链路网络成员基类
public class CompDataNode : ThingComp
{
    public DataLinkNetManager manager;
    public DataNet dataNet;  // 连接到的数据网络
    
    // 获取节点类型
    public DataLinkNodeKind Kind => ((CompProperties_DataLinkNode)props).nodeKind;
    // 是否线缆性
    public bool IsConn => Kind is DataLinkNodeKind.Cable or 
        DataLinkNodeKind.Television or 
        DataLinkNodeKind.UplinkAntenna;
    
    // 检测是否通电
    public bool IsPowered
    {
        get{
            CompPowerTrader powerComp = parent.GetComp<CompPowerTrader>();
            return powerComp != null && powerComp.PowerOn;
        }
    }
    
    
    // 向manager注册节点
    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        if (parent is not Building || parent is Frame) return;
        // if (!respawningAfterLoad) RemoveCables();  // 建筑压住同网管道时先把管道拆掉
        manager = parent.Map.GetComponent<DataLinkNetManager>();
        manager?.Register(this);
    }
    
    
    // 向地图注销节点
    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        manager?.Unregister(this);
        manager = null;
        base.PostDeSpawn(map, mode);
    }
    
    
    // 选中时绘制网络线路
    //public override void PostDrawExtraSelectionOverlays()
    //{
    //    base.PostDrawExtraSelectionOverlays();
    //    DataLinkNetManager manager =  parent.Map.GetComponent<DataLinkNetManager>();
    //    manager.DrawNet();
    //}
    
    public void CompPrintForDataGrid(SectionLayer layer)
    {
        DataLinkOverlayRenderer.Print(layer, this);
    }
}


// 数据链路信号设施
public class CompDataTrader : CompDataNode
{
    // 广播范围
    public int RadioRange => ((CompProperties_CompDataTrader)props).RadioRange;
    // 额外功耗
    public float ExtraPowerPerLink => ((CompProperties_CompDataTrader)props).ExtraPowerPerLink;
    // 延迟水平
    public int LatencyLevel => ((CompProperties_CompDataTrader)props).LatencyLevel;
    // 延迟判定是否计入穿墙数量
    public bool WallLatencyPenalty => ((CompProperties_CompDataTrader)props).WallLatencyPenalty;
    public int ActiveLinkCount = 0;

    public override string CompInspectStringExtra()
    {
        if (manager == null) return null;
        if (dataNet == null) return $"数据链节点：{Kind}，未接入网络";

        string re = $"数据链节点：{Kind}，已接入网络";
        if (Kind != DataLinkNodeKind.Console)
        {
            re += $"\n已连接机兵：{ActiveLinkCount}";
            re += $"\n额外耗电：{ActiveLinkCount * ExtraPowerPerLink:0.#} W";
        }
        return re;
    }

    
    // 绘制广播范围
    public override void PostDrawExtraSelectionOverlays()
    {
        base.PostDrawExtraSelectionOverlays();
        if (Kind == DataLinkNodeKind.Cable || 
            Kind == DataLinkNodeKind.Console || 
            RadioRange <= 0 || 
            !parent.Spawned || 
            parent.Map != Find.CurrentMap) return;
        
        // bool active = IsPowered && dataNet != null && dataNet.HasPoweredSig;
        // Color color = active ? Color.green : Color.red;  // 绿圈表示通电且子网有信号，红圈表示没有
        Color color = Color.white;
        if (!IsPowered) color = Color.yellow;  // 黄圈表示没电
        else if (dataNet ==  null) color = Color.gray;  // 灰圈表示没联网
        else if (!dataNet.Hasig) color = Color.blue;  // 蓝圈表示网络没信号发射设施
        else color = Color.green;  // 网络接入信号发射设施
        GenDraw.DrawRadiusRing(parent.Position, RadioRange, color);
    }
    
    
    // 计算功耗
    public void UpdatePowerDraw()
    {
        CompPowerTrader power = parent.GetComp<CompPowerTrader>();
        if (power == null) return;
        power.PowerOutput = -(power.Props.PowerConsumption +
                              ActiveLinkCount * ExtraPowerPerLink);
    }

    
    // 检查监管者是否在这台设备接入网络
    public bool IsWorkedBy(Pawn pawn)
    {
        Job job = pawn.CurJob;
        return job != null && job.def == DataLinkDefOf.DMS2_UseDataConsole &&
               job.targetA.Thing == parent;
    }
}
