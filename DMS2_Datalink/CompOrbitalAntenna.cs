using RimWorld;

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

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        power = parent.GetComp<CompPowerTrader>();
        RefreshPowerDraw();
    }

    public override void CompTick()
    {
        base.CompTick();
        RefreshPowerDraw();
    }

    private void RefreshPowerDraw()
    {
        if (power == null) return;

        var antennaProps = (CompProperties_OrbitalAntenna)props;
        float powerConsumption = GameCondition_OrbitalRelay.IsActiveOn(parent.Map)
            ? antennaProps.activePowerConsumption
            : power.Props.PowerConsumption;
        power.PowerOutput = -powerConsumption;
    }
}
