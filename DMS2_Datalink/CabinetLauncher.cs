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
    internal static int FuelCost(bool orbital) => orbital ? OrbitalDrop.FuelCost : Cost;
    internal readonly OrbitalMetalTank Metal = new();
    private Building_MechMaintenanceCabinet Cabinet => (Building_MechMaintenanceCabinet)parent;
    private bool Installed => Cabinet.Modifications.UsesLaunchFuel;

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
        Metal.ExposeData();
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
        if (Cabinet.Modifications.HasLauncher && !HasOpenSky(parent))
            details += "\n" + "DMS2_LaunchRoofed".Translate();
        if (Cabinet.Modifications.HasOrbitalDrop)
        {
            details += "\n" + "DMS2_DropMetalLevel".Translate(Metal.Amount, OrbitalMetalTank.Capacity);
            if (!OrbitalDrop.InSpace(parent.Map)) details += "\n" + "DMS2_DropSpaceOnly".Translate();
        }
        return details;
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (!parent.Spawned || parent.Faction != Faction.OfPlayer || !Installed) yield break;
        foreach (var gizmo in base.CompGetGizmosExtra()) yield return gizmo;
        if (Cabinet.Modifications.HasOrbitalDrop && Find.Selector.SelectedObjects.Count == 1)
            yield return new Gizmo_OrbitalMetal(Metal);
        if (CabinetDeploymentQueue.MultiSelected(Cabinet)) yield break;
        for (int i = 0; i < Cabinet.Capacity; i++)
        {
            int index = i;
            var pawn = Cabinet.OccupantAt(index);
            if (pawn == null) continue;
            if (Cabinet.Modifications.HasLauncher) yield return LaunchCommand(index, pawn, false);
            if (Cabinet.Modifications.HasOrbitalDrop) yield return LaunchCommand(index, pawn, true);
        }
    }

    internal static ThingDef Module(bool orbital) =>
        orbital ? MaintenanceDefOf.DMS2_OrbitalDropModule : MaintenanceDefOf.DMS2_CabinetLauncher;

    private Command_Action LaunchCommand(int index, Pawn pawn, bool orbital)
    {
        string label = (orbital ? "DMS2_OrbitalDrop" : "DMS2_Launch").Translate();
        var module = Module(orbital);
        Map source = parent.Map;
        var launch = new Command_Action
        {
            defaultLabel = Cabinet.Capacity == 1 ? label : "DMS2_CabinetBayGizmoLabel".Translate(index + 1, label).ToString(),
            defaultDesc = orbital
                ? "DMS2_OrbitalDropDesc".Translate(pawn.LabelShortCap, OrbitalDrop.FuelCost, OrbitalDrop.MetalCost)
                : "DMS2_LaunchDesc".Translate(pawn.LabelShortCap, Cost),
            icon = module.uiIcon, defaultIconColor = module.uiIconColor, groupable = false,
            action = () =>
            {
                if (orbital)
                    OrbitalDrop.ChooseDestination(source,
                        destination => ChooseLanding(index, pawn, source, destination),
                        () => source == null || source.Disposed || parent.Map != source
                            ? "DMS2_DropSourceLost".Translate()
                            : SingleBlocked(index, pawn, true));
                else ChooseLanding(index, pawn, source, source);
            }
        };
        string reason = SingleBlocked(index, pawn, orbital);
        if (reason != null) launch.Disable(reason);
        return launch;
    }

    internal string Blocked(int index, Pawn pawn, bool orbital)
    {
        if (!Cabinet.Operational || !(orbital ? Cabinet.Modifications.HasOrbitalDrop : Cabinet.Modifications.HasLauncher))
            return (orbital ? "DMS2_DropOffline" : "DMS2_LaunchOffline").Translate();
        if (orbital && !OrbitalDrop.InSpace(parent.Map)) return "DMS2_DropSpaceOnly".Translate();
        if (!orbital && !HasOpenSky(parent)) return "DMS2_LaunchRoofed".Translate();
        if (Cabinet.OccupantAt(index) != pawn || pawn.DeadOrDowned || pawn.InMentalState ||
            pawn.Faction != Faction.OfPlayer) return "DMS2_LaunchUnavailable".Translate();
        if (Fuel < FuelCost(orbital)) return "DMS2_LaunchFuel".Translate(FuelCost(orbital));
        if (orbital && Metal.Amount < OrbitalDrop.MetalCost) return OrbitalDrop.MissingMetal;
        if (parent.Map.GetComponent<CabinetDeploymentQueue>()?.Pending(pawn) == true)
            return "DMS2_BatchPending".Translate();
        return null;
    }

    private string SingleBlocked(int index, Pawn pawn, bool orbital)
    {
        if (Blocked(index, pawn, orbital) is string reason) return reason;
        var queue = parent.Map.GetComponent<CabinetDeploymentQueue>();
        if (Fuel - queue.ReservedFuel(Cabinet) < FuelCost(orbital))
            return "DMS2_LaunchFuel".Translate(FuelCost(orbital));
        return orbital && Metal.Amount - queue.ReservedMetal(Cabinet) < OrbitalDrop.MetalCost
            ? OrbitalDrop.MissingMetal : null;
    }

    internal string Launch(int index, Pawn pawn, IntVec3 cell, Map destination, bool queued, bool follow)
    {
        Map map = parent.Map;
        bool orbital = destination != map;
        string reason = queued ? Blocked(index, pawn, orbital) : SingleBlocked(index, pawn, orbital);
        if (reason != null) return reason;
        if (orbital && !OrbitalDrop.CanTarget(destination)) return "DMS2_DropMapMissing".Translate();
        if (!CabinetMechFlyer.CanLand(cell, destination, pawn)) return "DMS2_LaunchInvalid".Translate();
        bool launched = orbital
            ? OrbitalMechFlyer.TakeOff(Cabinet, index, pawn, destination, cell, follow)
            : CabinetMechFlyer.TryLaunch(Cabinet, index, pawn, cell);
        if (!launched) return "DMS2_LaunchUnavailable".Translate();
        if (orbital) Metal.Amount -= OrbitalDrop.MetalCost;
        ConsumeFuel(FuelCost(orbital));
        Hediff_MechMaintenance.UpdateService(pawn, false, false);
        Cabinet.FinishDeparture(index);
        if (!orbital) CabinetMechFlyer.Burst(Cabinet.BayDrawCenter(index, parent.DrawPos), map);
        else if (follow) CameraJumper.TryJump(Cabinet.Position, map, CameraJumper.MovementMode.Cut);
        return null;
    }

    private void ChooseLanding(int index, Pawn pawn, Map source, Map map)
    {
        bool orbital = source != map;
        bool Valid(LocalTargetInfo t) => map != null && map == Find.CurrentMap && parent.Map == source &&
            (!orbital || OrbitalDrop.CanTarget(map)) &&
            t.IsValid && CabinetMechFlyer.CanLand(t.Cell, map, pawn);
        Find.Targeter.BeginTargeting(TargetingParameters.ForCell(), t =>
        {
            if (!Valid(t)) return;
            if (Launch(index, pawn, t.Cell, map, queued: false, follow: orbital) is string reason)
                Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
        }, highlightAction: t =>
        {
            if (Valid(t)) GenDraw.DrawTargetHighlight(t);
        }, targetValidator: t =>
        {
            if (Valid(t)) return true;
            Messages.Message("DMS2_LaunchInvalid".Translate(), MessageTypeDefOf.RejectInput, false);
            return false;
        }, mouseAttachment: Module(orbital).uiIcon);
    }
}

