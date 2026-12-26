using RimWorld;
using Verse;

namespace DMS2_Datalink;

internal static class NetworkOverlayUtility
{
    // The architect menu selects a Designator_Build rather than placing a
    // selectable Thing. Resolve its target so network overlays can preview the
    // existing network while a cable or pipe blueprint is being positioned.
    internal static ThingDef SelectedBuildDef()
    {
        return Find.DesignatorManager?.SelectedDesignator is Designator_Build build
            ? build.PlacingDef as ThingDef
            : null;
    }
}
