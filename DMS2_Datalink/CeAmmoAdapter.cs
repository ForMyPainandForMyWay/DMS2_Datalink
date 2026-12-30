using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fortified;
using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS2_Datalink;

// CE is optional for the cabinet. Keep its types behind a cached, narrow adapter.
public static class CeAmmoAdapter
{
    private static Type ammoUserType;
    private static Type ammoDefType;
    private static bool ammoUserTypeResolved;
    private static bool ammoDefTypeResolved;
    private static readonly Dictionary<(Type, string), MemberInfo> members = new();
    public static bool Available
    {
        get
        {
            if (!ammoUserTypeResolved)
            {
                ammoUserTypeResolved = true;
                ammoUserType = AccessTools.TypeByName("CombatExtended.CompAmmoUser");
            }
            return ammoUserType != null;
        }
    }

    public static object Get(object owner, string name)
    {
        if (owner == null) return null;
        var key = (owner.GetType(), name);
        if (!members.TryGetValue(key, out MemberInfo member))
        {
            for (Type type = key.Item1; type != null && member == null; type = type.BaseType)
                member = (MemberInfo)type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    ?? type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            members[key] = member;
        }
        return member is PropertyInfo property ? property.GetValue(owner) : (member as FieldInfo)?.GetValue(owner);
    }

    public static object Call(object owner, string name, params object[] args)
    {
        if (owner == null) return null;
        MethodInfo method = owner.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(method => method.Name == name && method.GetParameters().Length == args.Length &&
                method.GetParameters().Select((parameter, index) => args[index] == null || parameter.ParameterType.IsByRef ||
                    parameter.ParameterType.IsInstanceOfType(args[index])).All(value => value));
        return method?.Invoke(owner, args);
    }

    public static bool Bool(object owner, string name) => Get(owner, name) is true;
    public static int Int(object owner, string name, int fallback = 0) => Get(owner, name) is int value ? value : fallback;
    public static bool IsAmmo(ThingDef def)
    {
        if (def == null) return false;
        if (!ammoDefTypeResolved)
        {
            ammoDefTypeResolved = true;
            ammoDefType = AccessTools.TypeByName("CombatExtended.AmmoDef");
        }
        return ammoDefType?.IsInstanceOfType(def) == true;
    }

    public static ThingComp Ammo(Thing thing) => Available && thing is ThingWithComps withComps
        ? withComps.AllComps.FirstOrDefault(comp => ammoUserType.IsInstanceOfType(comp)) : null;
    public static ThingComp PawnComp(Pawn pawn, string fullName) => pawn?.AllComps.FirstOrDefault(comp => comp.GetType().FullName == fullName);
    public static Thing TurretGun(Thing building) => Get(building, "Gun") as Thing;

    public static bool SupportsAutomaticTurret(ThingDef def) => Available && def.thingClass != null &&
        typeof(Building_Turret).IsAssignableFrom(def.thingClass) &&
        def.comps?.Any(comp => typeof(CompMannable).IsAssignableFrom(comp.compClass)) != true &&
        def.building?.turretGunDef?.comps?.Any(comp => ammoUserType.IsAssignableFrom(comp.compClass) && Get(comp, "ammoSet") != null) == true;

    public static ThingDef SelectedAmmo(ThingComp ammo) => (Get(ammo, "SelectedAmmo") ?? Get(ammo, "CurrentAmmo")) as ThingDef;
    public static ThingDef[] CompatibleAmmo(ThingComp ammo)
    {
        object set = Get(ammo, "CurAmmoSet") ?? Get(Get(ammo, "Props"), "ammoSet");
        return Get(set, "ammoTypes") is IEnumerable links
            ? links.Cast<object>().Select(link => Get(link, "ammo") as ThingDef).Where(def => def != null).Distinct().ToArray()
            : System.Array.Empty<ThingDef>();
    }

    private static IDictionary Loadouts(Pawn pawn) => Get(PawnComp(pawn, "CombatExtended.CompMechAmmo"), "Loadouts") as IDictionary;
    private static bool HasSettings(IDictionary loadouts, IEnumerable<ThingDef> supported) =>
        loadouts != null && supported.Any(loadouts.Contains);

