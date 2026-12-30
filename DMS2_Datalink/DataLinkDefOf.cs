using RimWorld;
using Verse;

namespace DMS2_Datalink;

[DefOf]
public static class DataLinkDefOf
{
    public static HediffDef DMS2_DataLink_WirelessLatency;
    public static HediffDef DMS2_DataLink_WirelessLatency_AP24;
    public static HediffDef DMS2_DataLink_WirelessLatency_AP5;
    public static HediffDef DMS2_DataLink_WirelessLatency_AP6;
    public static HediffDef DMS2_DataLink_WirelessLatency_MLO;
    public static HediffDef DMS2_DataLink_WirelessLatency_SatelliteHijack;
    public static HediffDef DMS2_DataLink_WirelessLatency_RelayFacility;
    public static HediffDef DMS2_DataLink_NetworkAdapter;
    public static HediffDef DMS2_DataLink_NetworkAdapter_MLO;
    public static JobDef DMS2_UseCommsConsoleDataLink;
    public static GameConditionDef DMS2_DataLink_OrbitalRelay;
    public static GameConditionDef DMS2_DataLink_OrbitalRelayFacility;
    [MayRequireOdyssey] public static ThingDef DMS2_DataLink_AsteroidRelay;
    [MayRequireOdyssey] public static GameConditionDef DMS2_DataLink_AsteroidCoverage;
    [MayRequireOdyssey] public static HediffDef DMS2_DataLink_WirelessLatency_Asteroid;

    static DataLinkDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(DataLinkDefOf));
    }
}
