using System.Collections.Generic;
using Verse;

namespace DMS2_Datalink;

public class DataNet
{
    internal readonly List<CompDataNode> Nodes = new();
    public readonly List<CompDataTrader> Signal = new();
    public readonly List<CompDataTrader> Radios = new();
    private readonly List<CompOrbitalAntenna> antennas = new();
    private readonly List<CompDataNode> televisions = new();
    public bool Hasig => Signal.Count != 0;

    // Small networks are cheaper to scan. Large networks index the bounding
    // square of every radio by 16x16 cells, then test the real circle live.
    private const int BucketShift = 4;
    private const int IndexThreshold = 16;
    private Dictionary<(int x, int z), List<CompDataTrader>> radioBuckets;
    private static readonly List<CompDataTrader> NoRadios = new(0);

    internal void RegisterNode(CompDataNode node)
    {
        node.dataNet = this;
        Nodes.Add(node);
        if (node is CompOrbitalAntenna antenna) antennas.Add(antenna);
        else if (node.Kind == DataLinkNodeKind.Television) televisions.Add(node);
        else if (node is CompDataTrader trader)
        {
            if (trader.IsSignalSource) Signal.Add(trader);
            else
            {
                Radios.Add(trader);
                if (radioBuckets != null) IndexRadio(trader);
                else if (Radios.Count == IndexThreshold)
                {
                    radioBuckets = new();
                    foreach (var radio in Radios) IndexRadio(radio);
                }
            }
        }
    }

    private void IndexRadio(CompDataTrader radio)
    {
        IntVec3 center = radio.parent.Position;
        int r = radio.RadioRange;
        for (int x = (center.x - r) >> BucketShift; x <= (center.x + r) >> BucketShift; x++)
        for (int z = (center.z - r) >> BucketShift; z <= (center.z + r) >> BucketShift; z++)
        {
            if (!radioBuckets.TryGetValue((x, z), out var bucket))
                radioBuckets.Add((x, z), bucket = new());
            bucket.Add(radio);
        }
    }

    internal List<CompDataTrader> RadiosNear(IntVec3 cell) => radioBuckets == null
        ? Radios
        : radioBuckets.GetValueOrDefault((cell.x >> BucketShift, cell.z >> BucketShift), NoRadios);

    internal bool Covers(IntVec3 cell)
    {
        foreach (var radio in RadiosNear(cell))
            if (radio.Covers(cell)) return true;
        return false;
    }

    public bool HasPoweredSigFor(Pawn overseer) => SourceFor(overseer) != null;

    internal CompDataTrader SourceFor(Pawn overseer)
    {
        if (overseer == null) return null;
        foreach (var sig in Signal)
            if (sig.parent.Spawned && sig.IsPowered && sig.ProvidesSignalFor(overseer)) return sig;
        return null;
    }

    internal bool HasUplinkAntenna => antennas.Count != 0;
    internal bool HasPoweredUplinkAntenna => PoweredAntenna() != null;

    private CompOrbitalAntenna PoweredAntenna()
    {
        CompOrbitalAntenna selected = null;
        foreach (var antenna in antennas)
            if (antenna.parent.Spawned && antenna.IsPowered &&
                (selected == null || antenna.parent.thingIDNumber < selected.parent.thingIDNumber))
                selected = antenna;
        return selected;
    }

    internal CompOrbitalAntenna UplinkFor(Pawn overseer, bool requiresTelevision)
    {
        if (antennas.Count == 0 || !HasPoweredSigFor(overseer)) return null;
        if (requiresTelevision && !televisions.Exists(static tv => tv.parent.Spawned && tv.IsPowered))
            return null;
        return PoweredAntenna();
    }
}
