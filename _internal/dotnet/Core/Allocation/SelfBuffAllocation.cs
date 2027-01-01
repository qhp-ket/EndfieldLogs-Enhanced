using System.Runtime.CompilerServices;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Effects;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Allocation;

// Historical projections and simultaneous live windows share the ordinary hit and its rate plan.
// Only a consumer of a self-buff view pays for a second log allocation.
internal static class SelfBuffAllocation
{
    private static readonly ConditionalWeakTable<EvidenceObject, EvidenceObject> Cache = new();

    internal static DamageShareResult Apply(DamageShareResult ordinary)
    {
        var hits = ordinary.Hits.ToArray();
        var totals = new Dictionary<string, double>(ordinary.Totals, StringComparer.Ordinal);
        for (var i = 0; i < hits.Length; i++)
        {
            var hit = hits[i].Evidence;
            if (hit.Get("_gain_plan") is not EvidenceObject plan || hit.Get("rdps_contributions") is not EvidenceObject before) continue;
            var delta = Cache.GetValue(plan, key => Project(key, Text(hit, "character_key")));
            if (delta.Get("rdps_contributions") is not EvidenceObject after) continue;
            foreach (var owner in before.Fields.Keys.Union(after.Fields.Keys))
                totals[owner] = totals.GetValueOrDefault(owner) + (Number(after, owner) - Number(before, owner));
            var fields = new Dictionary<string, EvidenceValue>(hit.Fields);
            foreach (var field in new[] { "_items", "_nested_items", "_skill_gains", "_arts_support", "_resource_effects", "status_arts" }) fields.Remove(field);
            foreach (var pair in delta.Fields) fields[pair.Key] = pair.Value;
            hits[i] = hits[i] with { Evidence = new(fields) };
        }
        return ordinary with { Hits = hits, Totals = totals };
    }

    private static EvidenceObject Project(EvidenceObject plan, string actor)
    {
        var damage = Number(plan, "damage");
        var zones = ((EvidenceArray)plan.Get("zones")).Items.Cast<EvidenceObject>().ToArray();
        var logTotal = zones.Sum(row => Number(row, "log"));
        if (!(logTotal > 0) || !double.IsFinite(logTotal)) return new(new Dictionary<string, EvidenceValue>());
        var direct = damage * Math.Exp(-logTotal);
        var pool = damage - direct;
        double talent = 0;
        Dictionary<string, double> amounts = new(StringComparer.Ordinal) { [actor] = direct };
        Dictionary<string, ItemAmounts> items = new(StringComparer.Ordinal);
        Dictionary<string, double> units = new(StringComparer.Ordinal);
        Dictionary<string, Dictionary<string, double>>? origins = null;
        foreach (var row in zones)
        {
            var zone = Text(row, "zone");
            var own = Number(row, "self");
            var donors = ((EvidenceArray)row.Get("donors")).Items.Cast<EvidenceArray>();
            double Weight(EvidenceArray source)
            {
                var rate = EffectIdentity.Float(source.Items[1]);
                return zone.StartsWith("prod_", StringComparison.Ordinal) ? Math.Log(1 + rate) : rate;
            }
            var sum = own + donors.Sum(Weight);
            if (sum <= 0) return new(new Dictionary<string, EvidenceValue>());
            var unit = pool * (Number(row, "log") / logTotal) / sum;
            units[zone] = unit;
            talent += Number(row, "talent") * unit;
            amounts[actor] += own * unit;
            items[actor] = items.GetValueOrDefault(actor) + ItemAmounts.Read(row.Get("items")) * unit;
            if (row.Get("own_origins") is EvidenceObject ownSources)
                foreach (var id in ownSources.Fields.Keys)
                    SkillGains.Credit(origins ??= [], actor, id, unit * Number(ownSources, id));
            var donorSources = row.Get("donor_origins") as EvidenceArray;
            var donorIndex = 0;
            foreach (var donor in donors)
            {
                var owner = ((EvidenceText)donor.Items[0]).Value;
                var credit = unit * Weight(donor);
                amounts[owner] = amounts.GetValueOrDefault(owner) + credit;
                if (donorSources != null && donorSources.Items[donorIndex++] is EvidenceText origin)
                    SkillGains.Credit(origins ??= [], owner, origin.Value, credit);
                if (!GainPlan.ItemZone(zone)) continue;
                // Original plans store a single full-item kind. Ability-based
                // buffs instead carry the weapon and gear fractions of this donor.
                if (donor.Items[2] is EvidenceObject fraction)
                    items[owner] = items.GetValueOrDefault(owner) + ItemAmounts.Read(fraction) * credit;
                else if (donor.Items[2] is EvidenceInteger kind && kind.Value != 0)
                    items[owner] = items.GetValueOrDefault(owner).Add((ItemGain)(int)kind.Value, credit);
            }
        }
        Dictionary<string, EvidenceValue> fields = new() { ["_self_support"] = new EvidenceReal(amounts[actor] - direct) };
        if (origins != null) SkillGains.Capture(fields, origins);
        if (talent > 0) fields["_talent_support"] = new EvidenceReal(talent);
        if (plan.Get("statuses") is EvidenceArray { Items.Count: > 0 } statuses)
        {
            Dictionary<StatusCredit, double> fractions = [];
            foreach (var row in statuses.Items.Cast<EvidenceObject>())
            {
                var points = (row.Get("arts") as EvidenceObject)?.Fields.ToDictionary(p => p.Key, p => EffectIdentity.Float(p.Value));
                var status = new StatusCredit((int)Number(row, "line"), Text(row, "zone"), Text(row, "provider"),
                    Number(row, "rate"), Number(row, "full"), row.Get("resources") is EvidenceBoolean { Value: true },
                    points == null ? null : new StatusArts(points.Values.Sum(), points)
                        { Items = StatusItems.Read(row.Get("arts_items")), Origins = row.Get("arts_origins") as EvidenceObject }, Text(row, "key"))
                    { FixedRate = Number(row, "fixed") };
                fractions[status] = Number(row, "fraction");
            }
            var settled = StatusSettlement.Settle(actor, fractions.Keys,
                new(Math.Exp(logTotal), direct, pool, amounts), fields, s => fractions[s], units,
                zones.Where(zone => Number(zone, "self") > 0).Select(zone => Text(zone, "zone")).ToHashSet(StringComparer.Ordinal));
            amounts = new(settled.Contributions, StringComparer.Ordinal);
        }
        if (amounts.Values.Any(v => !double.IsFinite(v) || v < 0) ||
            Math.Abs(amounts.Values.Sum() - damage) > Math.Max(1, damage) * 1e-9)
            return new(new Dictionary<string, EvidenceValue>());
        ItemAttribution.Attach(fields, actor, ItemAmounts.Read(plan.Get("ability")) * direct, items);
        fields["rdps_contributions"] = new EvidenceObject(amounts.ToDictionary(pair => pair.Key,
            pair => (EvidenceValue)new EvidenceReal(pair.Value)));
        return new(fields);
    }
}
