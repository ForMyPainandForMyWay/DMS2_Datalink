using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

internal sealed class BuildingDebugWindow : Window
{
    private readonly Building building;
    private Vector2 scroll;
    private float height, width, y;
    private const string Title = "DEV 建筑测试";

    internal static Command_Action CommandFor(ThingWithComps target)
    {
        if (!Prefs.DevMode || target is not Building b || b is Frame || !b.Spawned ||
            b.Faction != Faction.OfPlayer || Find.Selector.SingleSelectedThing != b) return null;
        return new Command_Action
        {
            defaultLabel = Title, defaultDesc = "直接测试建筑与配件，改动会随游戏保存。",
            groupable = false, icon = b.def.uiIcon,
            action = () => Find.WindowStack.Add(new BuildingDebugWindow(b))
        };
    }

    private BuildingDebugWindow(Building target)
    {
        building = target;
        doCloseX = true;
        draggable = true;
        preventCameraMotion = false;
        closeOnClickedOutside = true;
    }

    public override Vector2 InitialSize => new(540f, Mathf.Min(610f, UI.screenHeight - 48f));

    public override void DoWindowContents(Rect rect)
    {
        if (!Prefs.DevMode || !building.Spawned || building.Map != Find.CurrentMap || building.Faction != Faction.OfPlayer)
        {
            Close();
            return;
        }
        using (new TextBlock(GameFont.Medium))
            Widgets.Label(new Rect(0, 0, rect.width - 38, 34), $"{Title}   {building.LabelCap}");
        rect.yMin += 40;
        width = rect.width - 18;
        y = 0;
        Widgets.BeginScrollView(rect, ref scroll, new Rect(0, 0, width, Mathf.Max(height, rect.height)));
        try
        {
            using var font = new TextBlock(GameFont.Small);
            if (building.GetComp<CompPowerTrader>() is { } power)
                Line($"电源 {(power.PowerOn ? "在线" : "离线")}    当前净输出 {power.PowerOutput:F1} W");
            if (building.GetComp<CompBuildingModifications>() is { } mods) Modules(mods);
            if (building is Building_MechMaintenanceCabinet cabinet) Cabinet(cabinet);
            if (building is Building_MaintenanceTerminal terminal) Terminal(terminal);
            if (building.GetComp<CompDataNode>() is { } node) DataNode(node);
            if (building.GetComp<CompMaintenancePort>() is { Connects: true } port)
            {
                building.Map.GetComponent<MaintenanceNetManager>().RefreshIfDirty();
                Line($"维护终端 {port.net?.terminals.Count ?? 0}    供弹端 {port.net?.consumers.Count ?? 0}");
                if (Button(0, 1, "重建维护网络"))
                {
                    var manager = building.Map.GetComponent<MaintenanceNetManager>();
                    manager.MarkDirty();
                    manager.RefreshIfDirty();
                }
                y += 36;
            }
            height = y;
        }
        finally { Widgets.EndScrollView(); }
    }

    private void Line(string label)
    {
        Widgets.Label(new Rect(2, y, width - 4, 26), label);
        y += 28;
    }

    private bool Button(int index, int count, string label)
    {
        float step = (width + 6f) / count;
        return Widgets.ButtonText(new Rect(step * index, y, step - 6f, 31), label);
    }

    private void Modules(CompBuildingModifications mods)
    {
        Line("配件直接装卸，免研究和施工，不消耗或返还实物");
        foreach (var def in mods.Available)
        {
            bool installed = mods.Installed(def);
            string blocked = installed ? null : def.requiresCE && !CeAmmoAdapter.Available ? "需要 CE" :
                mods.LocationRestriction(def) switch
                {
                    "DMS2_LaunchRoofed" => "屋顶遮挡",
                    "DMS2_DropSpaceOnly" => "仅限太空",
                    _ => null
                };
            Widgets.ThingIcon(new Rect(0, y, 31, 31), def.installationItem);
            Widgets.Label(new Rect(38, y + 4, width - 245, 27), def.LabelCap);
            if (Widgets.ButtonText(new Rect(width - 203, y, 100, 31), blocked ?? (installed ? "立即拆下" : "立即安装"),
                active: blocked == null) && blocked == null)
                mods.DebugSetInstalled(def, !installed);
            if (Widgets.ButtonText(new Rect(width - 97, y, 97, 31), "生成 1 件"))
            {
                var item = ThingMaker.MakeThing(def.installationItem);
                if (!GenPlace.TryPlaceThing(item, building.Position, building.Map, ThingPlaceMode.Near))
                {
                    item.Destroy();
                    Messages.Message("附近没有放置空间", MessageTypeDefOf.RejectInput, false);
                }
            }
            y += 36;
        }
        if (Button(0, 2, "装齐可用配件")) SetAll(mods, true);
        if (Button(1, 2, "拆下所有配件")) SetAll(mods, false);
        y += 40;
    }

