using RimWorld;
using Verse;

namespace DMS2_Datalink;

public sealed class Hediff_MechMaintenance : Hediff
{
    private double progress;
    private int lastUpdateTick = -1;
    private bool receivingMaintenance;
    private bool completed;

    public override bool ShouldRemove => completed || (!receivingMaintenance && progress <= 0d);
    internal float Progress => (float)progress;
    internal static void DebugSetProgress(Pawn mech, float value, bool powered)
    {
        if (!Prefs.DevMode || mech?.health == null || mech.Dead) return;
        var ready = mech.health.hediffSet.GetFirstHediffOfDef(MaintenanceDefOf.DMS2_MechReady);
        if (ready != null)
        {
            if (value >= 1f) return;
            mech.health.RemoveHediff(ready);
        }
        UpdateService(mech, powered, true);
        if (mech.health.hediffSet.GetFirstHediffOfDef(MaintenanceDefOf.DMS2_MechMaintenance)
            is not Hediff_MechMaintenance maintenance) return;
        maintenance.progress = value;
        maintenance.lastUpdateTick = Find.TickManager.TicksGame;
        maintenance.Settle();
    }
    public override string SeverityLabel => Progress.ToStringPercent();
    public override TextureAndColor StateIcon => CachedTexture.Get("UI/Icons/DMSDataLink/MechMaintenance");

    public void SetReceivingMaintenance(bool value)
    {
        Settle();
        receivingMaintenance = value;
    }

    public override void PostAdd(DamageInfo? dinfo)
    {
        base.PostAdd(dinfo);
        lastUpdateTick = Find.TickManager.TicksGame;
    }

    public override void TickInterval(int delta)
    {
        base.TickInterval(delta);
        Settle();
    }

    public void Settle()
    {
        if (completed || pawn == null || pawn.Dead) return;
        int now = Find.TickManager.TicksGame;
        if (lastUpdateTick < 0) lastUpdateTick = now;
        progress = MaintenanceProgress.Advance(progress, now - lastUpdateTick, receivingMaintenance);
        lastUpdateTick = now;
        Severity = (float)progress;
        if (progress < 1d) return;

        completed = true;
        pawn.abilities ??= new Pawn_AbilityTracker(pawn);
        if (!pawn.health.hediffSet.HasHediff(MaintenanceDefOf.DMS2_MechReady))
            pawn.health.AddHediff(MaintenanceDefOf.DMS2_MechReady);
        pawn.health.RemoveHediff(this);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref progress, "maintenanceProgress", 0d);
        Scribe_Values.Look(ref lastUpdateTick, "maintenanceLastUpdateTick", -1);
        Scribe_Values.Look(ref receivingMaintenance, "receivingMaintenance", false);
        Scribe_Values.Look(ref completed, "maintenanceCompleted", false);
    }

    public static void UpdateService(Pawn pawn, bool active, bool allowStart)
    {
        if (pawn?.health == null || pawn.Dead) return;
        var maintenance = pawn.health.hediffSet.GetFirstHediffOfDef(
            MaintenanceDefOf.DMS2_MechMaintenance) as Hediff_MechMaintenance;
        if (pawn.health.hediffSet.HasHediff(MaintenanceDefOf.DMS2_MechReady))
        {
            if (maintenance != null) pawn.health.RemoveHediff(maintenance);
            return;
        }
        if (maintenance == null && allowStart)
        {
            maintenance = (Hediff_MechMaintenance)HediffMaker.MakeHediff(
                MaintenanceDefOf.DMS2_MechMaintenance, pawn);
            maintenance.receivingMaintenance = active;
            pawn.health.AddHediff(maintenance);
        }
        maintenance?.SetReceivingMaintenance(active);
    }
}

public sealed class Hediff_MechReady : Hediff
{
    public override TextureAndColor StateIcon => CachedTexture.Get("UI/Icons/DMSDataLink/MechReady");
}

public sealed class Hediff_BattlefieldBoost : HediffWithComps
{
    public override TextureAndColor StateIcon => CachedTexture.Get("UI/Icons/DMSDataLink/BattlefieldBoost");
}

public sealed class CompProperties_AbilityBattlefieldDeployment : CompProperties_AbilityEffect
{
    public CompProperties_AbilityBattlefieldDeployment()
    {
        compClass = typeof(CompAbilityEffect_BattlefieldDeployment);
    }
}

public sealed class CompAbilityEffect_BattlefieldDeployment : CompAbilityEffect
{
    public override bool GizmoDisabled(out string reason)
    {
        Pawn pawn = parent.pawn;
        if (!pawn.Spawned || pawn.Dead || pawn.Downed ||
            !pawn.health.hediffSet.HasHediff(MaintenanceDefOf.DMS2_MechReady))
        {
            reason = "DMS2_DeploymentRequiresReadyMech".Translate();
            return true;
        }
        reason = null;
        return false;
    }

    public override void Apply(LocalTargetInfo target, LocalTargetInfo dest)
    {
        if (GizmoDisabled(out _)) return;
        Pawn pawn = parent.pawn;
        Hediff ready = pawn.health.hediffSet.GetFirstHediffOfDef(MaintenanceDefOf.DMS2_MechReady);
        Hediff boost = pawn.health.hediffSet.GetFirstHediffOfDef(MaintenanceDefOf.DMS2_BattlefieldDeploymentBoost);
        if (boost == null)
            boost = pawn.health.AddHediff(MaintenanceDefOf.DMS2_BattlefieldDeploymentBoost);
        boost.TryGetComp<HediffComp_Disappears>()?.SetDuration(MaintenanceProgress.DeploymentDuration);
        pawn.health.RemoveHediff(ready);
        base.Apply(target, dest);
    }
}
