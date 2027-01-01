using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Allocation;

// Split each actual amplification once, before any transfers to resource providers.
// Ordinary hit evidence is shared by the live and history caches and must stay immutable.
internal static class SupportAllocation
{
    internal static DamageShareResult Apply(DamageShareResult ordinary, int directPercent, bool resources)
    {
        var p = (100 - Math.Clamp(directPercent, 0, 100)) / 100d;
        if (p == 1) return ordinary;
        var totals = new Dictionary<string, double>(ordinary.Totals, StringComparer.Ordinal);
        ReportHitInput[] hits = ordinary.Hits.ToArray();
        for (int index = 0; index < hits.Length; index++)
        {
            var hit = hits[index].Evidence;
            var actor = Text(hit, "character_key");
            if (actor.Length == 0 || hit.Get("rdps_contributions") is not EvidenceObject shares) continue;
            var statuses = hit.Get("status_arts") as EvidenceArray;
            var effects = resources ? hit.Get("_resource_effects") as EvidenceArray : null;
            if (statuses == null && effects == null && shares.Fields.Count == 1 && shares.Fields.ContainsKey(actor) && !hit.Fields.ContainsKey("_self_support")) continue;
            var amounts = new Dictionary<string, double>(StringComparer.Ordinal);
            double direct = Number(shares, actor), restoredSelf = 0;
            foreach (var owner in shares.Fields.Keys)
            {
                if (owner == actor) continue;
                var credit = Number(shares, owner);
                direct += credit * (1 - p);
                amounts[owner] = credit * p;
            }
            amounts[actor] = direct;
            // The first split has already scaled each donor's credit by p (including
            // arts donated by the attacker). The second returns the remainder to the caster.
            if (statuses != null)
                foreach (var status in statuses.Items.OfType<EvidenceObject>())
                {
                    var caster = Text(status, "provider");
                    if (status.Get("sources") is not EvidenceArray sources) continue;
                    foreach (var source in sources.Items.OfType<EvidenceObject>())
                    {
                        var owner = Text(source, "character_key");
                        if (owner == caster) continue;
                        var back = Number(source, "value") * p * (1 - p);
                        if (caster == actor && status.Get("self_support") is EvidenceBoolean { Value: true }) restoredSelf += back;
                        amounts[owner] -= back;
                        amounts[caster] = amounts.GetValueOrDefault(caster) + back;
                    }
                }
            Dictionary<string, EvidenceValue> credits = new(StringComparer.Ordinal);
            foreach (var (owner, credit) in amounts)
            {
                totals[owner] = totals.GetValueOrDefault(owner) + (credit - Number(shares, owner));
                credits[owner] = new EvidenceReal(credit);
            }
            var fields = new Dictionary<string, EvidenceValue>(hit.Fields) { ["rdps_contributions"] = new EvidenceObject(credits) };
            if (hit.Get("_skill_gains") is EvidenceObject || statuses != null) fields["_support_ratio"] = new EvidenceReal(p);
            if (hit.Get("_self_support") is EvidenceReal self)
                fields["_self_support"] = new EvidenceReal(self.Value * p + restoredSelf);
            if (hit.Get("_talent_support") is EvidenceReal talent)
                fields["_talent_support"] = new EvidenceReal(talent.Value * p);
            if (hit.Get("_items") is EvidenceObject rows)
            {
                Dictionary<string, EvidenceValue> items = [];
                foreach (var (owner, value) in rows.Fields)
                {
                    var item = ItemAttribution.Read(value);
                    var nested = hit.Get("_nested_items") is EvidenceObject inner ? ItemAmounts.Read(inner.Get(owner)) : default;
                    var outer = item.Support + nested * -1;
                    var personal = owner == actor ? item.Direct + outer * (1 - p) : default;
                    items[owner] = new ItemAttribution(personal, outer * p + nested * (p * p)).Export();
                }
                fields["_items"] = new EvidenceObject(items);
            }
            if (hit.Get("_arts_support") is EvidenceReal incoming)
                fields["_arts_support"] = new EvidenceReal(incoming.Value * p * p);
            if (effects != null)
                fields["_resource_effects"] = new EvidenceArray(effects.Items.OfType<EvidenceObject>()
                    .Select(effect => ScaleEffect(effect, statuses, p)).ToArray());
            hits[index] = hits[index] with { Evidence = new(fields) };
        }
        return ordinary with { Hits = hits, Totals = totals };
    }

    private static EvidenceObject ScaleEffect(EvidenceObject effect, EvidenceArray? statuses, double p)
    {
        var fields = new Dictionary<string, EvidenceValue>(effect.Fields)
        {
            ["credit"] = new EvidenceReal(Number(effect, "credit") * p),
            ["fraction"] = new EvidenceReal(Number(effect, "fraction") * p)
        };
        if (statuses != null && Number(effect, "credit") > 0)
        {
            var status = statuses.Items.OfType<EvidenceObject>().FirstOrDefault(row =>
                Number(row, "status_line") == Number(effect, "line") && Text(row, "provider") == Text(effect, "provider"));
            if (status != null)
            {
                // The returned part of the multiplier joins the base before the resource split.
                var scaled = StatusBase(status, p);
                fields["credit"] = new EvidenceReal(scaled);
                if (scaled > 0 && effect.Get("_item_fraction") is EvidenceObject portion)
                    fields["_item_fraction"] = (ItemAmounts.Read(portion) * (Number(effect, "credit") * p / scaled)).Export();
                if (effect.Get("reserved") is EvidenceReal reserved)
                {
                    var full = Number(status, "status_credit");
                    fields["reserved"] = new EvidenceReal(full * p - (full - reserved.Value) * p * p);
                }
            }
        }
        return new(fields);
    }

    private static double StatusBase(EvidenceObject row, double p) =>
        Number(row, "base_credit") * p + Number(row, "arts_credit") * p * (1 - p);

    internal static EvidenceArray Details(EvidenceArray statuses, double p) =>
        new(statuses.Items.OfType<EvidenceObject>().Select(row => new EvidenceObject(new Dictionary<string, EvidenceValue>(row.Fields)
        {
            ["status_credit"] = new EvidenceReal(Number(row, "status_credit") * p),
            ["base_credit"] = new EvidenceReal(StatusBase(row, p)),
            ["arts_credit"] = new EvidenceReal(Number(row, "arts_credit") * p * p),
            ["sources"] = new EvidenceArray(((EvidenceArray)row.Get("sources")).Items.OfType<EvidenceObject>()
                .Select(source => new EvidenceObject(new Dictionary<string, EvidenceValue>(source.Fields)
                    { ["value"] = new EvidenceReal(Number(source, "value") * p * p) })).ToArray())
        })).ToArray());
}
