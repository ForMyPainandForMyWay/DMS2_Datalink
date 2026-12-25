using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace DMS2_Datalink;

public static class MaintenanceTopology
{
    // Same-cell and cardinal adjacency. Diagonals and other network types do not join.
    public static List<List<T>> Components<T>(IEnumerable<T> nodes, Func<T, IEnumerable<IntVec3>> cells)
    {
        var grid = new Dictionary<IntVec3, List<T>>();
        var occupied = new Dictionary<T, List<IntVec3>>();
        var remaining = new HashSet<T>(nodes);
        foreach (T node in remaining)
        {
            occupied[node] = cells(node).ToList();
            foreach (IntVec3 cell in occupied[node])
            {
                if (!grid.TryGetValue(cell, out var list)) grid[cell] = list = new();
                list.Add(node);
            }
        }
        var result = new List<List<T>>();
        var queue = new Queue<T>();
        while (remaining.Count > 0)
        {
            var component = new List<T>(); result.Add(component);
            T first = remaining.First(); remaining.Remove(first); queue.Enqueue(first);
            while (queue.Count > 0)
            {
                T node = queue.Dequeue(); component.Add(node);
                foreach (IntVec3 cell in occupied[node])
                {
                    Visit(cell);
                    foreach (IntVec3 offset in GenAdj.CardinalDirections) Visit(cell + offset);
                }
            }
            void Visit(IntVec3 cell)
            {
                if (!grid.TryGetValue(cell, out var list)) return;
                foreach (T adjacent in list)
                    if (remaining.Remove(adjacent)) queue.Enqueue(adjacent);
            }
        }
        return result;
    }
}
