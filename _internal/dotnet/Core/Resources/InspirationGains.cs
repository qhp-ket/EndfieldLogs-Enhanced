namespace EndfieldLogs.Core.Resources;

// A shot identifies its victim after the energy grant. Keep the grant's position
// in the log so that resolving the owner later cannot change who filled slot 8.
internal sealed class InspirationGains
{
    private Queue<double> pending = [];
    private List<(double Line, Origin Source)> grants = [];
    private List<double> receipts = [], burstGrants = [];
    private List<(double Line, string Target, Origin Source)> triggers = [];

    internal void Observed(double line, int count)
    {
        for (var i = 0; i < count; i++) receipts.Add(line);
    }

    internal void ObserveStock(double line, int total, int previous)
    {
        // A blackboard count is cumulative. An explicit unnamed increment
        // without that field still represents a single grant.
        Observed(line, total == 0 ? 1 : Math.Clamp(total - previous - receipts.Count, 0, 8));
    }

    internal void Burst(double line, string target, Origin source) => triggers.Add((line, target, source));

    internal void BurstGrant(double line) => burstGrants.Add(line);
    internal void MarkConsumption(double line) => pending.Enqueue(line);

    internal Origin? Consume(ResourceProvenance? victim, double time)
    {
        if (!pending.TryDequeue(out var line)) return null;
        var source = victim?.TakeNatural(time) ?? new([""]);
        grants.Add((line, source));
        return source;
    }

    internal void Apply(List<Origin> points, Origin native)
    {
        // One multi-target trigger is one point. Separate grant actions are
        // ordered independently even if they have the same timestamp.
        if (burstGrants.Count == 0 && triggers.Count > 0) burstGrants.Add(triggers[0].Line);
        if (burstGrants.Count == 1 && triggers.Count > 0)
        {
            var sources = triggers.DistinctBy(t => t.Target).Select(t => t.Source).ToArray();
            grants.Add((burstGrants[0], Origin.Pool(sources, sources.Length)));
        }
        else if (burstGrants.Count > 0)
        {
            for (var i = 0; i < burstGrants.Count; i++)
                grants.Add((burstGrants[i], triggers.Count == burstGrants.Count ? triggers[i].Source : new([""])));
        }
        // A confirmed consumption marker without a matching victim still
        // occupies its slot. Never move the next provider into that vacancy.
        while (pending.TryDequeue(out var unresolved)) grants.Add((unresolved, new([""])));
        grants.Sort((a, b) => a.Line.CompareTo(b.Line));
        // An energy row also reports a marked gain. Count only unmatched rows
        // as independent gains and preserve their position relative to the markers.
        if (receipts.Count > grants.Count)
        {
            foreach (var grant in grants)
            {
                var index = receipts.FindIndex(line => line >= grant.Line);
                receipts.RemoveAt(index < 0 ? receipts.Count - 1 : index);
            }
            foreach (var line in receipts) grants.Add((line, native));
            grants.Sort((a, b) => a.Line.CompareTo(b.Line));
        }
        foreach (var grant in grants)
            LayerHistory.Fill(points, 8, grant.Source);
        grants.Clear();
        receipts.Clear();
        burstGrants.Clear();
        triggers.Clear();
    }

    internal InspirationGains Fork()
    {
        var copy = (InspirationGains)MemberwiseClone();
        copy.pending = new(pending);
        copy.grants = new(grants);
        copy.receipts = new(receipts);
        copy.triggers = new(triggers);
        copy.burstGrants = new(burstGrants);
        return copy;
    }
}
