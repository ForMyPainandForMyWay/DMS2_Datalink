using System.Collections.Generic;
using Fortified;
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
    MaintenanceCabinet,  // 维护柜驻屯指挥接入
    AsteroidRelay,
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
    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (Prefs.DevMode && parent.GetComp<CompMaintenancePort>() == null &&
            BuildingDebugWindow.CommandFor(parent) is { } command) yield return command;
    }

    public DataLinkNetManager manager;
    public DataNet dataNet;  // 连接到的数据网络
    
    // 获取节点类型
    public DataLinkNodeKind Kind => ((CompProperties_DataLinkNode)props).nodeKind;
    // 是否线缆性
    public bool IsConn => Kind is DataLinkNodeKind.Cable or 
        DataLinkNodeKind.Television or 
        DataLinkNodeKind.UplinkAntenna or DataLinkNodeKind.AsteroidRelay;
    
    // 检测是否通电
    public virtual bool IsPowered
    {
        get{
            CompPowerTrader powerComp = parent.GetComp<CompPowerTrader>();
            return powerComp != null && powerComp.PowerOn;
        }
    }

    // 是否有资格加入数据链网络。禁用的节点不注册，也不桥接两侧数据线。
    public virtual bool NetworkEligible => true;

    // 安装/卸载数据链组件等状态变化后，同步节点的网络注册状态。
    public void RefreshNetworkEligibility()
    {
        if (manager == null) return;
        bool shouldRegister = NetworkEligible;
        if (shouldRegister == manager.IsRegistered(this)) return;
        if (shouldRegister) manager.Register(this);
        else manager.Unregister(this);
    }
    
    // 向manager注册节点
    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        if (parent is not Building || parent is Frame) return;
        // if (!respawningAfterLoad) RemoveCables();  // 建筑压住同网管道时先把管道拆掉
        manager = parent.Map.GetComponent<DataLinkNetManager>();
        if (NetworkEligible) manager?.Register(this);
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
    internal float PowerFactor => parent.TryGetComp<CompBuildingModifications>()?.HasPowerSaving == true ? 0.5f : 1f;
    internal float LinkWatts => ExtraPowerPerLink * PowerFactor;
    // 延迟水平
    public int LatencyLevel => ((CompProperties_CompDataTrader)props).LatencyLevel;
    // 延迟判定是否计入穿墙数量
    public bool WallLatencyPenalty => ((CompProperties_CompDataTrader)props).WallLatencyPenalty;
    public int ActiveLinkCount = 0;

    internal bool Covers(IntVec3 cell)
    {
        int range = RadioRange;
        return range > 0 && parent.Position.InHorDistOf(cell, range) && parent.Spawned && IsPowered;
    }

    // 信号源和无线接入点是两类节点；维护柜只作为有线指挥信号源。
    public virtual bool IsSignalSource => Kind == DataLinkNodeKind.Console;

    // 该信号源是否可以为指定监管者提供信号。控制台沿用原有判断，
    // 维护柜等其它信号源可以覆盖此方法。
    public virtual bool ProvidesSignalFor(Pawn overseer)
    {
        if (overseer == null) return false;
        if (IsWorkedBy(overseer)) return true;
        Thing overseerThing = overseer.GetOverseerThing();
        return overseerThing != null && parent == overseerThing;
    }

    // 原版通讯台挂载本组件后，机械师可以通过右键菜单接入数据链网络。
    // 原版通讯台在常规通讯不可用时只会返回一条禁用提示，因此由 Harmony
    // 补丁在完整枚举原版选项后再追加本项，避免数据链接入随通讯失败一起消失。
    internal IEnumerable<FloatMenuOption> GetCommsConsoleFloatMenuOptions(Pawn selPawn)
    {
        if (Kind != DataLinkNodeKind.Console || parent is not Building_CommsConsole) yield break;
        if (selPawn == null || !MechanitorUtility.IsMechanitor(selPawn)) yield break;

        CompPowerTrader power = parent.GetComp<CompPowerTrader>();
        if (power == null || !power.PowerOn)
        {
            yield return new FloatMenuOption("DMS2_CommsConsoleUnpowered".Translate(), null);
            yield break;
        }
        if (!selPawn.CanReach(parent, PathEndMode.InteractionCell, Danger.Deadly))
        {
            yield return new FloatMenuOption("DMS2_CommsConsoleUnreachable".Translate(), null);
            yield break;
        }

        Thing target = parent;
        yield return new FloatMenuOption("DMS2_ConnectDatalink".Translate(), () =>
        {
            Job job = JobMaker.MakeJob(DataLinkDefOf.DMS2_UseCommsConsoleDataLink, target);
            selPawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        });
    }

    private static string KindLabel(DataLinkNodeKind kind) => kind switch
    {
        DataLinkNodeKind.Cable => "DMS2_NodeKind_Cable".Translate().ToString(),
        DataLinkNodeKind.Console => "DMS2_NodeKind_Console".Translate().ToString(),
        DataLinkNodeKind.AP24 => "DMS2_NodeKind_AP24".Translate().ToString(),
        DataLinkNodeKind.AP5 => "DMS2_NodeKind_AP5".Translate().ToString(),
        DataLinkNodeKind.AP6 => "DMS2_NodeKind_AP6".Translate().ToString(),
        DataLinkNodeKind.UplinkAntenna => "DMS2_NodeKind_UplinkAntenna".Translate().ToString(),
        DataLinkNodeKind.Television => "DMS2_NodeKind_Television".Translate().ToString(),
        DataLinkNodeKind.MaintenanceCabinet => "DMS2_NodeKind_MaintenanceCabinet".Translate().ToString(),
        _ => kind.ToString()
    };

    public override string CompInspectStringExtra()
    {
        if (manager == null) return null;
        if (dataNet == null) return "DMS2_NodeInspectDisconnected".Translate(KindLabel(Kind));

        string re = "DMS2_NodeInspectConnected".Translate(KindLabel(Kind));
        if (Kind != DataLinkNodeKind.Console)
        {
            re += "\n" + "DMS2_NodeConnectedMechs".Translate(ActiveLinkCount);
            float extraDraw = ActiveLinkCount * LinkWatts;
            re += "\n" + "DMS2_NodeExtraPower".Translate(extraDraw.ToString("0.#"));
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

    
    internal string SourceLabel(Thing commander) =>
        commander == null || commander == parent ? parent.LabelCap : $"{parent.LabelCap} {commander.LabelShortCap}";

    // The AP and relay inspectors must resolve the same command sources.
    internal IEnumerable<(Pawn proxy, Pawn commander)> Commanders()
    {
        if (parent is Building_MechMaintenanceCabinet cabinet)
        {
            for (int i = 0; i < cabinet.Capacity; i++)
                if (cabinet.OccupantAt(i) is Pawn pawn && pawn.GetComp<CompOverseer>() is { } comp)
                    yield return (comp.dummyPawn ?? pawn, pawn);
        }
        else if (parent.GetComp<CompOverseer>() is { } gestalt)
            yield return (gestalt.dummyPawn, null);
        else if (parent.InteractionCell.InBounds(parent.Map))
            foreach (Thing thing in parent.InteractionCell.GetThingList(parent.Map))
                if (thing is Pawn pawn && IsWorkedBy(pawn)) yield return (pawn, pawn);
    }

    public bool IsWorkedBy(Pawn pawn)
    {
        return pawn?.jobs?.curDriver is JobDriver_UseCommsConsoleDataLink driver &&
               driver.IsOperating(parent);
    }
}