    public static void PrepareAmmoSelection(Pawn pawn, ThingComp ammo, MaintenanceNet network)
    {
        // Turrets retain their player-selected ammo. The any-type fallback is
        // for mechs with no magazine setting for this weapon's ammunition.
        if (pawn == null || ammo == null || !Bool(ammo, "UseAmmo")) return;
        ThingDef[] supported = CompatibleAmmo(ammo);
        IDictionary loadouts = Loadouts(pawn);
        bool configured = HasSettings(loadouts, supported);
        ThingDef[] allowed = configured
            ? supported.Where(def => loadouts.Contains(def) && Convert.ToInt32(loadouts[def]) > 0).ToArray()
            : supported;
        if (allowed.Length == 0) return;
        ThingDef current = Get(ammo, "CurrentAmmo") as ThingDef;
        // Keep an existing magazine usable; switching types requires unloading.
        if (Loaded(ammo) > 0 && allowed.Contains(current) &&
            (Loaded(ammo) >= MagSize(ammo) || InventoryCount(pawn, current) > 0 || network?.Peek(current) != null))
        { SetSelectedAmmo(ammo, current); return; }
        ThingDef selected = SelectedAmmo(ammo);
        if (configured && allowed.Contains(selected) && (InventoryCount(pawn, selected) > 0 || network?.Peek(selected) != null)) return;
        ThingDef available = pawn.inventory?.innerContainer.Select(thing => thing.def).FirstOrDefault(allowed.Contains)
            ?? network?.AmmoStacks().Select(thing => thing.def).FirstOrDefault(allowed.Contains);
        if (available != null) SetSelectedAmmo(ammo, available);
    }

    private static void SetSelectedAmmo(ThingComp ammo, ThingDef def) =>
        AccessTools.Property(ammo.GetType(), "SelectedAmmo")?.SetValue(ammo, def);
    public static int MagSize(ThingComp ammo) => Int(ammo, "MagSize");
    public static int Loaded(ThingComp ammo) => Int(ammo, "CurMagCount");
    public static bool NeedsReload(ThingComp ammo) => ammo != null && Bool(ammo, "UseAmmo") && Bool(ammo, "HasMagazine") && !Bool(ammo, "FullMagazine");
    public static int ReloadTicks(ThingComp ammo) => Math.Max(1, (int)Math.Ceiling(Convert.ToSingle(Get(ammo, "ReloadTime") ?? 1f) * 60f));
    public static int PeaceTicks(ThingComp ammo) => Math.Max(0, Int(ammo, "MinimalTicksAfterFight", 600));
    public static void SetReloading(Thing building, bool value) { if (building is Building_Turret) Call(building, "SetReloading", value); }

    public static void RefreshInventory(Pawn pawn) => Call(PawnComp(pawn, "CombatExtended.CompInventory"), "UpdateInventory");

    public static int Fits(Pawn pawn, Thing thing)
    {
        object inventory = PawnComp(pawn, "CombatExtended.CompInventory");
        if (inventory == null) return Math.Max(0, MassUtility.CountToPickUpUntilOverEncumbered(pawn, thing));
        Call(inventory, "UpdateInventory");
        object[] args = { thing, 0, false, false };
        return Call(inventory, "CanFitInInventory", args) is true ? (int)args[1] : 0;
    }

    public static IEnumerable<Thing> Weapons(Pawn pawn) => Weapons(pawn, includeInventory: true);

    internal static IEnumerable<Thing> Weapons(Pawn pawn, bool includeInventory)
    {
        var seen = new HashSet<Thing>();
        if (pawn.equipment != null)
            foreach (Thing weapon in pawn.equipment.AllEquipmentListForReading)
                if (seen.Add(weapon)) yield return weapon;
        if (includeInventory && pawn.inventory != null)
            foreach (Thing weapon in pawn.inventory.innerContainer)
                if (weapon.def.IsWeapon && seen.Add(weapon)) yield return weapon;
        foreach (CompMultipleTurretGun comp in TurretComps(pawn))
            foreach (SubTurret turret in comp.turrets)
                if (turret.turret != null && seen.Add(turret.turret)) yield return turret.turret;
    }

