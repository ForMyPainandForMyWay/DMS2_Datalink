using System;
using Verse;

namespace DMS2_Datalink;

internal struct RadioCandidate(CompDataTrader radio, IntVec3 cell)
{
    internal readonly CompDataTrader Radio = radio;
    internal int Latency = radio.LatencyLevel;
    private readonly int distance = radio.parent.Position.DistanceToSquared(cell);

    // Stable ties even when a cable edit changes the traversal order.
    internal readonly bool Beats(RadioCandidate other) =>
        other.Radio == null || Latency < other.Latency ||
        (Latency == other.Latency && (distance < other.distance ||
            (distance == other.distance && Radio.parent.thingIDNumber < other.Radio.parent.thingIDNumber)));
}

// Compact the selected bands into a value stored directly in the map's link
// dictionary. No candidate lists, comparer closures or per-mech sets.
internal readonly struct RadioLinks
{
    private readonly CompDataTrader first, second, third;
    internal readonly int Count;
    internal readonly float Severity;

    internal RadioLinks(RadioCandidate a, RadioCandidate b, RadioCandidate c)
    {
        if (b.Radio == null) (b, c) = (c, default);
        if (a.Radio == null) (a, b, c) = (b, c, default);
        first = a.Radio;
        second = b.Radio;
        third = c.Radio;
        Count = first == null ? 0 : second == null ? 1 : third == null ? 2 : 3;
        int best = 3;
        if (a.Radio != null) best = Math.Min(best, a.Latency);
        if (b.Radio != null) best = Math.Min(best, b.Latency);
        if (c.Radio != null) best = Math.Min(best, c.Latency);
        Severity = Count == 0 ? 0f : Math.Max(0.5f, best - (Count - 1));
    }

    internal CompDataTrader this[int i] => i switch
    {
        0 => first, 1 => second, 2 => third,
        _ => throw new ArgumentOutOfRangeException(nameof(i))
    };

    internal bool Contains(CompDataTrader radio) => radio == first || radio == second || radio == third;

    internal HediffDef LatencyDef => Count > 1 ? DataLinkDefOf.DMS2_DataLink_WirelessLatency_MLO :
        first.Kind switch
        {
            DataLinkNodeKind.AP24 => DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP24,
            DataLinkNodeKind.AP5 => DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP5,
            DataLinkNodeKind.AP6 => DataLinkDefOf.DMS2_DataLink_WirelessLatency_AP6,
            _ => DataLinkDefOf.DMS2_DataLink_WirelessLatency
        };
}
