using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

public sealed class Building_MaintenanceTerminal : Building, IThingHolder
{
    private enum CargoPhase { Idle, Starting, Raising, Loading, Lowering, Delivering }

    private const int RiseTicks = 80;
    private const int PlatformPauseTicks = 35;
    private static readonly string[] CartFrames = { "_Cart", "_CartE", "_CartD", "_CartC", "_CartB", "_CartA" };
    private static readonly CachedTexture CargoIcon = new("Things/Building/DMS_LogisticTerminal/DMS_LogisticTerminal_Icon");
    private static readonly CachedTexture LoadIcon = new("UI/Commands/LoadTransporter");
    private static readonly CachedTexture CancelIcon = new("UI/Designators/Cancel");

    private ThingOwner<Thing> stock;
    private MaintenanceCargoHold withdrawing;
    private MaintenanceCargoHold loading;
    private Dictionary<ThingDef, int> draft = new();
    private Dictionary<ThingDef, int> inbound = new();
    private CargoPhase phase;
    private int animationTicks;
    private int pauseTicks;
    private bool returningLoad;
    private bool migratedLegacyStock;
    private Graphic topGraphic;
    private readonly Graphic[] cartGraphics = new Graphic[CartFrames.Length];

    public Building_MaintenanceTerminal()
    {
        stock = new ThingOwner<Thing>(this);
        withdrawing = new MaintenanceCargoHold(this);
        loading = new MaintenanceCargoHold(this);
    }

    public IEnumerable<Thing> StoredAmmo => stock.Where(thing => CeAmmoAdapter.IsAmmo(thing.def));
    public IEnumerable<Thing> VisibleCargo => StoredAmmo.Concat(withdrawing.Items).Concat(loading.Items);
    internal Dictionary<ThingDef, int> Draft => draft;
    internal IEnumerable<ThingDef> InboundTypes => inbound.Keys;
    internal IEnumerable<Thing> WithdrawingCargo => withdrawing.Items;
    internal int WithdrawingCount(ThingDef def) =>
        withdrawing.Items.Where(thing => thing.def == def).Sum(thing => thing.stackCount);
    internal bool IsLoading => phase == CargoPhase.Loading && Operational;
    internal bool Operational => GetComp<CompMaintenancePort>()?.Powered == true;
    internal bool HasActiveCargoPlan => phase is CargoPhase.Starting or CargoPhase.Raising or CargoPhase.Loading;
    internal bool CanOpenCargoPlan => phase is CargoPhase.Idle or CargoPhase.Starting or CargoPhase.Raising or CargoPhase.Loading;
    internal bool CanStart => phase == CargoPhase.Starting && Operational && CeAmmoAdapter.Available;
    internal int InboundCount(ThingDef def) => inbound.GetValueOrDefault(def);

    public bool AcceptReturnedAmmo(Thing thing) =>
        thing != null && !thing.Destroyed && CeAmmoAdapter.IsAmmo(thing.def) && stock.TryAddOrTransfer(thing);

