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
    public bool requiresCE;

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

    public bool HasAmmoFeeder => installed.Any(def => def.enablesAmmoSupply);
    public bool HasDataLink => installed.Any(def => def.enablesDataLink);
    public override bool Connects => HasAmmoFeeder;
    public IEnumerable<BuildingModificationDef> Available => DefDatabase<BuildingModificationDef>.AllDefsListForReading;
    public bool Installed(BuildingModificationDef def) => installed.Contains(def);
    public bool Desired(BuildingModificationDef def) => desired.Contains(def);
    public BuildingModificationDef Pending => Available.FirstOrDefault(def => Installed(def) != Desired(def));

    public void SetDesired(BuildingModificationDef def, bool value)
    {
        if (value && def.requiresCE && !CeAmmoAdapter.Available) return;
        if (value) { if (!desired.Contains(def)) desired.Add(def); }
        else desired.Remove(def);
    }

    public void FinishModification(BuildingModificationDef def, bool install)
    {
        if (install) { if (!installed.Contains(def)) installed.Add(def); }
        else installed.Remove(def);
        supply.Cancel(parent);
        parent.TryGetComp<CompMaintenanceCabinetDataLink>()?.RefreshNetworkEligibility();
        parent.Map?.GetComponent<MaintenanceNetManager>().MarkDirty();
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        supply.Cancel(parent);
        base.PostDeSpawn(map, mode);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Collections.Look(ref installed, "installedBuildingModifications", LookMode.Def);
        Scribe_Collections.Look(ref desired, "desiredBuildingModifications", LookMode.Def);
        supply.ExposeData();
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            installed ??= new(); desired ??= new();
            installed.RemoveAll(def => def == null); desired.RemoveAll(def => def == null);
        }
    }

    public override string CompInspectStringExtra()
    {
        if (!HasAmmoFeeder) return null;
        string text = base.CompInspectStringExtra();
        if (parent is not Building_MechMaintenanceCabinet && !supply.status.NullOrEmpty())
            text += "\n" + supply.status;
        return text;
    }
}

// Installed before map things are constructed, including things restored from old saves.
[HarmonyPatch(typeof(DefGenerator), nameof(DefGenerator.GenerateImpliedDefs_PreResolve))]
public static class Patch_RegisterTurretModifications
{
    public static void Postfix()
    {
        foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            if (!CeAmmoAdapter.SupportsAutomaticTurret(def)) continue;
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
}

public sealed class ITab_BuildingModifications : ITab
{
    public ITab_BuildingModifications() { labelKey = "DMS2_Modifications"; }
    public override bool IsVisible => SelThing?.Faction == Faction.OfPlayer && SelThing.TryGetComp<CompBuildingModifications>() != null;

    protected override void UpdateSize()
    {
        base.UpdateSize();
        int count = SelThing?.TryGetComp<CompBuildingModifications>()?.Available.Count() ?? 0;
        size = new Vector2(300f, 44f + count * 28f);
    }

    protected override void FillTab()
    {
        CompBuildingModifications comp = SelThing?.TryGetComp<CompBuildingModifications>();
        if (comp == null) return;
        Rect inner = new Rect(0f, 0f, size.x, size.y).ContractedBy(17f);
        inner.yMin += 10f;
        Text.Font = GameFont.Small;
        var listing = new Listing_Standard();
        listing.Begin(inner);
        foreach (BuildingModificationDef def in comp.Available)
        {
            Rect row = listing.GetRect(28f);
            Widgets.DrawHighlightIfMouseover(row);
            bool wanted = comp.Desired(def);
            bool disabled = def.requiresCE && !CeAmmoAdapter.Available;
            bool installed = comp.Installed(def);
            Widgets.CheckboxLabeled(row, def.LabelCap, ref wanted, disabled,
                installed ? TrainingCardUtility.LearnedTrainingTex : null,
                installed ? TrainingCardUtility.LearnedNotTrainingTex : null,
                placeCheckboxNearText: false, paintable: true);
            if (wanted != comp.Desired(def)) comp.SetDesired(def, wanted);
            TooltipHandler.TipRegion(row, def.description);
        }
        listing.End();
    }
}
