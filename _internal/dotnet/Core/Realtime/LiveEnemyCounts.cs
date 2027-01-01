using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;

namespace EndfieldLogs.Core.Realtime;

/// <summary>Reversible target counts for the same suffix as ordinary live hit accounting.</summary>
internal sealed class LiveEnemyCounts
{
    private readonly record struct Target(int First, int Hits, int Defeated, int OtherHealth);
    private readonly Dictionary<string, Target> counts = new(StringComparer.Ordinal);

    internal void Append(EvidenceObject hit, int index) => Adjust(hit, index, 1);
    internal void Retract(EvidenceObject hit) => Adjust(hit, 0, -1);
    internal void Clear() => counts.Clear();

    private void Adjust(EvidenceObject hit, int index, int change)
    {
        var key = ReportExport.EnemyKey(hit);
        if (key.Length == 0) return;
        var target = counts.GetValueOrDefault(key);
        if (target.Hits + change == 0) { counts.Remove(key); return; }
        var killed = target.Defeated;
        var other = target.OtherHealth;
        if (hit.Fields.TryGetValue("enemy_hp_after", out var hp))
        {
            // Only ordinary numbers are safe to evaluate eagerly. The exporter
            // retains its lazy conversion and error semantics for unusual values.
            switch (hp)
            {
                case EvidenceInteger n when n.Value.GetBitLength() < 1024:
                    if (n.Value.Sign <= 0) killed += change;
                    break;
                case EvidenceReal real:
                    if (real.Value <= 0) killed += change;
                    break;
                default: other += change; break;
            }
        }
        counts[key] = new(target.Hits == 0 ? index : target.First, target.Hits + change, killed, other);
    }

    internal string Boss()
    {
        // Deleting and reinserting a target can change dictionary iteration order.
        // Match the stable sort of a full report, including ties.
        var best = default(Target);
        var result = "unknown_boss";
        foreach (var (key, value) in counts)
            if (value.Hits > best.Hits || value.Hits == best.Hits && value.First < best.First)
                (best, result) = (value, key);
        return result;
    }

    internal bool? Defeated(string boss)
    {
        var target = counts.GetValueOrDefault(boss);
        return target.OtherHealth == 0 ? target.Defeated > 0 : null;
    }
}