public sealed class CabinetMechFlyer : PawnFlyer
{
    // The Biotech jump effect emits flame and glow for 14 ticks and smoke
    // for 16. Start the second burst close enough to see it at the drop site.
    private const int BurnTicks = 16;
    private Effecter jets;
    // Optional visuals only. No CE projectile, ammo or assembly reference.
    private readonly FleckDef rocketFlame = DefDatabase<FleckDef>.GetNamedSilentFail("Fleck_CERocketFlame");
    private readonly FleckDef rocketTrail = DefDatabase<FleckDef>.GetNamedSilentFail("Fleck_CERocketSmokeTrail");
    private readonly FleckDef rocketSmoke = DefDatabase<FleckDef>.GetNamedSilentFail("Fleck_CERocketSmoke");
    private Vector3? lastSmoke;
    private bool emitLongSmoke;

    // PawnFlyer.MakeFlyer expects a spawned pawn. Initialize the same two
    // serialized fields without spawning a docked mech at the cabinet door.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "destCell")]
    internal static extern ref IntVec3 Destination(PawnFlyer flyer);
    internal IntVec3 LandingCell => Destination(this);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "flightDistance")]
    internal static extern ref float FlightDistance(PawnFlyer flyer);

    internal static bool TryLaunch(Building_MechMaintenanceCabinet cabinet, int index, Pawn pawn, IntVec3 target)
    {
        if (!CompCabinetLauncher.HasOpenSky(cabinet)) return false;
        return SpawnFlight(cabinet, pawn, cabinet.Map, cabinet.BayDrawCenter(index, cabinet.DrawPos), target);
    }

    private static bool SpawnFlight(Building_MechMaintenanceCabinet cabinet, Pawn pawn, Map destination,
        Vector3 start, IntVec3 target)
    {
        var flyer = (CabinetMechFlyer)ThingMaker.MakeThing(MaintenanceDefOf.DMS2_CabinetFlyer);
        flyer.startVec = start;
        flyer.startVec.y = pawn.def.Altitude;
        Destination(flyer) = target;
        FlightDistance(flyer) = (target.ToVector3Shifted() - flyer.startVec).MagnitudeHorizontal();
        var source = cabinet.GetDirectlyHeldThings();
        var cargo = flyer.GetDirectlyHeldThings();
        if (!source.TryTransferToContainer(pawn, cargo)) return false;
        try
        {
            GenSpawn.Spawn(flyer, flyer.startVec.ToIntVec3(), destination, Rot4.South);
            if (flyer.Spawned) pawn.Rotation = Rot4.South;
            return flyer.Spawned;
        }
        finally
        {
            if (!flyer.Spawned) cargo.TryTransferToContainer(pawn, source);
        }
    }

    private float Progress(int tick) => Mathf.Clamp01(tick / (float)System.Math.Max(1, ticksFlightTime));
    private Vector3 GroundAt(float t) => Vector3.Lerp(startVec, Destination(this).ToVector3Shifted(), t);
    private float Lift(float t) => 4f * t * (1f - t);

    private float ArcHeight
    {
        get
        {
            float height = Mathf.Clamp(FlightDistance(this) * 0.4f, 3f, def.pawnFlyer.heightFactor);
            if (Map == null) return height;
            // Projected height points north. Limit the whole parabola, not
            // individual frames, so it never flattens against the map edge.
            float north = Map.Size.z - 0.05f;
            float clearance = Mathf.Sqrt(Mathf.Max(0f, north - startVec.z)) +
                Mathf.Sqrt(Mathf.Max(0f, north - Destination(this).ToVector3Shifted().z));
            return Mathf.Min(height, 0.25f * clearance * clearance);
        }
    }

    private Vector3 PositionAt(int tick)
    {
        float t = Progress(tick);
        Vector3 pos = GroundAt(t);
        pos.y = def.Altitude;
        pos.z += Lift(t) * ArcHeight;
        return pos;
    }

    public override Vector3 DrawPos => PositionAt(ticksFlying);

    public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
    {
        FlyingThing?.DynamicDrawPhaseAt(phase, DrawPos, flip);
        if (phase != DrawPhase.Draw || def.pawnFlyer.ShadowMaterial == null) return;
        float t = Progress(ticksFlying);
        Vector3 shadow = GroundAt(t);
        shadow.y = AltitudeLayer.Shadows.AltitudeFor();
        float scale = Mathf.Lerp(1f, 0.35f, Lift(t));
        var matrix = Matrix4x4.TRS(shadow, Quaternion.identity, new Vector3(scale, 1f, scale));
        Graphics.DrawMesh(MeshPool.plane10, matrix, def.pawnFlyer.ShadowMaterial, 0);
    }

    internal static bool CanLand(IntVec3 cell, Map map, Pawn pawn) =>
        cell.InBounds(map) && !cell.Fogged(map) && cell.GetFirstPawn(map) == null &&
        map.roofGrid.RoofAt(cell)?.isThickRoof != true &&
        (pawn != null ? cell.StandableBy(map, pawn) : cell.Standable(map));

    internal static void Burst(Vector3 center, Map map)
    {
        // Exhaust vents radially. Leave a clear center for the pawn and use
        // short-lived puffs instead of a persistent column across the map.
        for (int i = 0; i < 16; i++)
        {
            float angle = i * 22.5f + Rand.Range(-8f, 8f);
            Vector3 pos = center + Vector3.forward.RotatedBy(angle) * Rand.Range(0.45f, 0.8f);
            if (!pos.ToIntVec3().InBounds(map)) continue;
            var puff = FleckMaker.GetDataStatic(pos, map, i % 2 == 0 ? FleckDefOf.AirPuff : FleckDefOf.DustPuff,
                Rand.Range(1.6f, 2.6f));
            puff.velocityAngle = angle;
            puff.velocitySpeed = Rand.Range(1.6f, 3.8f);
            puff.rotationRate = Rand.Range(-70f, 70f);
            puff.solidTimeOverride = 0.15f;
            map.flecks.CreateFleck(puff);
        }
    }

    private void TickJets()
    {
        int elapsed = ticksFlying * 2 >= ticksFlightTime ? ticksFlying - (ticksFlightTime - BurnTicks) : ticksFlying;
        if (rocketFlame != null && rocketTrail != null && rocketSmoke != null)
        {
            if (elapsed == 0) MaintenanceDefOf.JumpMechFlightEffect.Spawn().Trigger(this, TargetInfo.Invalid).Cleanup();
            if (ticksFlying > 0) EmitRocketTrail();
            return;
        }
        if (elapsed < 0 || elapsed >= BurnTicks)
        {
            StopJets();
            return;
        }

        // Attach the native effect to the flyer so its particles follow DrawPos.
        // On reload resume the particles without replaying the flash and sound.
        jets ??= MaintenanceDefOf.JumpMechFlightEffect.Spawn();
        if (elapsed == 0) jets.Trigger(this, TargetInfo.Invalid);
        else if (DrawPos.ToIntVec3().InBounds(Map)) jets.EffectTick(this, TargetInfo.Invalid);
    }

    private void EmitRocketTrail()
    {
        // Reconstruct the last segment from saved flight time, including on
        // the first tick after loading. Exhaust trails the local tangent.
        Vector3 current = DrawPos;
        if (!current.ShouldSpawnMotesAt(Map, drawOffscreen: false)) return;
        Vector3 step = current - PositionAt(ticksFlying - 1);
        float length = step.magnitude;
        if (length < 0.001f) return;
        // Shorten the offset as projected motion reverses on north/south shots.
        Vector3 nozzle = current - step * Mathf.Min(0.4f / length, Mathf.Min(2, ticksFlying - 1));
        if (!nozzle.ToIntVec3().InBounds(Map)) return;

        // Reduce overlap on slow, short hops, especially near the apex.
        int samples = Mathf.Clamp(Mathf.CeilToInt(length * 10f), 1, 7);
        for (int i = 0; i < samples; i++)
        {
            Vector3 point = nozzle - step * (i / (float)samples);
            if (!point.ToIntVec3().InBounds(Map)) continue;
            var glow = FleckMaker.GetDataStatic(point, Map, rocketFlame);
            for (int j = 0; j < 3; j++) Map.flecks.CreateFleck(glow);
        }

        // Space smoke by distance so a near-stationary mech stays visible.
        if (lastSmoke.HasValue && (nozzle - lastSmoke.Value).sqrMagnitude < 0.45f * 0.45f) return;
        var smoke = FleckMaker.GetDataStatic(nozzle, Map, emitLongSmoke ? rocketTrail : rocketSmoke, emitLongSmoke ? 2f : 1f);
        smoke.rotation = ticksFlying * 137.5f % 360f;
        Map.flecks.CreateFleck(smoke);
        lastSmoke = nozzle;
        emitLongSmoke = !emitLongSmoke;
    }

    private void StopJets()
    {
        jets?.Cleanup();
        jets = null;
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        StopJets();
        base.Destroy(mode);
    }

    protected override void TickInterval(int delta)
    {
        if (ticksFlying < ticksFlightTime)
        {
            TickJets();
            ticksFlying = System.Math.Min(ticksFlightTime, ticksFlying + delta);
            Position = GroundAt(Progress(ticksFlying)).ToIntVec3();
            if (ticksFlying < ticksFlightTime) return;
            StopJets();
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
