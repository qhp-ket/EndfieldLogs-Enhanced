using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Resources;

namespace EndfieldLogs.Core.Allocation;

// One status instance, never the caster's aggregate across multiple effects.
internal sealed record StatusCredit(int Line, string Zone, string Provider, double Rate, double FullRate,
    bool TrackResources, StatusArts? Arts, string Key)
{
    internal double Credit { get; set; }
    internal double FixedRate { get; init; }
    internal ItemAmounts RetainedItemFraction { get; set; }
}

internal static class StatusSettlement
{
    // A self-applied status is folded into the attacker's share by the outer allocator.
    internal static double SelfFraction(HitAllocation state, StatusCredit status)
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
        return denominator is double total && double.IsFinite(total) && total > status.Rate ? status.Rate / total : 0;
    }

    // Keep the outer log pools fixed. Within each status, settle the independent arts
    // multiplier first. The resource ledger may only draw on the remaining base.
    internal static ContributionShares Apply(HitAllocation state, ContributionShares shares)
    {
        if (state.InvalidNumericAllocation) return shares;
        return Settle(state.Attacker, state.ResourceEffects!, shares, (Dictionary<string, EvidenceValue>)state.Hit.Fields,
            status => SelfFraction(state, status));
    }

    internal static ContributionShares Settle(string attacker, IEnumerable<StatusCredit> statuses,
        ContributionShares shares, Dictionary<string, EvidenceValue> fields, Func<StatusCredit, double> fractionOfDirect,
        IReadOnlyDictionary<string, double>? creditPerRate = null, IReadOnlySet<string>? selfZones = null)
    {
        Dictionary<string, double>? adjusted = null;
        List<EvidenceValue>? resources = null, breakdown = null;
        Dictionary<string, ItemAmounts>? nestedItems = null, baseItems = null;
        double incoming = 0;
        var available = shares.AttackerShare;
        foreach (var status in statuses)
        {
            var self = status.Provider == attacker;
            var fromSupport = self && selfZones?.Contains(status.Zone) == true;
            var fraction = self && !fromSupport ? fractionOfDirect(status) : 0;
            var credit = self && !fromSupport ? available * fraction :
                creditPerRate != null ? creditPerRate.GetValueOrDefault(status.Zone) * status.Rate : status.Credit;
            if (credit <= 0 || !double.IsFinite(credit)) continue;
            if (self && !fromSupport) available -= credit;
            var basis = credit;
            double transferred = 0;
            var retained = selfZones == null ? status.Arts?.Points.GetValueOrDefault(status.Provider) ?? 0 : 0;
            var participating = (status.Arts?.Total ?? 0) - retained;
            if (status.Arts is { } arts && participating > 0)
            {
                var fixedCredit = credit * Math.Clamp(status.FixedRate / status.FullRate, 0, 1);
                // The inner baseline belongs to the status caster, who may differ from the attacker.
                var multiplier = arts.Multiplier / StatusArts.Factor(retained);
                basis = fixedCredit + (credit - fixedCredit) / multiplier;
                var pool = credit - basis;
                List<EvidenceValue> owners = [];
                foreach (var (owner, points) in arts.Points)
                {
                    if (owner == status.Provider && selfZones == null) continue;
                    var amount = pool * (points / participating);
                    var donor = BuffEvidence.Object(("character_key", new EvidenceText(owner)),
                        ("points", new EvidenceReal(points)), ("value", new EvidenceReal(amount)));
                    if (arts.Origins?.Get(owner) is EvidenceObject origins)
                        ((Dictionary<string, EvidenceValue>)donor.Fields)["origins"] = origins;
                    owners.Add(donor);
                    if (arts.Items?.GetValueOrDefault(owner) is { Total: > 0 } items && points > 0)
                        (nestedItems ??= [])[owner] = nestedItems.GetValueOrDefault(owner) + items * (amount / points);
                    if (owner == status.Provider) continue;
                    adjusted ??= new(shares.Contributions, StringComparer.Ordinal);
                    adjusted[status.Provider] -= amount;
                    adjusted[owner] = adjusted.GetValueOrDefault(owner) + amount;
                    transferred += amount;
                    if (owner == attacker) incoming += amount;
                }
                var detail = BuffEvidence.Object(("zone", new EvidenceText("arts_strength")),
                    ("event_key", new EvidenceText(status.Key)), ("status_line", new EvidenceInteger(status.Line)),
                    ("provider", new EvidenceText(status.Provider)), ("status_credit", new EvidenceReal(credit)),
                    ("base_credit", new EvidenceReal(basis)), ("arts_credit", new EvidenceReal(pool)),
                    ("multiplier", new EvidenceReal(multiplier)), ("sources", new EvidenceArray(owners)));
                if (fromSupport) ((Dictionary<string, EvidenceValue>)detail.Fields)["self_support"] = new EvidenceBoolean(true);
                (breakdown ??= []).Add(detail);
            }
            status.RetainedItemFraction = StatusItems.RetainedFraction(status, retained);
            var retainedItems = status.RetainedItemFraction * credit;
            if (!self && retainedItems.Total > 0)
                (baseItems ??= [])[status.Provider] = baseItems.GetValueOrDefault(status.Provider) + retainedItems;
            if (fromSupport && transferred > 0)
                fields["_self_support"] = new EvidenceReal(((EvidenceReal)fields["_self_support"]).Value - transferred);
            if (!status.TrackResources) continue;
            var row = BuffEvidence.Object(("line", new EvidenceInteger(status.Line)), ("key", new EvidenceText(status.Key)), ("provider", new EvidenceText(status.Provider)),
                ("rate", new EvidenceReal(status.FullRate)), ("fraction", new EvidenceReal(fraction)),
                ("credit", new EvidenceReal(self && !fromSupport && participating <= 0 ? 0 : basis)));
            if (!self && retainedItems.Total > 0 && basis > 0)
                ((Dictionary<string, EvidenceValue>)row.Fields)["_item_fraction"] = (retainedItems * (1 / basis)).Export();
            if (fromSupport)
                ((Dictionary<string, EvidenceValue>)row.Fields)["self_support"] = new EvidenceBoolean(true);
            else if (self && participating > 0)
                ((Dictionary<string, EvidenceValue>)row.Fields)["reserved"] = new EvidenceReal(credit - transferred);
            (resources ??= []).Add(row);
        }
        if (nestedItems != null) fields["_nested_items"] = StatusItems.Export(nestedItems);
        if (baseItems != null) fields["_status_base_items"] = StatusItems.Export(baseItems);
        if (incoming > 0) fields["_arts_support"] = new EvidenceReal(incoming);
        if (breakdown != null) fields["status_arts"] = new EvidenceArray(breakdown);
        if (resources != null) fields["_resource_effects"] = new EvidenceArray(resources);
        return adjusted == null ? shares : shares with { Contributions = adjusted };
    }
}
