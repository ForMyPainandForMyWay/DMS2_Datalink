using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS2_Datalink;

public sealed class BuildingModificationDef : Def
{
    public ThingDef installationItem;
    public float workToInstall = 300f;
    public float workToUninstall = 100f;
    public int constructionSkill = 3;
    public bool enablesAmmoSupply;
    public bool enablesDataLink;
    public bool enablesRepairs;
    public bool enablesLaunch;
    public bool enablesOrbitalDrop;
    public bool enablesEco;
    public bool enablesPowerSaving;
    public bool enablesSolar;
    public bool enablesCamouflage;
    public float extraPowerConsumption;
    public float solarWattsPerCell;
    public bool onMaintenanceCabinets;
    public bool onMechChargers;
    public bool onPowerConsumers;
    public bool onCeTurrets;
    public bool requiresCE;

    // Installation follows the same research as the item's manufacturing recipe.
    internal ResearchProjectDef MissingResearch
    {
        get
        {
            RecipeMakerProperties recipe = installationItem?.recipeMaker;
            if (recipe?.researchPrerequisite is { IsFinished: false } single) return single;
            if (recipe?.researchPrerequisites != null)
                foreach (ResearchProjectDef project in recipe.researchPrerequisites)
                    if (!project.IsFinished) return project;
            return null;
        }
    }

    public override IEnumerable<string> ConfigErrors()
    {
        foreach (string error in base.ConfigErrors()) yield return error;
        if (installationItem == null) yield return "installationItem is required";
    }
}

public sealed class CompProperties_BuildingModifications : CompProperties_MaintenancePort
{
    public CompProperties_BuildingModifications() => compClass = typeof(CompBuildingModifications);
}

public sealed class CompBuildingModifications : CompMaintenancePort
{
    private List<BuildingModificationDef> installed = new();
    private List<BuildingModificationDef> desired = new();
    public readonly AmmoSupplySession supply = new();
    private List<AmmoSupplySession> additionalSupplies;
    private Graphic camouflageGraphic;
    private BuildingCamouflageDef camouflageMapping;

    internal AmmoSupplySession SupplyAt(int index)
    {
        if (index == 0) return supply;
        additionalSupplies ??= new();
        while (additionalSupplies.Count < index) additionalSupplies.Add(new AmmoSupplySession());
        return additionalSupplies[index - 1];
    }

    internal void CancelSupply()
    {
        supply.Cancel(parent);
        if (additionalSupplies != null)
            foreach (AmmoSupplySession session in additionalSupplies) session.Cancel(parent);
    }

    internal void TickSupply(int now)
    {
        if (parent is Building_MechMaintenanceCabinet cabinet)
        {
            for (int i = 0; i < cabinet.Capacity; i++)
                SupplyAt(i).Tick(this, now, cabinet.OccupantAt(i));
        }
        else supply.Tick(this, now);
    }

