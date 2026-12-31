using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Runtime.History;

public sealed record ContributionPart(string Name, double Amount, double Fraction);
public sealed record ContributionZone(string Name, double Amount, double Fraction, ItemAmounts Items,
    IReadOnlyList<ContributionPart> Parts);
public sealed record OperatorComposition(int Slot, string Name, double Amount, double Fraction,
    ContributionZone? Total, IReadOnlyList<ContributionZone> Zones);

/// <summary>Use the selected ledger totals, keeping team order for colors independently of rank.</summary>
public static class ContributionComposition
{
    public static IReadOnlyList<OperatorComposition> Build(EvidenceObject snapshot)
    {
        if (snapshot.Get("participants") is not EvidenceArray players) return [];
        var result = new List<OperatorComposition>();
        var team = players.Items.OfType<EvidenceObject>().Sum(row => BattleEvidence.Number(row.Get("total_rd")) ?? 0);
        if (team <= 0) return [];
        for (var index = 0; index < players.Items.Count; index++)
        {
            if (players.Items[index] is not EvidenceObject player ||
                player.Get("character_key") is not EvidenceText key) continue;
            var name = TimelineSkills.CharacterName(key.Value, (player.Get("character_name") as EvidenceText)?.Value ?? key.Value);
            var amount = BattleEvidence.Number(player.Get("total_rd")) ?? 0;
            List<ContributionZone> zones = [];
            ContributionZone? total = null;
            if (BattleEvidence.Sources(player) is { } source)
            {
                if (amount > 0) total = Breakdown("合计", amount, source.Items.Direct + source.Items.Support);
                Add("直伤区", source.Attacker, source.Items.Direct);
                Add("拐力区", source.Support, source.Items.Support);
                if (source.Resource is { } resource) Add("资源区", resource, default);
            }
            result.Add(new(index, name, amount, amount / team, total, zones.OrderByDescending(x => x.Amount).ToArray()));

            void Add(string label, double value, ItemAmounts items)
            {
                // Ignore arithmetic residuals that would appear as a 0.00 zone.
                if (value >= .005) zones.Add(Breakdown(label, value, items));
            }

            ContributionZone Breakdown(string label, double value, ItemAmounts items)
            {
                var equipment = items.Equipment + items.Suit;
                var own = Math.Max(0, value - items.Weapon - equipment);
                // Stable series order keeps labels aligned even when a segment has zero width.
                return new(label, value, value / amount, items,
                    [new("自身", own, own / value), new("武器", items.Weapon, items.Weapon / value),
                     new("装备", equipment, equipment / value)]);
            }
        }
        return result.OrderByDescending(x => x.Amount).ToArray();
    }
}
