using System.Linq;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

// Finish a drop that was already in progress in a pre-flyer save.
public sealed class OrbitalDropMeteor : Skyfaller
{
    protected override void Impact()
    {
        Pawn passenger = innerContainer.OfType<Pawn>().FirstOrDefault();
        base.Impact();
        if (passenger is not { Spawned: true }) return;
        Building_MechMaintenanceCabinet.CompleteDeployment(passenger, Rot4.South, true);
        CabinetMechFlyer.Burst(passenger.Position.ToVector3Shifted(), passenger.Map);
    }
}