    public bool HasAmmoFeeder => installed.Any(def => def?.enablesAmmoSupply == true);
    internal bool HasOnlineAmmoSupply => HasAmmoFeeder && Powered && net?.HasOnlineTerminal == true;
    public bool HasDataLink => installed.Any(def => def?.enablesDataLink == true);
    public bool HasLauncher => installed.Any(def => def?.enablesLaunch == true);
    public bool HasOrbitalDrop => installed.Any(def => def?.enablesOrbitalDrop == true);
    public bool UsesLaunchFuel => HasLauncher || HasOrbitalDrop;
    public bool HasRepairModule => installed.Any(def => def?.enablesRepairs == true);
    public bool HasEcoModule => installed.Any(def => def?.enablesEco == true);
    public bool HasPowerSaving => installed.Any(def => def?.enablesPowerSaving == true);
    public bool HasSolarModule => installed.Any(def => def?.enablesSolar == true);
    public bool HasCamouflage => installed.Any(def => def?.enablesCamouflage == true);
    public BuildingCamouflageDef CamouflageMapping => HasCamouflage ? BuildingCamouflageDef.For(parent?.def) : null;
    public bool IsCamouflaged => CamouflageMapping != null;
    public Graphic CamouflageGraphic
    {
        get
        {
            BuildingCamouflageDef mapping = CamouflageMapping;
            if (mapping == null) return null;
            if (camouflageGraphic == null || camouflageMapping != mapping)
            {
                camouflageMapping = mapping;
                camouflageGraphic = BuildingCamouflageUtility.CreateGraphic(parent, mapping);
            }
            return camouflageGraphic;
        }
    }
    public float ExtraPowerConsumption => installed.Sum(def => def?.extraPowerConsumption ?? 0f);
    public float SolarWattsPerCell => installed.Sum(def => def?.solarWattsPerCell ?? 0f);
    public override bool Connects => HasAmmoFeeder;
    public IEnumerable<BuildingModificationDef> Available => DefDatabase<BuildingModificationDef>.AllDefsListForReading
        .Where(Supports);
    public bool Installed(BuildingModificationDef def) => installed.Contains(def);
    public bool Desired(BuildingModificationDef def) => desired.Contains(def);
    internal bool DebugSetInstalled(BuildingModificationDef def, bool install)
    {
        if (!Prefs.DevMode || !parent.Spawned || parent.Faction != Faction.OfPlayer || !Supports(def)) return false;
        if (install && def.requiresCE && !CeAmmoAdapter.Available) return false;
        // Finish first so the normal desired-state setter can keep an installed
        // component even when its manufacturing research is still locked.
        if (Installed(def) != install) FinishModification(def, install);
        if (Installed(def) != install) return false;
        SetDesired(def, install);
        return Desired(def) == install;
    }

    internal string LocationRestriction(BuildingModificationDef def)
    {
        if (def.enablesLaunch && !CompCabinetLauncher.HasOpenSky(parent)) return "DMS2_LaunchRoofed";
        if (def.enablesOrbitalDrop && !OrbitalDrop.InSpace(parent.Map)) return "DMS2_DropSpaceOnly";
        return null;
    }

    internal bool CanInstall(BuildingModificationDef def) =>
        def.MissingResearch == null && LocationRestriction(def) == null;

    public BuildingModificationDef PendingInstallFor(Thing item)
    {
        foreach (BuildingModificationDef def in Available)
            if (Desired(def) && !Installed(def) && def.installationItem == item?.def && CanInstall(def))
                return def;
        return null;
    }
    public BuildingModificationDef PendingUninstall()
    {
        foreach (BuildingModificationDef def in Available)
            if (Installed(def) && !Desired(def)) return def;
        return null;
    }

    private bool Supports(BuildingModificationDef def)
    {
        if (def == null) return false;
        // Camouflage is deliberately opt-in by exact building definition:
        // being a power consumer or a maintenance cabinet is not sufficient.
        if (def.enablesCamouflage) return BuildingCamouflageDef.For(parent?.def) != null;
        if (def.onMaintenanceCabinets && parent is Building_MechMaintenanceCabinet) return true;
        if (def.onMechChargers && parent is Building_MechCharger) return true;
        if (def.onPowerConsumers && parent.TryGetComp<CompPowerTrader>() != null) return true;
        if (def.onCeTurrets &&
            (Installed(def) || (CeAmmoAdapter.Available && CeAmmoAdapter.SupportsAutomaticTurret(parent.def))))
            return true;
        return false;
    }

    public float AdjustPowerOutput(float powerOutput)
    {
        float solarOutput = 0f;
        if (HasSolarModule && parent != null && parent.Spawned)
        {
            Map map = parent.Map;
            int area = 0;
            int unroofed = 0;
            foreach (IntVec3 cell in parent.OccupiedRect())
            {
                area++;
                if (!map.roofGrid.Roofed(cell)) unroofed++;
            }
            float skyGlow = map.skyManager?.CurSkyGlow ?? 0f;
            solarOutput = BuildingPowerMath.SolarOutput(SolarWattsPerCell, area, skyGlow, unroofed);
        }
        return BuildingPowerMath.AdjustedPowerOutput(powerOutput, ExtraPowerConsumption, HasPowerSaving, solarOutput);
    }

    public void SetDesired(BuildingModificationDef def, bool value)
    {
        if (value && (!Supports(def) || (def.requiresCE && !CeAmmoAdapter.Available))) return;
        if (value && !Installed(def) && !CanInstall(def)) return;
        if (value) { if (!desired.Contains(def)) desired.Add(def); }
        else desired.Remove(def);
    }