    private static IEnumerable<CompMultipleTurretGun> TurretComps(Pawn pawn)
    {
        foreach (CompMultipleTurretGun comp in pawn.GetComps<CompMultipleTurretGun>()) yield return comp;
        if (pawn.apparel != null)
            foreach (Apparel apparel in pawn.apparel.WornApparel)
                foreach (CompMultipleTurretGun comp in apparel.GetComps<CompMultipleTurretGun>()) yield return comp;
    }

    public static void RecoverWeapon(Pawn pawn)
    {
        if (pawn.equipment == null || pawn.equipment.Primary != null || pawn.inventory == null ||
            !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return;
        ThingWithComps weapon = pawn.inventory.innerContainer.OfType<ThingWithComps>()
            .Where(thing => thing.def.equipmentType == EquipmentType.Primary && thing.def.IsWeapon &&
                thing.TryGetComp<CompEquippable>() != null)
            .OrderByDescending(thing => thing.def.IsRangedWeapon)
            .FirstOrDefault(thing => EquipmentUtility.CanEquip(thing, pawn));
        if (weapon == null) return;
        pawn.equipment.AddEquipment((ThingWithComps)pawn.inventory.innerContainer.Take(weapon, 1));
        RefreshInventory(pawn);
    }

    // CE's mech magazine settings count the loaded magazine as part of the total.
    public static IEnumerable<AmmoReserveRequest<ThingDef>> ReserveRequests(Pawn pawn)
    {
        IDictionary loadouts = Loadouts(pawn);
        foreach (Thing weapon in Weapons(pawn))
        {
            ThingComp ammo = Ammo(weapon);
            if (ammo != null && Bool(ammo, "UseAmmo"))
            {
                int capacity = Math.Max(1, MagSize(ammo));
                ThingDef selected = SelectedAmmo(ammo);
                ThingDef current = Get(ammo, "CurrentAmmo") as ThingDef;
                ThingDef[] supported = CompatibleAmmo(ammo);
                if (HasSettings(loadouts, supported))
                {
                    foreach (ThingDef def in supported)
                    {
                        if (!loadouts.Contains(def)) continue;
                        int count = Math.Max(0, Convert.ToInt32(loadouts[def]));
                        int target = AmmoSupplyMath.TotalTarget(capacity, count, def == selected);
                        yield return new AmmoReserveRequest<ThingDef>(new[] { def },
                            AmmoSupplyMath.MissingReserve(target, current == def ? Loaded(ammo) : 0, 0));
                    }
                }
                else
                {
                    int target = AmmoSupplyMath.TotalTarget(capacity, AmmoReservePlanner.DefaultMagazines, true);
                    yield return new AmmoReserveRequest<ThingDef>(supported,
                        AmmoSupplyMath.MissingReserve(target, supported.Contains(current) ? Loaded(ammo) : 0, 0));
                }
            }
            if (weapon.TryGetComp<CompTurretProjectile>() is CompTurretProjectile direct)
            {
                foreach (var target in direct.ammoSettings)
                    if (target.Value > 0) yield return new AmmoReserveRequest<ThingDef>(new[] { target.Key }, target.Value);
                if (direct.ammoSettings.Count == 0)
                    yield return new AmmoReserveRequest<ThingDef>((direct.Props.AllAcceptedAmmo() ?? Enumerable.Empty<ThingDef>()).Where(IsAmmo),
                        Int(direct.Props, "defaultAmmoPickUp", 30));
            }
        }
    }

    public static int InventoryCount(Pawn pawn, ThingDef def) => pawn?.inventory?.innerContainer.TotalStackCountOfDef(def) ?? 0;

    internal static Dictionary<ThingDef, int> Carried(Pawn pawn) =>
        pawn.inventory.innerContainer.GroupBy(thing => thing.def)
            .ToDictionary(group => group.Key, group => group.Sum(thing => thing.stackCount));

    public static void FillReserves(Pawn pawn, MaintenanceNet network)
    {
        if (pawn.inventory == null) return;
        var carried = Carried(pawn);
        var stock = network.AmmoStacks().GroupBy(thing => thing.def)
            .ToDictionary(group => group.Key, group => group.Sum(thing => thing.stackCount));
        foreach (var target in AmmoReservePlanner.Plan(ReserveRequests(pawn), carried, stock))
        {
            int missing = target.Value;
            while (missing > 0 && network.Peek(target.Key) is Thing source)
            {
                int count = Math.Min(missing, Fits(pawn, source));
                if (count <= 0) break;
                Thing delivery = network.Take(target.Key, count);
                if (delivery == null) break;
                int accepted = pawn.inventory.innerContainer.TryAdd(delivery, delivery.stackCount);
                if (!delivery.Destroyed && delivery.holdingOwner == null) network.Return(delivery);
                missing -= accepted;
                RefreshInventory(pawn);
                if (accepted <= 0) break;
            }
        }
    }

    internal static void SelectCarriedTurretAmmo(Pawn pawn, IEnumerable<Thing> weapons)
    {
        if (pawn.inventory == null) return;
        foreach (Thing weapon in weapons)
        {
            if (weapon.TryGetComp<CompTurretProjectile>() is not CompTurretProjectile direct ||
                direct.ammoSettings.Count > 0 || direct.selectedAmmoDef == null ||
                InventoryCount(pawn, direct.selectedAmmoDef) > 0) continue;
            Thing available = pawn.inventory.innerContainer.FirstOrDefault(thing => direct.Props.AcceptsAmmo(thing.def));
            if (available != null) direct.selectedAmmoDef = available.def;
        }
    }

    public static bool CanSupply(Pawn pawn, ThingComp ammo, MaintenanceNet network)
    {
        ThingDef def = SelectedAmmo(ammo);
        return def != null && (InventoryCount(pawn, def) > 0 || network?.Peek(def) != null);
    }

    public static bool Load(Pawn pawn, ThingComp ammo, MaintenanceNet network)
    {
        PrepareAmmoSelection(pawn, ammo, network);
        ThingDef def = SelectedAmmo(ammo);
        if (def == null || !CanSupply(pawn, ammo, network)) return false;
        if (Loaded(ammo) > 0 && Get(ammo, "CurrentAmmo") != def)
        {
            // Preserve old rounds using CE's normal unload path. Avoid its overflow
            // drop fallback for an unspawned pawn, where a turret is not available.
            if (pawn != null && Get(ammo, "CurrentAmmo") is ThingDef oldDef)
            {
                Thing probe = ThingMaker.MakeThing(oldDef);
                probe.stackCount = Loaded(ammo);
                bool fits = Fits(pawn, probe) >= probe.stackCount;
                probe.Destroy();
                if (!fits) return false;
            }
            if (Call(ammo, "TryUnload", true) is not true) return false;
        }
        int missing = Math.Max(0, Int(ammo, "MissingToFullMagazine"));
        bool oneAtATime = Bool(Get(ammo, "Props"), "reloadOneAtATime");
        int wanted = oneAtATime ? Math.Min(1, missing) : missing;
        Thing delivery = null;
        if (pawn?.inventory != null)
        {
            Thing carried = pawn.inventory.innerContainer.FirstOrDefault(thing => thing.def == def);
            if (carried != null) delivery = pawn.inventory.innerContainer.Take(carried, Math.Min(wanted, carried.stackCount));
        }
        delivery ??= network?.Take(def, wanted);
        if (delivery == null) return false;
        int before = Loaded(ammo);
        try { Call(ammo, "LoadAmmo", delivery, false); }
        finally
        {
            if (!delivery.Destroyed && delivery.holdingOwner == null)
            {
                if (network != null) network.Return(delivery);
                else pawn.inventory.innerContainer.TryAdd(delivery);
            }
            RefreshInventory(pawn);
        }
        return Loaded(ammo) > before;
    }
}

public static class AmmoSupplyMath
{
    public static int TotalTarget(int magazineSize, int magazines, bool selected) =>
        (int)Math.Min(1000000L, (long)Math.Max(0, magazineSize) * Math.Max(selected ? 1 : 0, Math.Clamp(magazines, 0, 1000)));
    public static int MissingReserve(int targetIncludingLoaded, int loaded, int inventory) =>
        (int)Math.Max(0L, (long)targetIncludingLoaded - Math.Max(0, loaded) - Math.Max(0, inventory));
}
