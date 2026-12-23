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
    public int MaxLinks = 0;  // 接入端点的最大链路数量
    public float ExtraPowerPerLink = 10;  // 每个连接增加的功耗
    public int LatencyLevel = 1;  // 通信延迟DeBuff水平,越高debuff越强
    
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
    // 链路数量
    public int MaxLinks => ((CompProperties_CompDataTrader)props).MaxLinks;
    // 额外功耗
    public float ExtraPowerPerLink => ((CompProperties_CompDataTrader)props).ExtraPowerPerLink;
    // 延迟水平
    public int LatencyLevel => ((CompProperties_CompDataTrader)props).LatencyLevel;
    public int ActiveLinkCount = 0;

    public override string CompInspectStringExtra()
    {
        if (manager == null) return null;
        if (dataNet == null) return $"数据链节点：{Kind}，未接入网络";

        string srcState;
        if (!dataNet.Hasig) srcState = "子网内没有控制信号";
        // else if (dataNet.HasPoweredSig) srcState = "通电控制台在线";
        else srcState = "控制台未通电";

        string re = $"数据链节点：{Kind}，{srcState}" +
                    $"（线缆 {dataNet.connectors.Count}，控制台 {dataNet.Signal.Count}，接入点 {dataNet.RadioCount}）";
        if (Kind != DataLinkNodeKind.Console)
        {
            string m = MaxLinks > 0 ? MaxLinks.ToString() : "0";
            re += $"\n接入点负载：{ActiveLinkCount}, 最大: {m}";
        }
        re += $"\n额外耗电：{ActiveLinkCount * ExtraPowerPerLink:0.#} W";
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
