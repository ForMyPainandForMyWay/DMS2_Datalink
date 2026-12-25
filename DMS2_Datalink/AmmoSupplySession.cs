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
    public string status;

    public void Cancel(Thing building)
    {
        if (ownsTurretReload) CeAmmoAdapter.SetReloading(building, false);
        ownsTurretReload = false;
        reloadingWeapon = null;
        finishTick = 0;
        status = null;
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

    public void Tick(CompBuildingModifications consumer, int now)
    {
        Thing building = consumer.parent;
        if (!CeAmmoAdapter.Available) { status = "自动供弹：需要 Combat Extended"; return; }
        Pawn pawn = (building as Building_MechMaintenanceCabinet)?.Occupant;
        if (building is Building_MechMaintenanceCabinet && pawn == null)
        { Cancel(building); status = "自动供弹：等待机兵入柜"; return; }
        try
        {
            if (reloadingWeapon == null) { status = null; ClearReloadEffect(); }
            if (pawn != null) CeAmmoAdapter.RecoverWeapon(pawn);
            Thing[] weapons = pawn != null ? CeAmmoAdapter.Weapons(pawn).ToArray() : new[] { CeAmmoAdapter.TurretGun(building) };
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
                    bool loaded = ammo != null && CeAmmoAdapter.Load(pawn, ammo, consumer.net);
                    Cancel(building);
                    status = loaded ? "自动供弹：已装填" : "自动供弹：缺少指定弹种或背包空间";
                }
                else
                {
                    status = "自动供弹：装填中";
                    UpdateReloadProgress(building, now);
                }
            }

            if (pawn != null) CeAmmoAdapter.FillReserves(pawn, consumer.net);
            if (reloadingWeapon != null) return;
            foreach (Thing weapon in weapons)
            {
                ThingComp ammo = CeAmmoAdapter.Ammo(weapon);
                CeAmmoAdapter.PrepareAmmoSelection(pawn, ammo, consumer.net);
                if (!CeAmmoAdapter.NeedsReload(ammo)) continue;
                if (pawn == null && (CeAmmoAdapter.Bool(building, "isReloading") ||
                    building.Map.reservationManager.IsReserved(building) || building is Building_Turret { AttackVerb.Bursting: true })) continue;
                if (pawn == null && CeAmmoAdapter.Loaded(ammo) > 0 && now - lastEnemyTick < CeAmmoAdapter.PeaceTicks(ammo))
                { status = "自动供弹：等待脱离战斗"; continue; }
                if (!CeAmmoAdapter.CanSupply(pawn, ammo, consumer.net))
                { status = "自动供弹：缺少指定弹种"; continue; }
                reloadingWeapon = weapon;
                finishTick = now + CeAmmoAdapter.ReloadTicks(ammo);
                ownsTurretReload = building is Building_Turret;
                if (ownsTurretReload) CeAmmoAdapter.SetReloading(building, true);
                status = "自动供弹：装填中";
                UpdateReloadProgress(building, now);
                return;
            }
            status ??= "自动供弹：待命";
        }
        catch (Exception error)
        {
            Cancel(building);
            status = "自动供弹：弹药接口异常";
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
