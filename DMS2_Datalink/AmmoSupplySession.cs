using System;
using System.Linq;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

public sealed class AmmoSupplySession : IExposable
{
    private Thing reloadingWeapon;
    private int finishTick;
    private int lastEnemyTick;
    private bool ownsTurretReload;
    private Effecter reloadEffecter;
    private string statusKey;
    internal string Status => statusKey?.Translate().ToString();

    public void Cancel(Thing building)
    {
        if (ownsTurretReload) CeAmmoAdapter.SetReloading(building, false);
        ownsTurretReload = false;
        reloadingWeapon = null;
        finishTick = 0;
        statusKey = null;
        ClearReloadEffect();
    }

    private void ClearReloadEffect()
    {
        if (reloadEffecter == null) return;
        reloadEffecter.Cleanup();
        reloadEffecter = null;
    }

    private void UpdateReloadProgress(Thing building, int now)
    {
        reloadEffecter ??= EffecterDefOf.ProgressBar.Spawn();
        reloadEffecter.EffectTick(new TargetInfo(building), TargetInfo.Invalid);
        if (reloadEffecter.children.Count == 0 ||
            reloadEffecter.children[0] is not SubEffecter_ProgressBar bar || bar.mote == null) return;
        int duration = Math.Max(1, CeAmmoAdapter.ReloadTicks(CeAmmoAdapter.Ammo(reloadingWeapon)));
        bar.mote.progress = Math.Clamp(1f - (float)(finishTick - now) / duration, 0f, 1f);
        bar.mote.offsetZ = -0.5f;
        bar.mote.alwaysShow = false;
    }

    public void Tick(CompBuildingModifications consumer, int now, Pawn pawn = null)
    {
        Thing building = consumer.parent;
        if (building is Building_MechMaintenanceCabinet && pawn == null)
        { Cancel(building); statusKey = "DMS2_CabinetWaitingForMech"; return; }
        try
        {
            if (reloadingWeapon == null) { statusKey = null; ClearReloadEffect(); }
            if (pawn != null) CeAmmoAdapter.RecoverWeapon(pawn);
            if (!CeAmmoAdapter.Available) { statusKey = "DMS2_ModuleRequiresCE"; return; }
            MaintenanceNet network = consumer.HasOnlineAmmoSupply ? consumer.net : null;
            // Backpack weapons still generate reserve requests during repairs.
            // Wait for manipulation before handling them, including an in-progress reload.
            Thing[] weapons = pawn != null
                ? CeAmmoAdapter.Weapons(pawn, includeInventory: pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)).ToArray()
                : new[] { CeAmmoAdapter.TurretGun(building) };
            if (building is Building_Turret turret)
            {
                lastEnemyTick = Math.Max(lastEnemyTick, turret.LastAttackTargetTick);
                if (turret.CurrentTarget.IsValid || turret.AttackVerb?.Bursting == true) lastEnemyTick = now;
            }

            if (reloadingWeapon != null)
            {
                if (!weapons.Contains(reloadingWeapon) || reloadingWeapon.Destroyed) Cancel(building);
                else if (now >= finishTick)
                {
                    ThingComp ammo = CeAmmoAdapter.Ammo(reloadingWeapon);
                    bool loaded = ammo != null && CeAmmoAdapter.Load(pawn, ammo, network);
                    Cancel(building);
                    statusKey = loaded ? "DMS2_AmmoLoaded" : "DMS2_AmmoLoadFailed";
                }
                else
                {
                    statusKey = "DMS2_AmmoLoading";
                    UpdateReloadProgress(building, now);
                }
            }

            if (pawn != null)
            {
                if (network != null) CeAmmoAdapter.FillReserves(pawn, network);
                CeAmmoAdapter.SelectCarriedTurretAmmo(pawn, weapons);
            }
            if (reloadingWeapon != null) return;
            foreach (Thing weapon in weapons)
            {
                ThingComp ammo = CeAmmoAdapter.Ammo(weapon);
                CeAmmoAdapter.PrepareAmmoSelection(pawn, ammo, network);
                if (!CeAmmoAdapter.NeedsReload(ammo)) continue;
                if (pawn == null && (CeAmmoAdapter.Bool(building, "isReloading") ||
                    building.Map.reservationManager.IsReserved(building) || building is Building_Turret { AttackVerb.Bursting: true })) continue;
                if (pawn == null && CeAmmoAdapter.Loaded(ammo) > 0 && now - lastEnemyTick < CeAmmoAdapter.PeaceTicks(ammo))
                { statusKey = "DMS2_AmmoWaitingForCombatEnd"; continue; }
                if (!CeAmmoAdapter.CanSupply(pawn, ammo, network))
                { statusKey = "DMS2_AmmoUnavailable"; continue; }
                reloadingWeapon = weapon;
                finishTick = now + CeAmmoAdapter.ReloadTicks(ammo);
                ownsTurretReload = building is Building_Turret;
                if (ownsTurretReload) CeAmmoAdapter.SetReloading(building, true);
                statusKey = "DMS2_AmmoLoading";
                UpdateReloadProgress(building, now);
                return;
            }
            statusKey ??= "DMS2_AmmoStandby";
        }
        catch (Exception error)
        {
            Cancel(building);
            statusKey = "DMS2_AmmoError";
            Log.ErrorOnce("[DMS2] 自动供弹失败：" + error, building.thingIDNumber ^ 0xADF1);
        }
    }

    public void ExposeData()
    {
        Scribe_References.Look(ref reloadingWeapon, "supplyReloadingWeapon");
        Scribe_Values.Look(ref finishTick, "supplyReloadFinishTick");
        Scribe_Values.Look(ref lastEnemyTick, "supplyLastEnemyTick");
        Scribe_Values.Look(ref ownsTurretReload, "supplyOwnsTurretReload");
    }
}
