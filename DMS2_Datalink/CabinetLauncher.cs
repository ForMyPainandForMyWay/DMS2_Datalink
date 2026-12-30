using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace DMS2_Datalink;

public sealed class CompProperties_CabinetLauncher : CompProperties_Refuelable
{
    public CompProperties_CabinetLauncher()
    {
        compClass = typeof(CompCabinetLauncher);
        fuelCapacity = 100f;
        autoRefuelPercent = 1f;
        consumeFuelOnlyWhenUsed = true;
        targetFuelLevelConfigurable = true;
        initialAllowAutoRefuel = false;
        drawOutOfFuelOverlay = false;
        drawFuelGaugeInMap = false;
        // Zero until installed. Vanilla refuel jobs (including forced jobs)
        // reject an already full tank, even on cabinets from an older save.
        initialConfigurableTargetFuelLevel = 0f;
    }

    // Fuel UI flags belong to one cabinet. The ThingDef is shared by every
    // cabinet of the same size, including ones without a launcher.
    internal CompProperties_CabinetLauncher ForCabinet() => (CompProperties_CabinetLauncher)MemberwiseClone();
}

public sealed class CompCabinetLauncher : CompRefuelable
{
    internal const int Cost = 20;
    private Building_MechMaintenanceCabinet Cabinet => (Building_MechMaintenanceCabinet)parent;
    private bool Installed => Cabinet.Modifications.HasLauncher;

    public override void Initialize(CompProperties properties) =>
        base.Initialize(((CompProperties_CabinetLauncher)properties).ForCabinet());

    internal static bool HasOpenSky(Thing cabinet)
    {
        if (cabinet?.Spawned != true) return false;
        Map map = cabinet.Map;
        foreach (IntVec3 cell in cabinet.OccupiedRect())
            if (!cell.InBounds(map) || map.roofGrid.Roofed(cell)) return false;
        return true;
    }

    private void SetFuelVisibility(bool visible)
    {
        Props.showFuelGizmo = Props.showAllowAutoRefuelToggle = visible;
        Props.drawFuelGaugeInMap = false;
    }

    internal void SetInstalled(bool installed)
    {
        SetFuelVisibility(installed);
        TargetFuelLevel = installed ? Props.fuelCapacity : 0f;
        allowAutoRefuel = installed;
    }

    public override void PostExposeData()
    {
        // CompRefuelable resets the saved auto-refuel choice at PostLoadInit
        // when its toggle is hidden. Restore visibility before that check.
        if (Scribe.mode == LoadSaveMode.PostLoadInit) SetFuelVisibility(Installed);
        base.PostExposeData();
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        if (Installed) SetFuelVisibility(true); // Preserve saved target and auto-refuel preference.
        else SetInstalled(false);
    }

    public override void PostDraw()
    {
        if (Installed) base.PostDraw();
    }

    public override string CompInspectStringExtra()
    {
        if (!Installed) return null;
        string details = base.CompInspectStringExtra();
        return HasOpenSky(parent) ? details : details + "\n" + "DMS2_LaunchRoofed".Translate();
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (!parent.Spawned || parent.Faction != Faction.OfPlayer || !Installed) yield break;
        foreach (var gizmo in base.CompGetGizmosExtra()) yield return gizmo;
        for (int i = 0; i < Cabinet.Capacity; i++)
        {
            int index = i;
            var pawn = Cabinet.OccupantAt(index);
            if (pawn == null) continue;
            string label = "DMS2_Launch".Translate();
            var launch = new Command_Action
            {
                defaultLabel = Cabinet.Capacity == 1 ? label : "DMS2_CabinetBayGizmoLabel".Translate(index + 1, label).ToString(),
                defaultDesc = "DMS2_LaunchDesc".Translate(pawn.LabelShortCap, Cost),
                icon = MaintenanceDefOf.DMS2_CabinetLauncher.uiIcon,
                groupable = false,
                action = () => ChooseLanding(index, pawn)
            };
            if (Blocked(index, pawn) is string reason) launch.Disable(reason);
            yield return launch;
        }
    }