    internal static IEnumerable<Thing> MapAmmo(Map map) =>
        map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver).Where(thing =>
            thing.Spawned && CeAmmoAdapter.IsAmmo(thing.def) && !thing.IsForbidden(Faction.OfPlayer) &&
            !thing.Position.Fogged(map) && !map.reservationManager.IsReserved(thing));

    public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn)
    {
        foreach (FloatMenuOption option in base.GetFloatMenuOptions(pawn)) yield return option;
        if (!Spawned || Faction != Faction.OfPlayer || !pawn.IsColonistPlayerControlled) yield break;

        if (phase == CargoPhase.Loading && inbound.Count > 0)
        {
            var giver = (WorkGiver_LoadMaintenanceCargo)MaintenanceDefOf.DMS2_MaintenanceCargoHauling.Worker;
            Job job = !pawn.Drafted && !pawn.WorkTypeIsDisabled(WorkTypeDefOf.Hauling) &&
                giver.MissingRequiredCapacity(pawn) == null ? giver.JobOnThing(pawn, this, forced: true) : null;
            yield return job != null
                ? new FloatMenuOption("优先装货", () => pawn.jobs.TryTakeOrderedJobPrioritizedWork(job, giver, Position))
                : new FloatMenuOption("优先装货", null);
        }

        if (!CanStart || pawn.Drafted || pawn.WorkTypeIsDisabled(WorkTypeDefOf.Hauling) ||
            !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) ||
            !pawn.CanReserveAndReach(this, PathEndMode.Touch, Danger.Some)) yield break;
        yield return new FloatMenuOption("启动维护终端", () =>
        {
            Job job = JobMaker.MakeJob(MaintenanceDefOf.DMS2_StartMaintenanceCargo, this);
            pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        });
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo gizmo in base.GetGizmos()) yield return gizmo;
        if (Faction != Faction.OfPlayer) yield break;
        if (CanOpenCargoPlan)
        {
            yield return new Command_Action
            {
                defaultLabel = "货运计划",
                defaultDesc = HasActiveCargoPlan
                    ? "查看并调整本次货运尚未完成的装卸安排。"
                    : "填写要从殖民地存入或从终端取出的弹药数量。确认后将安排搬运员启动维护终端。",
                icon = CargoIcon.Texture,
                action = OpenDraft
            };
        }
        if (!HasActiveCargoPlan) yield break;
        if (phase == CargoPhase.Loading && inbound.Count > 0)
        {
            var finishLoading = new Command_Action
            {
                defaultLabel = "立即存入",
                defaultDesc = "结束本次装货，让货箱带着已装入的弹药收回。取消本次尚未送达的搬运。",
                icon = LoadIcon.Texture,
                action = FinishLoadingNow
            };
            if (!Operational) finishLoading.Disable("维护终端未通电。");
            yield return finishLoading;
        }
        yield return new Command_Action
        {
            defaultLabel = "撤销本次货运",
            defaultDesc = "取消本次货运并收回货箱。尚未卸下的取货回到库存，已卸到地面的取货留在原地，已装入货箱的弹药在收回后退回地面。",
            icon = CancelIcon.Texture,
            action = AbortCargo
        };
    }

    internal void StartRaising()
    {
        if (phase != CargoPhase.Starting || !Operational) return;
        phase = CargoPhase.Raising;
        animationTicks = 0;
    }

    private void OpenDraft()
    {
        if (!CanOpenCargoPlan || !Spawned || Find.CurrentMap != Map) return;
        if (Find.WindowStack.Windows.OfType<Dialog_MaintenanceCargo>().Any(window => window.Terminal == this)) return;
        Find.WindowStack.Add(new Dialog_MaintenanceCargo(this));
    }

    internal AcceptanceReport ConfirmDraft()
    {
        if (phase != CargoPhase.Idle || !Operational) return "维护终端未通电或不可用。";

        var requests = draft.Where(pair => pair.Value != 0).ToList();
        if (requests.Count == 0) return "请选择要存入或取出的弹药。";

        var availableOnMap = MapAmmo(Map).GroupBy(thing => thing.def)
            .ToDictionary(group => group.Key, group => group.Sum(thing => thing.stackCount));
        foreach (var request in requests)
        {
            if (!CeAmmoAdapter.IsAmmo(request.Key)) return "只能存取弹药。";
            if (request.Value > availableOnMap.GetValueOrDefault(request.Key))
                return "地图上的可搬运弹药不足。";
        }

        // The reservation is a physical move. The network can only see stock.
        var outbound = requests.Where(pair => pair.Value < 0)
            .Select(pair => new KeyValuePair<ThingDef, int>(pair.Key, -pair.Value));
        if (!MaintenanceCargoHold.ReserveFrom(stock, withdrawing.Items, outbound))
            return "终端库存已变化，请调整取货数量。";

        foreach (var request in requests)
            if (request.Value > 0) inbound.Add(request.Key, request.Value);
        draft.Clear();
        returningLoad = false;
        phase = CargoPhase.Starting;
        animationTicks = 0;
        return AcceptanceReport.WasAccepted;
    }

    internal AcceptanceReport AdjustCargoPlan(Dictionary<ThingDef, int> requests)
    {
        if (!HasActiveCargoPlan) return "当前没有进行中的货运计划。";
        if (!Operational) return "维护终端未通电或不可用。";
        if (requests.Count == 0)
            return "请至少保留一项装卸安排；取消后可点击「立即存入」或「撤销本次货运」。";

        var mapAvailable = MapAmmo(Map).GroupBy(thing => thing.def)
            .ToDictionary(group => group.Key, group => group.Sum(thing => thing.stackCount));
        var storedByType = StoredAmmo.GroupBy(thing => thing.def)
            .ToDictionary(group => group.Key, group => group.Sum(thing => thing.stackCount));

        foreach (var request in requests)
        {
            if (!CeAmmoAdapter.IsAmmo(request.Key)) return "只能存取弹药。";
            if (request.Value > 0)
            {
                int additional = request.Value - InboundCount(request.Key);
                if (additional > 0 && additional > mapAvailable.GetValueOrDefault(request.Key))
                    return "地图上的可搬运弹药不足。";
            }
            else if (request.Value < 0)
            {
                int additional = -request.Value - WithdrawingCount(request.Key);
                if (additional > 0 && additional > storedByType.GetValueOrDefault(request.Key))
                    return "终端库存已变化，请调整取货数量。";
            }
        }

        var affected = inbound.Keys
            .Concat(withdrawing.Items.Select(thing => thing.def))
            .Concat(requests.Keys).Distinct().ToList();
        foreach (ThingDef def in affected)
        {
            int requested = requests.GetValueOrDefault(def);
            int staged = WithdrawingCount(def);
            if (requested > 0)
            {
                if (staged > 0 && !ReturnWithdrawal(def, staged))
                    return "终端库存已变化，请调整取货数量。";
                inbound[def] = requested;
            }
            else if (requested < 0)
            {
                inbound.Remove(def);
                int target = -requested;
                if (target > staged && !ReserveWithdrawal(def, target - staged))
                    return "终端库存已变化，请调整取货数量。";
                if (target < staged && !ReturnWithdrawal(def, staged - target))
                    return "终端库存已变化，请调整取货数量。";
            }
            else
            {
                inbound.Remove(def);
                if (staged > 0 && !ReturnWithdrawal(def, staged))
                    return "终端库存已变化，请调整取货数量。";
            }
        }
        return AcceptanceReport.WasAccepted;
    }

    private bool ReturnWithdrawal(ThingDef def, int amount)
    {
        foreach (Thing stack in withdrawing.Items.Where(thing => thing.def == def).ToList())
        {
            int take = Math.Min(amount, stack.stackCount);
            if (take <= 0) break;
            amount -= withdrawing.Items.TryTransferToContainer(stack, stock, take, canMergeWithExistingStacks: false);
            if (amount <= 0) return true;
        }
        return amount <= 0;
    }

    private bool ReserveWithdrawal(ThingDef def, int amount)
    {
        foreach (Thing stack in stock.Where(thing => thing.def == def).ToList())
        {
            int take = Math.Min(amount, stack.stackCount);
            if (take <= 0) break;
            amount -= stock.TryTransferToContainer(stack, withdrawing.Items, take, canMergeWithExistingStacks: false);
            if (amount <= 0) return true;
        }
        return amount <= 0;
    }

    internal bool ReceiveLoad(Thing carried)
    {
        if (!IsLoading || carried?.holdingOwner == null || !CeAmmoAdapter.IsAmmo(carried.def)) return false;
        ThingDef ammo = carried.def;
        int count = Math.Min(carried.stackCount, InboundCount(ammo));
        if (count <= 0) return false;
        int moved = carried.holdingOwner.TryTransferToContainer(carried, loading.Items, count,
            canMergeWithExistingStacks: false);
        if (moved <= 0) return false;
        CountLoaded(ammo, moved);
        return true;
    }

    internal void FinishLoadingNow()
    {
        if (!IsLoading) return;
        inbound.Clear();
        animationTicks = RiseTicks;
        phase = CargoPhase.Lowering;
    }

    private void CountLoaded(ThingDef ammo, int count)
    {
        int remaining = InboundCount(ammo) - count;
        if (remaining <= 0) inbound.Remove(ammo);
        else inbound[ammo] = remaining;
    }

    internal void AbortCargo()
    {
        if (phase == CargoPhase.Starting)
        {
            // The platform has not moved yet: return the reserved withdrawal to stock.
            withdrawing.Items.TryTransferAllToContainer(stock);
            inbound.Clear();
            returningLoad = false;
            phase = CargoPhase.Idle;
            return;
        }
        if (phase is not (CargoPhase.Raising or CargoPhase.Loading)) return;
        withdrawing.Items.TryTransferAllToContainer(stock);
        inbound.Clear();
        returningLoad = true;
        phase = CargoPhase.Lowering;
    }

    public override void PostMake()
    {
        base.PostMake();
        migratedLegacyStock = true;
    }

    protected override void Tick()
    {
        base.Tick();
        if (!migratedLegacyStock) MigrateLegacyStock();

        switch (phase)
        {
            case CargoPhase.Raising:
                if (Operational && ++animationTicks >= RiseTicks)
                {
                    phase = CargoPhase.Loading;
                    pauseTicks = PlatformPauseTicks;
                    // The platform has reached ground level. Withdrawn cargo is
                    // unloaded now instead of waiting for the platform to retract.
                    DropOutside(withdrawing.Items);
                }
                break;
            case CargoPhase.Loading:
                if (Operational && pauseTicks > 0) pauseTicks--;
                // If the unloading spot is occupied, stay at ground level and retry.
                if (Operational && withdrawing.Items.Count > 0 && this.IsHashIntervalTick(60))
                    DropOutside(withdrawing.Items);
                if (Operational && pauseTicks == 0 && inbound.Count == 0 && withdrawing.Items.Count == 0)
                {
                    animationTicks = RiseTicks;
                    phase = CargoPhase.Lowering;
                }
                break;
            case CargoPhase.Lowering:
                if ((Operational || returningLoad) && --animationTicks <= 0)
                {
                    phase = CargoPhase.Delivering;
                    FinishCargo();
                }
                break;
            case CargoPhase.Delivering:
                if (this.IsHashIntervalTick(60)) FinishCargo();
                break;
        }
    }

    private void FinishCargo()
    {
        if (!returningLoad) loading.Items.TryTransferAllToContainer(stock);
        if (DropOutside(withdrawing.Items) && DropOutside(loading.Items))
        {
            returningLoad = false;
            phase = CargoPhase.Idle;
        }
    }

    private bool DropOutside(ThingOwner items)
    {
        if (items.Count == 0) return true;
        if (!Spawned) return false;
        CellRect footprint = this.OccupiedRect();
        IntVec3 exit = new(Position.x, 0, footprint.minZ - 1);
        if (!exit.InBounds(Map)) exit = Position;
        return items.TryDropAll(exit, Map, ThingPlaceMode.Near,
            nearPlaceValidator: cell => !footprint.Contains(cell));
    }

    private void MigrateLegacyStock()
    {
        migratedLegacyStock = true;
        foreach (IntVec3 cell in this.OccupiedRect())
        {
            foreach (Thing thing in cell.GetThingList(Map).ToList())
            {
                if (!CeAmmoAdapter.IsAmmo(thing.def)) continue;
                thing.DeSpawn();
                if (!AcceptReturnedAmmo(thing)) GenSpawn.Spawn(thing, cell, Map);
            }
        }
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        if (!DropOutside(stock) || !DropOutside(withdrawing.Items) || !DropOutside(loading.Items))
        {
            HitPoints = Math.Max(1, HitPoints);
            return;
        }
        base.Destroy(mode);
    }

    public override string GetInspectString()
    {
        var lines = new List<string>
        {
            base.GetInspectString(), "库存弹药：" + StoredAmmo.Sum(thing => thing.stackCount)
        };
        string cargoStatus = CargoStatus;
        if (cargoStatus != null) lines.Add(cargoStatus);
        return string.Join("\n", lines.Where(line => !line.NullOrEmpty()));
    }

    internal string CargoStatus => phase switch
    {
        CargoPhase.Starting => "等待启动维护终端",
        CargoPhase.Raising => "货箱上升中",
        CargoPhase.Loading when withdrawing.Items.Count > 0 => "等待腾出卸货空间",
        CargoPhase.Loading when inbound.Count > 0 => "等待装货：" + inbound.Values.Sum(),
        CargoPhase.Loading => "货箱已到位",
        CargoPhase.Lowering => "货箱收回中",
        CargoPhase.Delivering => "等待腾出卸货空间",
        _ => null
    };

    protected override void DrawAt(Vector3 drawLoc, bool flip = false)
    {
        base.DrawAt(drawLoc, flip);
        string path = def.graphicData.texPath;
        Vector2 size = def.graphicData.drawSize;
        topGraphic ??= GraphicDatabase.Get<Graphic_Single>(path + "_Top", ShaderDatabase.Cutout, size, Color.white);
        drawLoc.y = AltitudeLayer.Building.AltitudeFor();
        topGraphic.Draw(drawLoc, Rotation, this);
        if (phase is not (CargoPhase.Raising or CargoPhase.Loading or CargoPhase.Lowering)) return;
        float offset = Mathf.Clamp01(1f - (float)animationTicks / RiseTicks) * 4f;
        int frame = offset < 2f ? 0 : Mathf.Clamp(1 + Mathf.FloorToInt((offset - 2f) / 0.4f), 1, 5);
        cartGraphics[frame] ??= GraphicDatabase.Get<Graphic_Single>(path + CartFrames[frame], ShaderDatabase.Cutout, size, Color.white);
        drawLoc.z -= offset;
        drawLoc.y = (offset < 1f ? AltitudeLayer.BuildingOnTop : AltitudeLayer.DoorMoveable).AltitudeFor();
        cartGraphics[frame].Draw(drawLoc, Rotation, this);
    }

    public ThingOwner GetDirectlyHeldThings() => stock;

    public void GetChildHolders(List<IThingHolder> holders)
    {
        ThingOwnerUtility.AppendThingHoldersFromThings(holders, stock);
        holders.Add(withdrawing);
        holders.Add(loading);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        // Preserve ammunition already held by older terminal versions.
        Scribe_Deep.Look(ref stock, "returnedNetworkAmmo", this);
        Scribe_Deep.Look(ref withdrawing, "withdrawalCargo", this);
        Scribe_Deep.Look(ref loading, "incomingCargo", this);
        Scribe_Collections.Look(ref draft, "cargoDraft", LookMode.Def, LookMode.Value);
        Scribe_Collections.Look(ref inbound, "incomingOrders", LookMode.Def, LookMode.Value);
        Scribe_Values.Look(ref phase, "cargoPhase");
        Scribe_Values.Look(ref animationTicks, "cargoAnimationTicks");
        Scribe_Values.Look(ref pauseTicks, "cargoPauseTicks");
        Scribe_Values.Look(ref returningLoad, "returningCargo");
        Scribe_Values.Look(ref migratedLegacyStock, "migratedLegacyStock");
        if (Scribe.mode != LoadSaveMode.PostLoadInit) return;
        stock ??= new ThingOwner<Thing>(this);
        withdrawing ??= new MaintenanceCargoHold(this);
        loading ??= new MaintenanceCargoHold(this);
        draft ??= new();
        inbound ??= new();
        // Earlier builds stored an unconfirmed plan under the old Draft phase.
        if (phase == CargoPhase.Starting && inbound.Count == 0 && withdrawing.Items.Count == 0)
            phase = CargoPhase.Idle;
    }
}

