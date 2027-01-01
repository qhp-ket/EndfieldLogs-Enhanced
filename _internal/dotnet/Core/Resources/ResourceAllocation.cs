using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Reporting;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal static class ResourceAllocation
{
    // Keep the ordinary calculation intact. Personal bonuses use only the
    // post-support denominator, excluding any attack already identified as Si P2.
    internal static void RecordPersonalFactors(HitAllocation state)
    {
        if (state.InvalidNumericAllocation) return;
        if (state.Attacker == SiCombo.Actor && state.Attack.Kind is AttackDependence.Linear or AttackDependence.Affine &&
            state.AttackBaselineError == null && !state.UnresolvedStackZones.Contains("atk"))
        {
            var basis = 1 + state.SelfByZone.GetValueOrDefault("atk") - state.SiAttackIncluded;
            if (double.IsFinite(basis) && basis > 0)
                ((Dictionary<string,EvidenceValue>)state.Hit.Fields)["_resource_attack_basis"] = new EvidenceReal(basis);
        }
        if ((state.Attacker, state.Element) is (Minghe, "pulse") or (DaPanTalent.Actor, "physical") &&
            PacketAllocationEvidence.Bucket("dmg_inc", state.Hit.Get("dpd_raw") as EvidenceObject) is double zone)
        {
            var own = zone - state.ExternalSums.GetValueOrDefault("dmg_inc");
            if (double.IsFinite(own) && own > 1)
                ((Dictionary<string,EvidenceValue>)state.Hit.Fields)["_resource_damage_factor"] = new EvidenceReal(own);
        }
    }

    // Project after the ordinary cache. Late consumption evidence can revise a previously
    // cached hit without changing its baseline or paying twice on the next live snapshot.
    internal static DamageShareResult Apply(DamageShareResult ordinary, IReadOnlyList<EvidenceObject> records, IReadOnlyList<EvidenceObject>? signals = null,
        ResourceWeights? weights = null, ContributionSources? sources = null, bool totalsOnly = false,
        IReadOnlyList<ResourceStamp>? stamps = null)
    {
        var providerShare = (weights ?? ResourceWeights.Default).ProviderShare;
        if (providerShare == 0) return ordinary;
        var clock = new ResourceClock(stamps);
        var timeline = new ResourceTimeline(clock);
        timeline.Update(records, signals ?? []);
        ResourcePlayback playback = new(weights ?? ResourceWeights.Default, clock);
        Transfer transfer = new(ordinary, sources, totalsOnly, providerShare);
        foreach (var index in Enumerable.Range(0, ordinary.Hits.Count)
            .OrderBy(i => clock.Order(Number(ordinary.Hits[i].Evidence, "line_no"))))
        {
            var resolved = playback.Reach(ordinary.Hits[index].Evidence, timeline);
            transfer.Pay(index, resolved, timeline);
        }
        return transfer.Result;
    }

    // Only the credited amount depends on the projection. Provenance (including
    // consumption triggered by this hit) must advance exactly once across views.
    internal sealed class Transfer(DamageShareResult ordinary, ContributionSources? sources, bool totalsOnly, double providerShare)
    {
        private readonly ReportHitInput[]? hits = totalsOnly ? null : ordinary.Hits.ToArray();
        private Dictionary<string, double>? totals;
        // Full reports only. One spend may fund many victims, ticks or follow-up hits.
        // A new spend with identical providers is still a different object.
        private Dictionary<string, HashSet<object>>? counted;
        private double Units(Origin source, string owner, Dictionary<string, double>? skillUnits)
        {
            if (totalsOnly || sources?.TracksTerms != true) return 0;
            counted ??= new(StringComparer.Ordinal);
            if (!counted.TryGetValue(owner, out var seen)) counted[owner] = seen = new(ReferenceEqualityComparer.Instance);
            double Read(Origin batch)
            {
                if (!seen.Add(batch.SpendId ?? batch)) return 0;
                if (skillUnits != null && batch.HasSkills)
                    foreach (var (layer, share) in batch.SkillShares())
                        if (layer.Actor == owner)
                            skillUnits[layer.Skill] = skillUnits.GetValueOrDefault(layer.Skill) + batch.Units * share;
                if (batch.Weights != null) return batch.Units * batch.Weights.GetValueOrDefault(owner);
                if (batch.Owners.Length == 0) return 0;
                int own = 0;
                foreach (var actor in batch.Owners) if (actor == owner) own++;
                return batch.Units * (double)own / batch.Owners.Length;
            }
            if (source.Spends == null) return Read(source);
            double sum = 0;
            foreach (var batch in source.Spends)
                if (batch != null) sum += Read(batch);
            return sum;
        }

        internal DamageShareResult Result => totals == null ? ordinary : ordinary with { Hits = hits ?? ordinary.Hits, Totals = totals };

        internal void Pay(int index, ResourceResolution provenance, ResourceTimeline timeline)
        {
            var hit = ordinary.Hits[index].Evidence;
            var direct = provenance.Direct;
            var potential = provenance.Potential;
            if (direct is null && potential == null && hit.Get("_resource_effects") is not EvidenceArray) return;
            var actor = Text(hit, "character_key");
            if (hit.Get("rdps_contributions") is not EvidenceObject shares || Number(shares, actor) <= 0) return;
            var available = Number(shares, actor) - Number(hit, "_arts_support") - Number(hit, "_self_support");
            var changes = new Dictionary<string, double>(StringComparer.Ordinal);
            var audit = totalsOnly ? null : new List<EvidenceValue>();
            List<(string Payer, string Owner, double Amount, bool Support, ItemAmounts Items, string Endpoint, int Line, Origin Source, double Share)>? splits = null;
            void Split(string payer, Origin source, double amount, int line, bool support = false, ItemAmounts itemFraction = default, string endpoint = "")
            {
                if (!double.IsFinite(amount) || amount <= 0) return;
                foreach (var (owner, weight) in source.Shares())
                {
                    if (!owner.StartsWith("chr_", StringComparison.Ordinal)) continue;
                    var credit = amount * source.Fraction * providerShare * weight;
                    // At 0% the last provider can exhaust the payer's share to within one rounding error.
                    var remaining = Number(shares, payer) + changes.GetValueOrDefault(payer);
                    if (credit > remaining && credit - remaining <= amount * 1e-12) credit = remaining;
                    if (credit <= 0 || !double.IsFinite(credit)) continue;
                    if (sources != null) (splits ??= []).Add((payer, owner, credit, support, itemFraction * credit, endpoint, line, source, weight));
                    if (owner == payer) continue;
                    changes[owner] = changes.GetValueOrDefault(owner) + credit;
                    changes[payer] = changes.GetValueOrDefault(payer) - credit;
                    audit?.Add(BuffEvidence.Object(("from", new EvidenceText(payer)), ("to", new EvidenceText(owner)),
                        ("value", new EvidenceReal(credit)), ("status_line", new EvidenceInteger(line))));
                }
            }

            if (hit.Get("_resource_effects") is EvidenceArray effects)
            {
                foreach (var effect in effects.Items.OfType<EvidenceObject>())
                {
                    var line = (int)Number(effect, "line");
                    // The caster's own arts portion must not become direct resource
                    // damage even if the status consumption is missing from this trace.
                    if (effect.Get("reserved") is EvidenceReal reserved) available -= reserved.Value;
                    var ownerLine = timeline.Instances.Original(line);
                    if (provenance.Effect(ownerLine) is not { } source) continue;
                    var provider = Text(effect, "provider");
                    var amount = Number(effect, "credit");
                    var support = effect.Get("self_support") is EvidenceBoolean { Value: true };
                    if (provider == actor && !support && effect.Get("reserved") is EvidenceNull)
                    {
                        amount = available * Number(effect, "fraction");
                        available -= amount;
                    }
                    if (timeline.Clock.Time(hit) >= source.Until || Number(effect, "rate") <= 0) continue;
                    var ordinaryPart = Math.Min(1, source.Cap / Number(effect, "rate"));
                    if (timeline.Clock.Time(hit) < source.BaseUntil) ordinaryPart *= 1 - source.BaseFraction;
                    Split(provider, source, amount * ordinaryPart, line, support, ItemAmounts.Read(effect.Get("_item_fraction")), Text(effect, "key"));
                }
            }
            if (potential is { } bonus)
            {
                var key = actor switch { Minghe => PulsePotential.Key, SiCombo.Actor => SiCombo.Potential, DaPanTalent.Actor => DaPanTalent.Key, _ => "" };
                if (hit.Get("_talent_support") is EvidenceReal talent)
                    Split(actor, bonus.Source, talent.Value, bonus.Line, support: true, endpoint: key);
                else
                {
                    var portion = available * bonus.Fraction;
                    Split(actor, bonus.Source, portion, bonus.Line, endpoint: key);
                    available -= portion;
                }
            }
            // Incoming status transfers never fund a direct split, even when paid to the attacker.
            if (direct != null) Split(actor, direct, available, 0);
            if (changes.Any(p => !double.IsFinite(p.Value) || Number(shares, p.Key) + p.Value < 0)) return;
            if (splits != null)
                foreach (var split in splits)
                {
                    var detail = sources!.TracksTerms && !totalsOnly;
                    var settlement = !detail ? "" : split.Line > 0 ? timeline.EffectSkill(split.Line) : Text(hit, "_origin_skill");
                    Dictionary<string, double>? amounts = null, units = null;
                    if (detail && split.Source.HasSkills)
                    {
                        foreach (var (layer, part) in split.Source.SkillShares())
                        {
                            if (layer.Actor != split.Owner || part <= 0) continue;
                            amounts ??= [];
                            amounts[layer.Skill] = amounts.GetValueOrDefault(layer.Skill) + split.Amount * (part / split.Share);
                        }
                        if (amounts != null) units = [];
                    }
                    var totalUnits = Units(split.Source, split.Owner, units);
                    sources.Record(index, actor, split.Payer, split.Owner, split.Amount, split.Support, split.Items,
                        split.Endpoint, totalUnits, settlement, amounts, units);
                }
            if (changes.Count == 0) return;
            totals ??= new(ordinary.Totals, StringComparer.Ordinal);
            var adjusted = totalsOnly ? null : new Dictionary<string, EvidenceValue>(shares.Fields);
            foreach (var (owner, credit) in changes)
            {
                if (adjusted != null) adjusted[owner] = new EvidenceReal(Number(shares, owner) + credit);
                totals[owner] = totals.GetValueOrDefault(owner) + credit;
            }
            if (adjusted is null || hits is null || audit is null) return;
            var fields = new Dictionary<string, EvidenceValue>(hit.Fields)
            {
                ["rdps_contributions"] = new EvidenceObject(adjusted),
                ["resource_attribution"] = new EvidenceArray(audit)
            };
            hits[index] = hits[index] with { Evidence = new(fields) };
        }
    }
}
