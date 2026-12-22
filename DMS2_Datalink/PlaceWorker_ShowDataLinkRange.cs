using Verse;

namespace DMS2_Datalink;

public class PlaceWorker_ShowDataLinkRange : PlaceWorker
{
    public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map, Thing thingToIgnore = null,
        Thing thing = null)
    {
        //return base.AllowsPlacing(checkingDef, loc, rot, map, thingToIgnore, thing);
        if (checkingDef is ThingDef def && def.comps != null)
        {
            for (int i = 0; i < def.comps.Count; i++)
            {
                if (def.comps[i] is CompProperties_CompDataTrader props && props.RadioRange > 0)
                    GenDraw.DrawRadiusRing(loc, props.RadioRange);
            }
        }
        return AcceptanceReport.WasAccepted;
    }
}