public sealed class MaintenanceCargoHold : IThingHolder, IExposable
{
    private ThingOwner<Thing> items;
    public ThingOwner<Thing> Items => items;
    public IThingHolder ParentHolder { get; }

    public MaintenanceCargoHold(Building_MaintenanceTerminal terminal)
    {
        ParentHolder = terminal;
        items = new ThingOwner<Thing>(this);
    }

    public ThingOwner GetDirectlyHeldThings() => items;
    public void GetChildHolders(List<IThingHolder> holders) => ThingOwnerUtility.AppendThingHoldersFromThings(holders, items);
    public void ExposeData() => Scribe_Deep.Look(ref items, "items", this);

    internal static bool ReserveFrom(ThingOwner<Thing> source, ThingOwner<Thing> pending,
        IEnumerable<KeyValuePair<ThingDef, int>> requests)
    {
        if (pending.Count != 0) return false;
        foreach (var request in requests)
        {
            int remaining = request.Value;
            foreach (Thing stack in source.Where(thing => thing.def == request.Key).ToList())
            {
                remaining -= source.TryTransferToContainer(stack, pending, Math.Min(remaining, stack.stackCount),
                    canMergeWithExistingStacks: false);
                if (remaining == 0) break;
            }
            if (remaining == 0) continue;
            pending.TryTransferAllToContainer(source);
            return false;
        }
        return true;
    }
}
