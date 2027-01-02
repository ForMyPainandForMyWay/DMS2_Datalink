using RimWorld;
using Verse;

namespace DMS2_Datalink;

[DefOf]
public static class MaintenanceDefOf
{
    public static ThingDef DMS2_MechMaintenanceCabinet;
    public static ThingDef DMS2_MechMaintenanceCabinetRow;
    public static ThingDef DMS2_MechMaintenanceCabinetMediumRow;
    public static ThingDef DMS2_MechMaintenanceCabinetLargeRow;
    public static ThingDef DMS2_MechMaintenanceCabinetMedium;
    public static ThingDef DMS2_MechMaintenanceCabinetLarge;
    public static ThingDef DMS2_CabinetFlyer;
    public static ThingDef DMS2_CabinetLauncher;
    [MayRequireOdyssey] public static ThingDef DMS2_OrbitalDropModule;
    [MayRequireOdyssey] public static ThingDef DMS2_OrbitalMechFlyer;
    public static ThingDef Tungsteel;
    [MayRequireOdyssey] public static JobDef DMS2_RefuelOrbitalDrop;
    public static EffecterDef JumpMechFlightEffect;
    public static SoundDef DropPod_Impact_Mechanoid;
    public static ThingDef DMS2_MaintenancePipe;
    public static ThingDef DMS2_MaintenanceHiddenPipe;
    public static ThingDef DMS2_MaintenanceTerminal;
    public static MechWorkModeDef DMS2_AutoMaintenance;
    public static JobDef DMS2_EnterMaintenanceCabinet;
    public static JobDef DMS2_RepairCabinetMech;
    public static JobDef DMS2_SupplyCabinetMech;
    public static WorkGiverDef DMS2_CabinetAmmoHauling;
    public static JobDef DMS2_StartMaintenanceCargo;
    public static JobDef DMS2_LoadMaintenanceCargo;
    public static WorkGiverDef DMS2_MaintenanceCargoHauling;
    public static WorkGiverDef DMS2_MaintenanceCargoStart;
    public static HediffDef DMS2_MechMaintenance;
    public static HediffDef DMS2_MechReady;
    public static HediffDef DMS2_BattlefieldDeploymentBoost;

    static MaintenanceDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(MaintenanceDefOf));
    }
}