    public void FinishModification(BuildingModificationDef def, bool install)
    {
        if (install && LocationRestriction(def) != null) return;
        bool affectsFuel = def.enablesLaunch || def.enablesOrbitalDrop;
        bool hadTank = affectsFuel && UsesLaunchFuel;
        if (install) { if (!installed.Contains(def)) installed.Add(def); }
        else installed.Remove(def);
        if (def.enablesAmmoSupply)
        {
            CancelSupply();
            parent.Map?.GetComponent<MaintenanceNetManager>().MarkDirty();
        }
        if (affectsFuel && hadTank != UsesLaunchFuel)
            parent.GetComp<CompCabinetLauncher>()?.SetInstalled(UsesLaunchFuel);
        if (def.enablesDataLink)
            parent.TryGetComp<CompMaintenanceCabinetDataLink>()?.RefreshNetworkEligibility();
        if (def.enablesCamouflage) BuildingCamouflageUtility.NotifyChanged(this, install);
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        CancelSupply();
        base.PostDeSpawn(map, mode);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Collections.Look(ref installed, "installedBuildingModifications", LookMode.Def);
        Scribe_Collections.Look(ref desired, "desiredBuildingModifications", LookMode.Def);
        supply.ExposeData();
        if (parent is Building_MaintenanceCabinetRow)
            Scribe_Collections.Look(ref additionalSupplies, "additionalBaySupplies", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            installed ??= new(); desired ??= new();
            installed.RemoveAll(def => def == null); desired.RemoveAll(def => def == null);
        }
    }

    public override string CompInspectStringExtra()
    {
        // All cabinet sizes show per-bay supply status in the maintenance tab.
        if (parent is Building_MechMaintenanceCabinet || !HasAmmoFeeder) return null;
        string text = base.CompInspectStringExtra();
        if (supply.Status is string status)
            text += "\n" + "DMS2_MaintenanceStatusLine".Translate("DMS2_CabinetAmmoSupply".Translate(), status);
        return text;
    }
}

// Applies retrofit power draw, energy saving and solar generation on top of
// the host's normally computed PowerOutput.
[HarmonyPatch(typeof(CompPowerTrader), nameof(CompPowerTrader.PowerOutput), MethodType.Getter)]
public static class Patch_BuildingModificationPower
{
    public static void Postfix(CompPowerTrader __instance, ref float __result)
    {
        CompBuildingModifications mods = __instance?.parent?.TryGetComp<CompBuildingModifications>();
        if (mods != null) __result = mods.AdjustPowerOutput(__result);
    }
}

// Installed before map things are constructed, including things restored from old saves.
[HarmonyPatch(typeof(DefGenerator), nameof(DefGenerator.GenerateImpliedDefs_PreResolve))]
public static class Patch_RegisterRetrofitTargets
{
    public static void Postfix()
    {
        foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            if (!SupportsModifications(def)) continue;
            def.comps ??= new();
            if (!def.comps.Any(props => props.compClass == typeof(CompBuildingModifications)))
                def.comps.Add(new CompProperties_BuildingModifications());
            def.inspectorTabs ??= new();
            if (!def.inspectorTabs.Contains(typeof(ITab_BuildingModifications)))
            {
                def.inspectorTabs.Add(typeof(ITab_BuildingModifications));
                def.inspectorTabsResolved ??= new();
                def.inspectorTabsResolved.Add(InspectTabManager.GetSharedInstance(typeof(ITab_BuildingModifications)));
            }
        }
    }

    private static bool SupportsModifications(ThingDef def)
    {
        if (def?.thingClass == null || !typeof(Building).IsAssignableFrom(def.thingClass)) return false;
        if (typeof(Building_MechCharger).IsAssignableFrom(def.thingClass)) return true;
        if (CeAmmoAdapter.Available && CeAmmoAdapter.SupportsAutomaticTurret(def)) return true;
        if (def.comps == null) return false;
        foreach (CompProperties props in def.comps)
        {
            if (props is CompProperties_Power power &&
                typeof(CompPowerTrader).IsAssignableFrom(power.compClass) &&
                !typeof(CompPowerPlant).IsAssignableFrom(power.compClass) &&
                power.PowerConsumption >= 0f)
                return true;
        }
        return false;
    }
}

