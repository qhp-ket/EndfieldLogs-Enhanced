using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Resources;

internal static class ThunderArtsSpecs
{
    public static void Run(Action<bool,string> check, HitAllocator allocator, ReportHitInput template)
    {
        const string actor = "chr_0037_minghe", donor = "chr_donor";
        var ledger = new DamageShareLedger(allocator, new Dictionary<string, EvidenceObject>(), true);
        var buff = (EvidenceObject)EvidenceJson.Parse("""
            {"uid":"7","event_key":"talent","source_character_key":"chr_donor","target_character_key":"chr_0037_minghe",
             "target_actor_id":"1","start_ts_ms":800,"start_line_no":3,"end_ts_ms":1200,"end_line_no":14,
             "zone_effects":[{"zone":"arts_strength","element":"all","rate":40,"external_rdps_allowed":true}]}
            """);
        DamageShareResult Compute(string values, int own = 60, bool external = true, int action = 14)
        {
            var evidence = (EvidenceObject)EvidenceJson.Parse($$$"""
                {"character_key":"chr_0037_minghe","target_enemy_key":"enemy","source_actor_id":"1","target_actor_id":"3",
                 "hit_value":160,"ts_ms":1000,"line_no":10,"damage_element":"pulse","damage_school":"spell",
                 "skill_key":"chr_0037_minghe_specialfracture_thunderskill","action_id":{{{action}}},"damage_unit_index":0,
                 "dynamic_bb_values":{{{values}}},"static_arts_strength_entries":[{"source_type":"weapon_skill","rate":{{{own}}}}]}
                """);
            return ledger.Compute([template with { Evidence = evidence }], external ? [buff] : [], []);
        }
        static AlternateContributions View(DamageShareResult result, AttributionViews view) =>
            new ResourceEvidence(result, new(result.Hits, false), [], []).Calculate(new() { Views = view });
        static bool Near(double a, double b) => Math.Abs(a - b) < 1e-8;
        const string two = """{"7":3.3,"8":6.6,"9":10.56,"13":5.28}""";
        var hit = Compute(two);
        var self = View(hit, AttributionViews.Self);
        var direct = View(hit, AttributionViews.Support);
        var both = View(hit, AttributionViews.SelfSupport);
        var split = self.Sources.Total(actor, self.Totals[actor]);
        var kept = both.Sources.Total(actor, both.Totals[actor]);
        check(Near(hit.Totals[actor],136) && Near(hit.Totals.GetValueOrDefault(donor),24)
            && Near(split.Attacker,100) && Near(split.Support,36) && Near(self.Totals[donor],24),
            "Thunder isolates the talent from layer scaling and splash, sharing it once by points");
        check(Near(direct.Totals[actor],148) && Near(direct.Totals[donor],12)
            && Near(kept.Attacker,130) && Near(kept.Support,18) && Near(both.Totals[donor],12),
            "Direct retention applies to the eligible thunder multiplier only");
        check(Near(new ContributionSources(hit.Hits,false).Total(actor,136).Items.Direct.Weapon,36)
            && Near(split.Items.Support.Weapon,36) && Near(kept.Items.Support.Weapon,18)
            && Near(kept.Items.Direct.Weapon,18), "Thunder item arts follow the direct and support options");
        var personal = Compute(two,100,false);
        var external = Compute("""{"7":3.3,"9":4.092}""",0);
        check(Near(personal.Totals[actor],160) && Near(View(personal, AttributionViews.Self).Sources.Total(actor,160).Support,60)
            && Near(external.Totals[actor],160 / 1.24), "Personal and external thunder arts also work separately");
        foreach (var rate in new[] { .004, .0048, .006, .0072 })
        {
            var level = Compute(FormattableString.Invariant($"{{\"8\":10,\"9\":{10 * (1 + rate * 100)}}}"));
            check(Near(level.Totals[actor],160 * (1 + 60 * rate) / (1 + 100 * rate)),
                "Thunder uses the evidenced talent level and fifth potential");
        }
        foreach (var unknown in new[] { Compute(two,40), Compute(two,action:13), Compute("""{"8":6.6}""") })
            check(Near(unknown.Totals[actor],160) && Near(View(unknown, AttributionViews.Self).Sources.Total(actor,160).Support,0),
                "Missing or inconsistent evidence does not create thunder support credit");
    }
}