    private string Blocked(int index, Pawn pawn)
    {
        if (!Installed || !Cabinet.Operational) return "DMS2_LaunchOffline".Translate();
        if (!HasOpenSky(parent)) return "DMS2_LaunchRoofed".Translate();
        if (Cabinet.OccupantAt(index) != pawn || pawn.DeadOrDowned || pawn.InMentalState ||
            pawn.Faction != Faction.OfPlayer) return "DMS2_LaunchUnavailable".Translate();
        if (Fuel < Cost) return "DMS2_LaunchFuel".Translate(Cost);
        return null;
    }

    private void ChooseLanding(int index, Pawn pawn)
    {
        Map map = parent.Map;
        bool Valid(LocalTargetInfo t) => map != null && map == Find.CurrentMap && parent.Map == map &&
            t.IsValid && CabinetMechFlyer.CanLand(t.Cell, map, pawn);
        Find.Targeter.BeginTargeting(TargetingParameters.ForCell(), t =>
        {
            if (!Valid(t)) return;
            if (Blocked(index, pawn) is string reason)
            {
                Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (!CabinetMechFlyer.TryLaunch(Cabinet, index, pawn, t.Cell)) return;
            Hediff_MechMaintenance.UpdateService(pawn, false, false);
            Cabinet.FinishDeparture(index);
            ConsumeFuel(Cost);
            CabinetMechFlyer.Burst(Cabinet.BayDrawCenter(index, parent.DrawPos), map);
        }, highlightAction: t =>
        {
            if (Valid(t)) GenDraw.DrawTargetHighlight(t);
        }, targetValidator: t =>
        {
            if (Valid(t)) return true;
            Messages.Message("DMS2_LaunchInvalid".Translate(), MessageTypeDefOf.RejectInput, false);
            return false;
        }, mouseAttachment: MaintenanceDefOf.DMS2_CabinetLauncher.uiIcon);
    }
}

public sealed class CabinetMechFlyer : PawnFlyer
{
    private Effecter jets;

