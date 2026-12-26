using System.Linq;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

internal static class MaintenanceRepairs
{
    public static Hediff_Injury FindInjury(Pawn pawn) => pawn.health.hediffSet.hediffs
        .OfType<Hediff_Injury>()
        .Where(injury => injury.Severity > 0f && !injury.IsPermanent())
        .MaxBy(injury => injury.Severity);

    public static Apparel FindDamagedArmor(Pawn pawn) => pawn.apparel?.WornApparel
        .Where(apparel => apparel.def.useHitPoints && apparel.HitPoints < apparel.MaxHitPoints &&
            (apparel.GetStatValue(StatDefOf.ArmorRating_Sharp) > 0f ||
             apparel.GetStatValue(StatDefOf.ArmorRating_Blunt) > 0f ||
             apparel.GetStatValue(StatDefOf.ArmorRating_Heat) > 0f))
        .MinBy(apparel => (float)apparel.HitPoints / apparel.MaxHitPoints);

    public static void RepairPoint(Pawn pawn)
    {
        if (FindInjury(pawn) is Hediff_Injury injury)
            injury.Heal(1f);
        else if (FindDamagedArmor(pawn) is Apparel armor)
            armor.HitPoints++;
    }
}
