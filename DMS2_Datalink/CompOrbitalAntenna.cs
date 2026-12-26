using RimWorld;
using Verse;

namespace DMS2_Datalink;

public sealed class CompProperties_OrbitalAntenna : CompProperties_DataLinkNode
{
    public float activePowerConsumption;

    public CompProperties_OrbitalAntenna()
    {
        compClass = typeof(CompOrbitalAntenna);
        nodeKind = DataLinkNodeKind.UplinkAntenna;
    }
}

public sealed class CompOrbitalAntenna : CompDataNode
{
    private CompPowerTrader power;
    private int lastTransmission = -1;

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        power = parent.GetComp<CompPowerTrader>();
        lastTransmission = -1;
        SetTransmitting(false);
    }

    public override void CompTick()
    {
        base.CompTick();
        // Allow every target map a full refresh period, regardless of map tick order.
        if (lastTransmission >= 0 && (!IsPowered ||
            Find.TickManager.TicksGame - lastTransmission > DataLinkNetManager.LinkCheckInterval))
        {
            lastTransmission = -1;
            SetTransmitting(false);
        }
    }

    internal void NotifyTransmitting(int now)
    {
        if (lastTransmission < 0) SetTransmitting(true);
        lastTransmission = now;
    }

    private void SetTransmitting(bool active)
    {
        if (power == null) return;

        var antennaProps = (CompProperties_OrbitalAntenna)props;
        float powerConsumption = active
            ? antennaProps.activePowerConsumption
            : power.Props.PowerConsumption;
        power.PowerOutput = -powerConsumption;
    }
}