    // PawnFlyer.MakeFlyer expects a spawned pawn. Initialize the same two
    // serialized fields without spawning a docked mech at the cabinet door.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "destCell")]
    private static extern ref IntVec3 Destination(PawnFlyer flyer);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "flightDistance")]
    private static extern ref float FlightDistance(PawnFlyer flyer);

    internal static bool TryLaunch(Building_MechMaintenanceCabinet cabinet, int index, Pawn pawn, IntVec3 target)
    {
        if (!CompCabinetLauncher.HasOpenSky(cabinet)) return false;
        var flyer = (CabinetMechFlyer)ThingMaker.MakeThing(MaintenanceDefOf.DMS2_CabinetFlyer);
        flyer.startVec = cabinet.BayDrawCenter(index, cabinet.DrawPos);
        flyer.startVec.y = pawn.def.Altitude;
        Destination(flyer) = target;
        // The duration covers two vertical legs regardless of horizontal range.
        FlightDistance(flyer) = 2f * flyer.def.pawnFlyer.heightFactor;
        var source = cabinet.GetDirectlyHeldThings();
        var cargo = flyer.GetDirectlyHeldThings();
        if (!source.TryTransferToContainer(pawn, cargo)) return false;
        try
        {
            GenSpawn.Spawn(flyer, flyer.startVec.ToIntVec3(), cabinet.Map, Rot4.South);
            if (flyer.Spawned) pawn.Rotation = Rot4.South;
            return flyer.Spawned;
        }
        finally
        {
            if (!flyer.Spawned) cargo.TryTransferToContainer(pawn, source);
        }
    }

    // The pawn stays inside one saved flyer across both legs. A visual height
    // offset lets the launch work even at the northern edge of the map.
    private bool Descending => ticksFlying * 2 >= ticksFlightTime;
    private Vector3 Ground => Descending ? Destination(this).ToVector3Shifted() : startVec;
    private float Lift
    {
        get
        {
            float t = Mathf.Clamp01(ticksFlying / (float)System.Math.Max(1, ticksFlightTime));
            float progress = 1f - Mathf.Abs(2f * t - 1f);
            return progress + 0.08f * GenMath.InverseParabola(progress);
        }
    }

    public override Vector3 DrawPos
    {
        get
        {
            Vector3 pos = Ground;
            pos.y = def.Altitude;
            pos.z += Lift * def.pawnFlyer.heightFactor;
            return pos;
        }
    }

    public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
    {
        // PawnFlyer normally interpolates the pawn all the way across the map.
        // Keep the shadow at the launch bay or the drop point instead.
        if (Lift >= 0.97f) return;
        FlyingThing?.DynamicDrawPhaseAt(phase, DrawPos, flip);
        if (phase != DrawPhase.Draw || def.pawnFlyer.ShadowMaterial == null) return;
        Vector3 shadow = Ground;
        shadow.y = AltitudeLayer.Shadows.AltitudeFor();
        float scale = Mathf.Lerp(1f, 0.35f, Lift);
        var matrix = Matrix4x4.TRS(shadow, Quaternion.identity, new Vector3(scale, 1f, scale));
        Graphics.DrawMesh(MeshPool.plane10, matrix, def.pawnFlyer.ShadowMaterial, 0);
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        jets?.Cleanup();
        base.Destroy(mode);
    }

    internal static bool CanLand(IntVec3 cell, Map map, Pawn pawn) =>
        cell.InBounds(map) && !cell.Fogged(map) && cell.GetFirstPawn(map) == null &&
        map.roofGrid.RoofAt(cell)?.isThickRoof != true &&
        (pawn != null ? cell.StandableBy(map, pawn) : cell.Standable(map));

    internal static void Burst(Vector3 center, Map map)
    {
        for (int i = 0; i < 12; i++)
        {
            Vector3 p = center + Gen.RandomHorizontalVector(1.1f);
            if (!p.ToIntVec3().InBounds(map)) continue;
            FleckMaker.ThrowSmoke(p, map, Rand.Range(1.1f, 2.2f));
            if (i % 2 == 0) FleckMaker.ThrowDustPuff(p, map, Rand.Range(1.5f, 2.8f));
        }
    }

    protected override void TickInterval(int delta)
    {
        if (ticksFlying < ticksFlightTime)
        {
            bool wasDescending = Descending;
            ticksFlying = System.Math.Min(ticksFlightTime, ticksFlying + delta);
            if (Descending != wasDescending)
            {
                Position = Destination(this);
                jets?.Cleanup();
                jets = null;
            }
            Vector3 pos = DrawPos;
            if (Lift < 0.97f && pos.ToIntVec3().InBounds(Map))
            {
                if (jets == null)
                {
                    jets = MaintenanceDefOf.JumpMechFlightEffect.Spawn();
                    jets.Trigger(this, TargetInfo.Invalid);
                }
                jets.EffectTick(this, TargetInfo.Invalid);
                if (ticksFlying % 3 == 0) FleckMaker.ThrowSmoke(pos, Map, 0.95f);
            }
            if (ticksFlying < ticksFlightTime) return;
        }
        else if (!this.IsHashIntervalTick(30, delta)) return;

        // A building or another pawn can arrive in the meantime. Keep the
        // original pawn in the saved flyer until a drop actually succeeds.
        if (TryLandNear(Destination(this)) || TryLandNear(startVec.ToIntVec3())) Destroy();
    }

    private bool TryLandNear(IntVec3 center)
    {
        foreach (IntVec3 cell in GenRadial.RadialCellsAround(center, 6f, true))
        {
            if (!CanLand(cell, Map, FlyingPawn)) continue;
            Thing cargo = FlyingThing;
            if (!GetDirectlyHeldThings().TryDrop(cargo, cell, Map, ThingPlaceMode.Direct,
                    out _, playDropSound: false)) continue;
            if (cargo is Pawn pawn) Building_MechMaintenanceCabinet.CompleteDeployment(pawn, Rotation, true);
            MaintenanceDefOf.DropPod_Impact_Mechanoid.PlayOneShot(new TargetInfo(cell, Map));
            Burst(cell.ToVector3Shifted(), Map);
            return true;
        }
        return false;
    }
}
