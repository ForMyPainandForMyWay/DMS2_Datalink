using System.Collections.Generic;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

public abstract class CompProperties_OrbitalTransmitter : CompProperties_DataLinkNode
{
    public float activePowerConsumption;
}

public sealed class CompProperties_OrbitalAntenna : CompProperties_OrbitalTransmitter
{
    public CompProperties_OrbitalAntenna()
    {
        compClass = typeof(CompOrbitalAntenna);
        nodeKind = DataLinkNodeKind.UplinkAntenna;
    }
}

// Both ends draw their active wattage only while carrying a real mech link.
// Transmission is transient. Loaded buildings start idle until the next refresh.
public abstract class CompOrbitalTransmitter : CompDataNode
{
    private int lastTransmission = -1;
    protected bool Transmitting => lastTransmission >= 0;
    internal void DebugSetTransmitting(bool active)
    {
        if (!Prefs.DevMode || !parent.Spawned) return;
        if (active && IsPowered) NotifyTransmitting(Find.TickManager.TicksGame);
        else StandBy();
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        StandBy();
    }

    public override void CompTick()
    {
        base.CompTick();
        // Allow every target map a full refresh period, regardless of map tick order.
        if (Transmitting && (!IsPowered ||
            Find.TickManager.TicksGame - lastTransmission > DataLinkNetManager.LinkCheckInterval))
            StandBy();
    }

    internal void NotifyTransmitting(int now)
    {
        if (lastTransmission == now) return;
        var power = parent.GetComp<CompPowerTrader>();
        power.PowerOutput = -((CompProperties_OrbitalTransmitter)props).activePowerConsumption;
        lastTransmission = now;
    }

    protected virtual void StandBy()
    {
        lastTransmission = -1;
        var power = parent.GetComp<CompPowerTrader>();
        if (power != null) power.PowerOutput = -power.Props.PowerConsumption;
    }
}

public sealed class CompOrbitalAntenna : CompOrbitalTransmitter
{
    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (DataLinkDefOf.DMS2_DataLink_AsteroidRelay == null || !parent.Spawned ||
            parent.Faction != Faction.OfPlayer || !IsPowered) yield break;

        var relays = CompAsteroidRelay.AvailableForAssignment();
        if (relays.Count == 0) yield break;
        yield return new Command_Action
        {
            defaultLabel = "DMS2_RelayAssign".Translate(),
            defaultDesc = "DMS2_UplinkAssignDesc".Translate() +
                (relays.Count == 1 ? "\n\n" + relays[0].AssignmentLabel : ""),
            icon = DataLinkDefOf.DMS2_DataLink_AsteroidRelay.uiIcon,
            groupable = false,
            action = () =>
            {
                if (relays.Count == 1)
                {
                    relays[0].ChooseDestination(this);
                    return;
                }
                var options = new List<FloatMenuOption>();
                foreach (var relay in relays)
                    options.Add(new FloatMenuOption(relay.AssignmentLabel, () => relay.ChooseDestination(this)));
                Find.WindowStack.Add(new FloatMenu(options));
            }
        };
    }
}