public sealed class ITab_BuildingModifications : ITab
{
    private const float Margin = 17f;
    private const float HeadingHeight = 27f;
    private const float RowHeight = 46f;
    private const float CheckColumnWidth = 98f;

    public ITab_BuildingModifications() { labelKey = "DMS2_Modifications"; }
    public override bool IsVisible => SelThing?.Faction == Faction.OfPlayer && SelThing.TryGetComp<CompBuildingModifications>() != null;

    protected override void UpdateSize()
    {
        base.UpdateSize();
        int count = SelThing?.TryGetComp<CompBuildingModifications>()?.Available.Count() ?? 0;
        size = new Vector2(390f, 2f * Margin + HeadingHeight + count * RowHeight);
    }

    protected override void FillTab()
    {
        CompBuildingModifications comp = SelThing?.TryGetComp<CompBuildingModifications>();
        if (comp == null) return;
        Rect inner = new Rect(0f, 0f, size.x, size.y).ContractedBy(Margin);
        float checkX = inner.xMax - CheckColumnWidth;
        Text.Font = GameFont.Tiny;
        Widgets.Label(new Rect(inner.x + 6f, inner.y, checkX - inner.x - 6f, HeadingHeight), "DMS2_Module".Translate());
        Widgets.Label(new Rect(checkX, inner.y, CheckColumnWidth, HeadingHeight), "DMS2_InstallModule".Translate());
        Widgets.DrawLineHorizontal(inner.x, inner.y + HeadingHeight - 4f, inner.width);

        Text.Font = GameFont.Small;
        float y = inner.y + HeadingHeight;
        int index = 0;
        foreach (BuildingModificationDef def in comp.Available)
        {
            Rect row = new(inner.x, y, inner.width, RowHeight);
            if (index++ % 2 != 0) Widgets.DrawLightHighlight(row);
            Widgets.DrawHighlightIfMouseover(row);
            bool wanted = comp.Desired(def);
            bool installed = comp.Installed(def);
            bool requiresCE = def.requiresCE && !CeAmmoAdapter.Available;
            string restriction = comp.LocationRestriction(def);
            ResearchProjectDef missing = installed ? null : def.MissingResearch;
            string statusKey = installed
                ? wanted ? "DMS2_ModuleInstalled" : "DMS2_ModulePendingRemoval"
                : wanted ? "DMS2_ModulePendingInstall" : "DMS2_ModuleNotInstalled";
            if (requiresCE && !installed) statusKey = "DMS2_ModuleRequiresCE";
            TaggedString status = missing == null ? statusKey.Translate()
                : "DMS2_ModuleRequiresResearch".Translate(missing.LabelCap);
            if (restriction != null && (!installed || wanted)) status = restriction.Translate();

            Widgets.ThingIcon(new Rect(row.x + 5f, row.y + 4f, 38f, 38f), def.installationItem);
            Rect label = new(row.x + 50f, row.y + 3f, checkX - row.x - 56f, 23f);
            Widgets.Label(label, def.LabelCap.ToString().Truncate(label.width));
            Text.Font = GameFont.Tiny;
            using (new TextBlock(ColoredText.SubtleGrayColor))
                Widgets.Label(new Rect(label.x, row.y + 26f, row.xMax - label.x - 40f, 19f), status);
            Text.Font = GameFont.Small;

            Widgets.Checkbox(new Vector2(row.xMax - 34f, row.y + 11f), ref wanted,
                disabled: (requiresCE || missing != null || (restriction != null && !installed)) && !wanted, paintable: true);
            if (wanted != comp.Desired(def)) comp.SetDesired(def, wanted);
            string tip = $"{def.LabelCap}\n\n{def.description}";
            if (missing != null) tip += "\n\n" + "DMS2_ModuleRequiresResearch".Translate(missing.LabelCap);
            if (restriction != null) tip += "\n\n" + restriction.Translate();
            if (requiresCE) tip += $"\n\n{"DMS2_ModuleRequiresCE".Translate()}";
            TooltipHandler.TipRegion(row, tip);
            y += RowHeight;
        }
    }
}
