using RimWorld;
using Verse;

namespace DMS2_Datalink;

[DefOf]
public static class DataLinkDefOf
{
    public static HediffDef DMS2_DataLink_WirelessLatency;
    public static HediffDef DMS2_DataLink_NetworkAdapter;
    public static JobDef DMS2_UseDataConsole;

    static DataLinkDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(DataLinkDefOf));
    }
}
