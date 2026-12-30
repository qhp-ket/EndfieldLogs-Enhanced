using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// One observable status instance, never the provider's aggregate across multiple buffs.
internal sealed record StatusCredit(int Line, string Zone, string Provider, double Rate, double FullRate)
{
    internal double Credit { get; set; }
}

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

    // External status credit comes directly from the ordinary log allocator, after arts attribution.
    // A self-applied status is folded into attacker share, so retain its own marginal fraction.
    internal static void RecordEffects(HitAllocation state)
    {
        if (state.InvalidNumericAllocation) return;
        List<EvidenceValue> rows = [];
        foreach (var status in state.ResourceEffects!)
        {
            double fraction = 0;
            if (status.Provider == state.Attacker)
            {
                var denominator = status.Zone switch
                {
                    "res" => state.ResistanceNumerator - state.ExternalSums.GetValueOrDefault(status.Zone),
                    "fragile" when status.Provider == LastRiteTalent.Actor &&
                        PacketAllocationEvidence.Bucket("fragile", state.Hit.Get("dpd_raw") as EvidenceObject) is double observed
                        => observed - state.ExternalSums.GetValueOrDefault("fragile"),
                    "vuln_taken" or "fragile" => 1 + state.SelfByZone.GetValueOrDefault(status.Zone),
                    _ => null
                };
                if (denominator is not double total || !double.IsFinite(total) || total <= status.Rate) continue;
                fraction = status.Rate / total;
            }
            else if (status.Credit <= 0) continue;
            rows.Add(BuffEvidence.Object(("line", new EvidenceInteger(status.Line)), ("provider", new EvidenceText(status.Provider)),
                ("rate", new EvidenceReal(status.FullRate)), ("fraction", new EvidenceReal(fraction)),
                ("credit", new EvidenceReal(status.Credit))));
        }
        if (rows.Count != 0) ((Dictionary<string, EvidenceValue>)state.Hit.Fields)["_resource_effects"] = new EvidenceArray(rows);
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
        SpecialResources special = new(weights, clock);
        var targets = new Dictionary<string, ResourceProvenance>(StringComparer.Ordinal);
        var session = 0;
        void Enter(double line)
        {
            var next = clock.Session(line);
            if (next == 0 || next == session) return;
            if (session != 0)
            {
                special = new(weights, clock);
                targets.Clear();
            }
            session = next;
        }
        var events = new List<(double Line, EvidenceObject Row, bool End)>();
        // On the same operation an explicit single-arrow spend takes precedence
        // over the generic lifecycle boundary carried by the ammo record.
        foreach (var row in signals ?? []) events.Add((Number(row, "line_no"), row, false));
        var instances = new ResourceInstances(records);
        foreach (var record in records)
        {
            var key = Text(record, "event_key");
            var line = Number(record, "line_no");
            if (record.Get("snapshot_update") is EvidenceBoolean { Value: true } ||
                !Tracked(key) || line <= 0 || Text(record, "target_actor_id") is "" or "0") continue;
            var row = instances.First(record, clock);
            events.Add((line, row, false));
            // Detach on the actual buff_end operation before any replacement.
            var end = Number(row, "end_line_no");
            if (clock.Order(end) > clock.Order(line) &&
                (Attachment(key) != null || key is MoltenFlame.Energy or Typhoeus.Energy or Typhoeus.Ammo) &&
                row.Get("end_is_observation_boundary") is not EvidenceBoolean { Value: true })
                events.Add((end, row, true));
        }
        var ordered = events.OrderBy(e => clock.Order(e.Line)).ToArray();
        var cursor = 0;
        var hits = totalsOnly ? null : ordinary.Hits.ToArray();
        Dictionary<string, double>? totals = null;
        foreach (var index in Enumerable.Range(0, ordinary.Hits.Count).OrderBy(i => clock.Order(Number(ordinary.Hits[i].Evidence, "line_no"))))
        {
            var hit = ordinary.Hits[index].Evidence;
            var hitLine = Number(hit, "line_no");
            var hitOrder = clock.Order(hitLine);
            while (cursor < ordered.Length && clock.Order(ordered[cursor].Line) < hitOrder)
            {
                var (eventLine, row, end) = ordered[cursor++];
                Enter(eventLine);
                var id = Text(row, "target_actor_id");
                if (!targets.TryGetValue(id, out var book)) targets[id] = book = new(weights, clock);
                if (row.Get("attachment") is EvidenceText && row.Get("remaining_layers") is EvidenceInteger)
                {
                    special.Reduce(row, book);
                    continue;
                }
                if (end)
                {
                    special.Detach(row, book);
                    continue;
                }
                var conversion = special.Observe(row, book);
                book.Observe(row, conversion);
                special.After(row, book);
            }
            Enter(hitLine);
            targets.TryGetValue(Text(hit, "target_actor_id"), out var ledger);
            var direct = special.Direct(hit, ledger);
            var potential = special.PersonalBonus(hit);
            if (direct is null && potential == null && hit.Get("_resource_effects") is not EvidenceArray) continue;
            var actor = Text(hit, "character_key");
            if (hit.Get("rdps_contributions") is not EvidenceObject shares || Number(shares, actor) <= 0) continue;
            var available = Number(shares, actor);
            var changes = new Dictionary<string, double>(StringComparer.Ordinal);
            var audit = totalsOnly ? null : new List<EvidenceValue>();
            List<(string Payer, string Owner, double Amount)>? splits = null;
            void Split(string payer, Origin source, double amount, int line)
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
                    if (sources != null) (splits ??= []).Add((payer, owner, credit));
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
                    var ownerLine = instances.Original(line);
                    if ((ledger?.Effect(ownerLine) ?? special.Effect(ownerLine)) is not { } source) continue;
                    var provider = Text(effect, "provider");
                    var amount = Number(effect, "credit");
                    if (provider == actor)
                    {
                        amount = available * Number(effect, "fraction");
                        available -= amount;
                    }
                    if (clock.Time(hit) >= source.Until || Number(effect, "rate") <= 0) continue;
                    var ordinaryPart = Math.Min(1, source.Cap / Number(effect, "rate"));
                    if (clock.Time(hit) < source.BaseUntil) ordinaryPart *= 1 - source.BaseFraction;
                    Split(provider, source, amount * ordinaryPart, line);
                }
            }
            if (potential is { } bonus)
            {
                var portion = available * bonus.Fraction;
                Split(actor, bonus.Source, portion, bonus.Line);
                available -= portion;
            }
            // Incoming status transfers never fund a direct split, even when paid to the attacker.
            if (direct != null) Split(actor, direct, available, 0);
            if (changes.Any(p => !double.IsFinite(p.Value) || Number(shares, p.Key) + p.Value < 0)) continue;
            if (splits != null)
                foreach (var split in splits) sources!.Record(index, actor, split.Payer, split.Owner, split.Amount);
            if (changes.Count == 0) continue;
            totals ??= new(ordinary.Totals, StringComparer.Ordinal);
            var adjusted = totalsOnly ? null : new Dictionary<string, EvidenceValue>(shares.Fields);
            foreach (var (owner, credit) in changes)
            {
                if (adjusted != null) adjusted[owner] = new EvidenceReal(Number(shares, owner) + credit);
                totals[owner] = totals.GetValueOrDefault(owner) + credit;
            }
            if (adjusted is null || hits is null || audit is null) continue;
            var fields = new Dictionary<string, EvidenceValue>(hit.Fields)
            {
                ["rdps_contributions"] = new EvidenceObject(adjusted),
                ["resource_attribution"] = new EvidenceArray(audit)
            };
            hits[index] = hits[index] with { Evidence = new(fields) };
        }
        return totals == null ? ordinary : ordinary with { Hits = hits ?? ordinary.Hits, Totals = totals };
    }
}
