using System;
using System.Collections.Generic;
using System.Linq;

namespace DMS2_Datalink;

public sealed class AmmoReserveRequest<T>
{
    public readonly HashSet<T> allowed;
    public readonly int count;
    public AmmoReserveRequest(IEnumerable<T> allowed, int count)
    {
        this.allowed = new HashSet<T>(allowed);
        this.count = Math.Clamp(count, 0, 1000000);
    }
}

// A request is a total across interchangeable ammo types, never a target for
// each type. Budgets prevent two weapons from counting the same carried rounds.
public static class AmmoReservePlanner
{
    public const int DefaultMagazines = 3;

    public static Dictionary<T, int> Plan<T>(IEnumerable<AmmoReserveRequest<T>> requests,
        IReadOnlyDictionary<T, int> carried, IReadOnlyDictionary<T, int> stock)
    {
        var inventory = carried.ToDictionary(pair => pair.Key, pair => Math.Max(0, pair.Value));
        var available = stock.ToDictionary(pair => pair.Key, pair => Math.Max(0, pair.Value));
        var deliveries = new Dictionary<T, int>();
        foreach (AmmoReserveRequest<T> request in requests)
        {
            int missing = Allocate(request.count, request.allowed, inventory, null);
            Allocate(missing, request.allowed, available, deliveries);
        }
        return deliveries;
    }

    private static int Allocate<T>(int missing, HashSet<T> allowed, Dictionary<T, int> budget,
        Dictionary<T, int> deliveries)
    {
        // Storage/inventory order is sufficient; ammo classes have no priority.
        foreach (T type in budget.Keys.ToList())
        {
            if (missing <= 0) break;
            if (!allowed.Contains(type)) continue;
            int count = Math.Min(missing, budget[type]);
            budget[type] -= count;
            missing -= count;
            if (count > 0 && deliveries != null)
                deliveries[type] = deliveries.GetValueOrDefault(type) + count;
        }
        return missing;
    }
}
