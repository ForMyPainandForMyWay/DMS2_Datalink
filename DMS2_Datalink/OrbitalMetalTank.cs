using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS2_Datalink;

// Vanilla refueling always addresses the first CompRefuelable on a building.
// Keep the second gauge, settings and delivery job independent of that lookup.
internal sealed class OrbitalMetalTank
{
    internal const int Capacity = 2 * OrbitalDrop.MetalCost;
    internal int Amount;
    internal int Target = Capacity;
    internal bool AutoRefuel = true;
    internal int Needed => Math.Max(0, Target - Amount);

    internal void ExposeData()
    {
        Scribe_Values.Look(ref Amount, "orbitalMetal", 0);
        Scribe_Values.Look(ref Target, "orbitalMetalTarget", Capacity);
        Scribe_Values.Look(ref AutoRefuel, "orbitalMetalAutoRefuel", true);
    }

    internal static OrbitalMetalTank ForRefueling(Thing thing, bool forced)
    {
        if (thing is not Building_MechMaintenanceCabinet { Spawned: true } cabinet ||
            !cabinet.Modifications.HasOrbitalDrop || !OrbitalDrop.InSpace(cabinet.Map)) return null;
        var tank = cabinet.GetComp<CompCabinetLauncher>().Metal;
        return tank.Needed > 0 && (forced || tank.AutoRefuel) ? tank : null;
    }

    internal void Load(Thing carried)
    {
        if (carried == null || (carried.def != MaintenanceDefOf.Tungsteel && carried.def != ThingDefOf.Uranium)) return;
        int count = Math.Min(Needed, carried.stackCount);
        if (count <= 0) return;
        carried.SplitOff(count).Destroy();
        Amount += count;
    }
}

internal sealed class Gizmo_OrbitalMetal(OrbitalMetalTank tank) : Gizmo_Slider
{
    private static bool dragging;
    protected override bool DraggingBar { get => dragging; set => dragging = value; }
    protected override bool IsDraggable => true;
    protected override int Increments => OrbitalMetalTank.Capacity;
    protected override string Title => "DMS2_DropMetalTitle".Translate();
    protected override string BarLabel => $"{tank.Amount} / {OrbitalMetalTank.Capacity}";
    protected override float ValuePercent => tank.Amount / (float)OrbitalMetalTank.Capacity;
    protected override float Target
    {
        get => tank.Target / (float)OrbitalMetalTank.Capacity;
        set => tank.Target = Mathf.RoundToInt(value * OrbitalMetalTank.Capacity);
    }
    protected override string GetTooltip() => "DMS2_DropMetalTip".Translate(OrbitalDrop.MetalCost, tank.Target);
    protected override IEnumerable<float> GetBarThresholds()
    {
        yield return OrbitalDrop.MetalCost / (float)OrbitalMetalTank.Capacity;
    }

    protected override void DrawHeader(Rect headerRect, ref bool mouseOverElement)
    {
        headerRect.xMax -= 24f;
        Rect titleRect = headerRect;
        Rect toggle = new(headerRect.xMax, headerRect.y, 24f, 24f);
        Widgets.Checkbox(toggle.position, ref tank.AutoRefuel);
        TooltipHandler.TipRegion(toggle, "DMS2_DropMetalAuto".Translate());
        if (Mouse.IsOver(toggle)) mouseOverElement = true;
        base.DrawHeader(headerRect, ref mouseOverElement);
        if (Mouse.IsOver(titleRect) && !Mouse.IsOver(toggle))
        {
            TooltipHandler.TipRegion(titleRect, GetTooltip, Gen.HashCombineInt(GetHashCode(), 8573613));
            mouseOverElement = true;
        }
    }
}

public sealed class WorkGiver_RefuelOrbitalDrop : WorkGiver_Scanner
{
    public override bool ShouldSkip(Pawn pawn, bool forced = false) => !OrbitalDrop.InSpace(pawn.Map);
    public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.Refuelable);
    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        var tank = OrbitalMetalTank.ForRefueling(t, forced);
        if (tank == null || t.Faction != pawn.Faction || t.IsForbidden(pawn) || t.IsBurning() ||
            !pawn.CanReserveAndReach(t, PathEndMode.Touch, Danger.Some, ignoreOtherReservations: forced)) return null;
        var things = pawn.Map.listerThings;
        Thing metal = GenClosest.ClosestThing_Global_Reachable(pawn.Position, pawn.Map,
            things.ThingsOfDef(MaintenanceDefOf.Tungsteel).Concat(things.ThingsOfDef(ThingDefOf.Uranium)),
            PathEndMode.ClosestTouch, TraverseParms.For(pawn),
            validator: stack => !stack.IsForbidden(pawn) && !stack.Fogged() && !stack.IsBurning() &&
                pawn.CanReserve(stack) && pawn.carryTracker.MaxStackSpaceEver(stack.def) > 0);
        if (metal == null) return null;
        Job job = JobMaker.MakeJob(MaintenanceDefOf.DMS2_RefuelOrbitalDrop, t, metal);
        job.count = Math.Min(tank.Needed, metal.stackCount);
        return job;
    }
}

public sealed class JobDriver_RefuelOrbitalDrop : JobDriver_Refuel
{
    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
        this.FailOnDestroyedNullOrForbidden(TargetIndex.B);
        this.FailOn(() => OrbitalMetalTank.ForRefueling(Refuelable, job.playerForced) == null ||
            Refuelable.Faction != pawn.Faction || Refuelable.IsBurning());
        AddFinishAction(condition =>
        {
            if (pawn.Spawned && pawn.carryTracker.CarriedThing is Thing carried && carried == Fuel)
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
        });
        yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.ClosestTouch)
            .FailOnDespawnedNullOrForbidden(TargetIndex.B).FailOnSomeonePhysicallyInteracting(TargetIndex.B);
        yield return Toils_Haul.StartCarryThing(TargetIndex.B);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Wait(RefuelingDuration).FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch)
            .WithProgressBarToilDelay(TargetIndex.A);
        yield return Toils_General.Do(() =>
        {
            if (pawn.carryTracker.CarriedThing == Fuel)
                OrbitalMetalTank.ForRefueling(Refuelable, job.playerForced)?.Load(Fuel);
        });
    }
}