    private static void SetAll(CompBuildingModifications mods, bool install)
    {
        foreach (var def in mods.Available.ToList()) mods.DebugSetInstalled(def, install);
    }

    private void Cabinet(Building_MechMaintenanceCabinet cabinet)
    {
        if (cabinet.Modifications.UsesLaunchFuel && cabinet.GetComp<CompCabinetLauncher>() is { } tank)
        {
            Line($"弹射燃料 {tank.Fuel:F0} / {tank.Props.fuelCapacity:F0}");
            if (Button(0, 3, "清空燃料")) tank.ConsumeFuel(tank.Fuel);
            bool orbital = cabinet.Modifications.HasOrbitalDrop;
            if (Button(1, 3, orbital ? "一次空降燃料" : "仅够弹射一次"))
                SetFuel(tank, CompCabinetLauncher.FuelCost(orbital));
            if (Button(2, 3, "加满燃料")) SetFuel(tank, tank.Props.fuelCapacity);
            y += 36;
            if (orbital)
            {
                Line($"防护材料 {tank.Metal.Amount} / {OrbitalMetalTank.Capacity}");
                if (Button(0, 3, "清空防护材料")) tank.Metal.Amount = 0;
                if (Button(1, 3, "一次空降防护材料")) tank.Metal.Amount = OrbitalDrop.MetalCost;
                if (Button(2, 3, "加满防护材料")) tank.Metal.Amount = OrbitalMetalTank.Capacity;
                y += 36;
            }
        }
        if (cabinet.WasteContainer is { } waste)
        {
            Line(waste.CompInspectStringExtra());
            if (Button(0, 2, "产生一批废物")) waste.Accumulate(waste.Props.stackLimit);
            if (Button(1, 2, "取出废物包")) waste.innerContainer.TryDropAll(building.Position, building.Map, ThingPlaceMode.Near);
            y += 36;
        }
        for (int i = 0; i < cabinet.Capacity; i++)
        {
            if (cabinet.OccupantAt(i) is not Pawn mech)
            {
                Line($"{i+1} 号位    {cabinet.OwnerAt(i)?.LabelShortCap.ToString() ?? "未分配"}    未驻屯");
                continue;
            }
            var energy = mech.needs?.energy;
            var health = mech.health.hediffSet;
            var maintenance = health.GetFirstHediffOfDef(MaintenanceDefOf.DMS2_MechMaintenance) as Hediff_MechMaintenance;
            float progress = health.HasHediff(MaintenanceDefOf.DMS2_MechReady) ? 1 : maintenance?.Progress ?? 0;
            Line($"{i+1} 号位    {mech.LabelShortCap}    电量 {energy?.CurLevelPercentage:P0}    保养 {progress:P0}");
            if (Button(0, 3, "保养归零")) Hediff_MechMaintenance.DebugSetProgress(mech, 0, cabinet.Operational);
            if (Button(1, 3, "保养 50%")) Hediff_MechMaintenance.DebugSetProgress(mech, .5f, cabinet.Operational);
            if (Button(2, 3, "整装待发")) Hediff_MechMaintenance.DebugSetProgress(mech, 1, cabinet.Operational);
            y += 36;
            if (energy != null)
            {
                if (Button(0, 3, "电量 10%")) energy.CurLevelPercentage = .1f;
                if (Button(1, 3, "充满电量")) energy.CurLevelPercentage = 1f;
                if (Button(2, 3, "维修一步") && MaintenanceRepairs.NeedsRepair(mech)) MaintenanceRepairs.RepairPoint(mech);
                y += 36;
            }
        }
    }

    internal static void SetFuel(CompCabinetLauncher tank, float amount)
    {
        if (!Prefs.DevMode) return;
        if (tank.Fuel > amount) tank.ConsumeFuel(tank.Fuel - amount);
        else if (tank.Fuel < amount) tank.Refuel((amount - tank.Fuel) / tank.Props.FuelMultiplierCurrentDifficulty);
    }

    private void Terminal(Building_MaintenanceTerminal terminal)
    {
        Line($"{terminal.CargoStatus}    库存 {terminal.StoredAmmo.Sum(t => t.stackCount)}");
        if (terminal.CanStart && Button(0, 2, "立即启动货台")) terminal.StartRaising();
        if (terminal.IsLoading && Button(0, 2, "立即结束装货")) terminal.FinishLoadingNow();
        if (terminal.HasActiveCargoPlan && Button(1, 2, "撤销货运计划")) terminal.AbortCargo();
        if (terminal.HasActiveCargoPlan) y += 36;
        if (CeAmmoAdapter.Available)
        {
            if (Button(0, 1, "按网络内武器生成测试弹药，每种一组")) StockAmmo(terminal);
            y += 36;
        }
    }

    private static void StockAmmo(Building_MaintenanceTerminal terminal)
    {
        terminal.Map.GetComponent<MaintenanceNetManager>().RefreshIfDirty();
        var defs = new HashSet<ThingDef>();
        void AddWeapon(Thing weapon)
        {
            var ammo = CeAmmoAdapter.Ammo(weapon);
            if (ammo == null) return;
            var type = CeAmmoAdapter.SelectedAmmo(ammo) ?? CeAmmoAdapter.CompatibleAmmo(ammo).FirstOrDefault();
            if (CeAmmoAdapter.IsAmmo(type)) defs.Add(type);
        }
        var network = terminal.GetComp<CompMaintenancePort>().net;
        if (network != null)
            foreach (var port in network.consumers)
                if (port.parent is Building_MechMaintenanceCabinet cabinet)
                {
                    for (int i = 0; i < cabinet.Capacity; i++)
                        if (cabinet.OccupantAt(i) is Pawn mech)
                            foreach (var weapon in CeAmmoAdapter.Weapons(mech)) AddWeapon(weapon);
                }
                else AddWeapon(CeAmmoAdapter.TurretGun(port.parent));
        int added = 0;
        foreach (var def in defs)
        {
            var stack = ThingMaker.MakeThing(def);
            stack.stackCount = def.stackLimit;
            if (terminal.AcceptReturnedAmmo(stack)) added++;
            else stack.Destroy();
        }
        Messages.Message($"已向维护终端加入 {added} 组测试弹药", MessageTypeDefOf.NeutralEvent, false);
    }

    private void DataNode(CompDataNode node)
    {
        var manager = building.Map.GetComponent<DataLinkNetManager>();
        var nets = manager.GetAllNets;
        var net = node.dataNet;
        Line(net == null ? "未接入数据链" :
            $"子网 #{nets.IndexOf(net)+1}    节点 {net.Nodes.Count}    信号源 {net.Signal.Count}    AP {net.Radios.Count}");
        if (node is CompDataTrader { IsSignalSource: false } ap)
            Line($"{ap.Kind}    半径 {ap.RadioRange}    链路 {ap.ActiveLinkCount}    每条 {ap.LinkWatts:F1} W");
        if (Button(0, 2, "立即刷新链路")) manager.RefreshNow();
        if (net?.Radios.Count > 0 && Button(1, 2, "子网无线压测")) DataLinkDebug.SimulateNetwork(manager, net);
        y += 36;
        if (node is CompOrbitalTransmitter transmitter)
        {
            if (Button(0, 2, "测试发射功耗一周期")) transmitter.DebugSetTransmitting(true);
            if (Button(1, 2, "恢复待机")) transmitter.DebugSetTransmitting(false);
            y += 36;
        }
    }
}
