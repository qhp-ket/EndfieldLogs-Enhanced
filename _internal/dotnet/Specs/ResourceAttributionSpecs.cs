using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static EvidenceObject Obj(string json) => (EvidenceObject)EvidenceJson.Parse(json);
    private static EvidenceObject Buff(string key, string actor, int line, string uid = "", int end = 100, string bb = "{}") =>
        Obj($$"""{"event_key":"{{key}}","source_character_key":"{{actor}}","target_actor_id":"8","uid":"{{uid}}","ts_ms":{{(line < 5 ? 10 : 100)}},"line_no":{{line}},"end_ts_ms":{{end}},"bb_values":{{bb}}}""");
    private static EvidenceObject Hit(string key, string owner = "chr_admin", string extra = "") =>
        Obj($$"""{"skill_key":"{{key}}","character_key":"{{owner}}","target_actor_id":"8","event_inst_id":"77","line_no":12,"ts_ms":100,{{extra}}"rdps_contributions":{"{{owner}}":100000,"chr_support":28000} }""");
    private static DamageShareResult Ordinary(EvidenceObject hit) => new(
        [new ReportHitInput(hit, new Dictionary<System.Numerics.BigInteger,EvidenceValue>(), new Dictionary<System.Numerics.BigInteger,EvidenceValue>(), new Dictionary<System.Numerics.BigInteger,EvidenceValue>())],
        [], new Dictionary<string, double> { [Text(hit,"character_key")] = 100000, ["chr_support"] = 28000 }, Obj("{}"));

    private static double Units(ContributionSources sources, DamageShareResult result, string owner, string endpoint)
    {
        double total = 0;
        for (int i = 0; i < result.Hits.Count; i++)
        {
            var hit = result.Hits[i].Evidence;
            var credits = ReportTimeline.Credits(hit.Get("rdps_contributions") as EvidenceObject,
                i, Text(hit, "character_key"), sources, id => id);
            foreach (var credit in credits.Items.OfType<EvidenceObject>())
                if (Text(credit, "character_key") == owner)
                    total += Number(credit.Get("resource_weights") as EvidenceObject, endpoint);
        }
        return total;
    }

    private static void SkillProvenance(Action<bool, string> check)
    {
        const string chen = "chr_0005_chen", combo = chen + "_combo_skill", normal = chen + "_normal_skill";
        EvidenceObject Grant(int line, string trigger) => new(new Dictionary<string, EvidenceValue>(
            Buff(Guard, chen, line, line == 1 ? "1" : "").Fields) { ["_grant_origin"] = Obj(trigger) });
        var parent = Obj("""{"uid":"19","source_character_key":"chr_0005_chen","origin_observations":[{"environmentType":"Skill","templateStrId":"chr_0005_chen_combo_skill"}]}""");
        var records = new[] {
            Grant(1, """{"environmentType":"Buff","environmentInstId":"19"}"""),
            Grant(2, """{"environmentType":"Skill","templateStrId":"chr_0005_chen_normal_skill"}"""),
            Grant(3, """{"environmentType":"Skill","templateStrId":"chr_0004_pelica_combo_skill_projhit"}"""),
            Buff(Guard, chen, 4), Buff(Crush, "chr_admin", 6, "77", 110, """{"count":4}""")
        };
        var resolver = new SkillEffectOrigins([parent, .. records], null);
        var resolved = resolver.Bind(records, false);
        var reconnected = new SkillEffectOrigins([parent, .. records], null,
            [new(0, 1, 0, 0), new(1, 2, 1, 1)]);
        check(Origin.SkillOf(reconnected.Bind(records, false)[0]) == "",
            "A grant cannot inherit a parent from a previous session");
        var converted = Origin.WithIndependentLevel(Origin.From([new(chen, combo), new(chen, normal)]),
            4, Origin.Single(new(chen, normal)));
        var shares = converted.SkillShares().ToDictionary();
        check(shares[new(chen, combo)] == 0.375 && shares[new(chen, normal)] == 0.625 && converted.Units == 4,
            "Conversion preserves two skills on one actor and reserves the independent level");
        var ordinary = Ordinary(Hit(Crush));
        var sources = new ContributionSources(ordinary.Hits, true);
        var result = ResourceAllocation.Apply(ordinary, resolved, sources: sources);
        var live = ResourceAllocation.Apply(ordinary, records, totalsOnly: true);
        var credits = ReportTimeline.Credits(result.Hits[0].Evidence.Get("rdps_contributions") as EvidenceObject,
            0, "chr_admin", sources, id => id);
        var credit = credits.Items.OfType<EvidenceObject>().Single(row => Text(row, "character_key") == chen);
        var terms = credit.Get("resource_terms") as EvidenceObject;
        var units = credit.Get("resource_weights") as EvidenceObject;
        foreach (var skill in new[] { combo, normal, "" })
        {
            var key = new ResourceTerm(Crush, "", skill).Key;
            var count = skill == "" ? 2 : 1;
            check(Number(terms, key) == count * 12500 && Number(units, key) == count,
                "Each grant carries its own skill, preserving unknown and conflicting origins");
        }
        check(result.Totals[chen] == 50000 && result.Totals.OrderBy(x => x.Key).SequenceEqual(live.Totals.OrderBy(x => x.Key)),
            "Skill detail leaves the per-actor live allocation unchanged");
    }

    internal static void Run(Action<bool,string> check)
    {
        SkillProvenance(check);
        SelfBuffs(check);
        ConversionChains(check);
        IndependentLevels(check);
        ResourceTiming(check);
        ResourceLifetimes(check);
        DirectStatuses(check);
        SnapshotOwnership(check);
        RepeatedApplications(check);
        LiveProjections(check);
        BatchOrder(check);
        Kaitian(check);
        PogranichnikSlashes(check);
        ConsumedBuffs(check);
        const string chen = "chr_0005_chen", actor = "chr_admin", pulse = "buff_common_energy_shard_attached_pulse";
        var records = Enumerable.Range(1, 4).Select(i => Buff(Guard, chen, i, i == 1 ? "1" : "")).ToList();
        records.Add(Buff(Crush, actor, 6, "77", 110, """{"count":4}"""));
        var ordinary = Ordinary(Hit(Crush));
        var origins = new ContributionSources(ordinary.Hits, true);
        var result = ResourceAllocation.Apply(ordinary, records, sources: origins);
        check(Units(origins, result, chen, Crush) == 4, "Four guards settle as four weight units");
        var incomplete = new ContributionSources(ordinary.Hits, true);
        var partial = ResourceAllocation.Apply(ordinary, records.Skip(1).ToArray(),
            weights: new(AttackerPercent: 75), sources: incomplete);
        check(Units(incomplete, partial, chen, Crush) == 3, "Unknown guard and payout percentage cannot inflate known weight");
        check(origins.Total(actor, result.Totals[actor]) == new RDamageSources(50000, 0, 0)
            && origins.Total("chr_support", 28000) == new RDamageSources(0, 28000, 0)
            && origins.Total(chen, 50000) == new RDamageSources(0, 0, 50000),
            "Crush separates the hitter, independent support and consumed guard credit");
        check(result.Totals[chen] == 50000 && result.Totals[actor] == 50000 && result.Totals["chr_support"] == 28000,
            "Four guard stacks split only the residual crush; an ordinary external credit is unchanged");
        foreach (var percent in new[] {0, 1, 37, 75, 99, 100})
        {
            var adjusted = ResourceAllocation.Apply(ordinary, records, weights: new(AttackerPercent: percent));
            check(Math.Abs(adjusted.Totals[actor] - 1000 * percent) < 1e-6 &&
                Math.Abs(adjusted.Totals.GetValueOrDefault(chen) - 1000 * (100-percent)) < 1e-6 &&
                adjusted.Totals["chr_support"] == 28000 && (percent != 100 || ReferenceEquals(adjusted,ordinary)),
                "Only the eligible share is adjustable, including both endpoints");
        }
        check(ResourceAllocation.Apply(ordinary, records.Skip(1).ToArray(), weights:new(AttackerPercent:0)).Totals[actor] == 25000,
            "Even at zero, the attacker retains unobserved guard layers");
        check(ordinary.Totals[actor] == 100000 && ordinary.Hits[0].Evidence.Get("resource_attribution") is EvidenceNull
            && ResourceAllocation.Apply(ordinary, records).Totals[chen] == 50000, "Repeated live projection leaves the ordinary cache intact");
        check(ResourceAllocation.Apply(ordinary, records.Skip(1).ToArray()).Totals[chen] == 37500,
            "Unknown layer retains its fraction with the attacker");
        check(ResourceAllocation.Apply(Ordinary(Hit("buff_physical_do_crushed_extra")), records).Totals.Count == 2,
            "A similar skill name never enters the whitelist");
        var ownSources = new ContributionSources(ordinary.Hits, true);
        var own = ResourceAllocation.Apply(ordinary, [Buff(Guard, actor, 1, "1"), records[^1]], sources: ownSources);
        check(ownSources.Total(actor, 100000) == new RDamageSources(87500, 0, 12500),
            "Self-supplied guard retains its role without transferring credit or filling unknown stacks");
        check(ReferenceEquals(own, ordinary), "Self-provided and unknown stacks cause no transfer");
        var tracker = new ResourceProvenance();
        foreach (var row in records) tracker.Observe(row);
        tracker.Observe(Buff(Fracture, actor, 9, "78", 110, """{"count":4}"""));
        check(tracker.Effect(9) == null, "Spent stacks cannot be reused");
        check(ResourceAllocation.Apply(ordinary, [Buff(Guard, chen, 1, "1", 99), records[^1]]).Totals.Count == 2,
            "Expired resources cannot fund a later hit");
        var rossi = Hit("chr_0028_wulfa_combo_3_skill", "chr_0028_wulfa",
            """" "action_id":234,"dynamic_bb_values":{"226":1},"calc_bb_values":{"227":{"atk_scale_once":1.8},"228":{"atk_scale_once":4.8}}, """");
        var boosted = ResourceAllocation.Apply(Ordinary(rossi), [Buff(pulse, chen, 1, "1")]);
        check(Math.Abs(boosted.Totals[chen] - 18750) < 1e-6, "Only the extra coefficient of Rossi's second combo transfers");
        check(Math.Abs(ResourceAllocation.Apply(Ordinary(rossi), [Buff(pulse,chen,1,"1")], weights:new(AttackerPercent:0))
            .Totals[chen] - 37500) < 1e-6, "Zero percent still preserves the base skill coefficient");
        ColdHits(check);
        CorrosionHits(check);
        StatusFinisherHits(check);
        var slash = Hit("chr_0026_lastrite_combo_skill", "chr_0026_lastrite",
            """ "calc_bb_values":{"23":{"final_combo_atkscale":8.8}},"dynamic_bb_values":{"24":3}, """);
        var ice = Enumerable.Range(1, 3).Select(i => Buff("buff_common_energy_shard_attached_cryst", chen, i, i==1 ? "9" : "")).ToArray();
        var slashResult = ResourceAllocation.Apply(Ordinary(slash), ice);
        check(Math.Abs(slashResult.Totals[chen] - 50000d * 9 / 11) < 1e-6, "Last Rite's slash retains its baseline");
        var yvonne = Hit("chr_0017_yvonne_normal_skill_projhit", "chr_0017_yvonne", """ "dynamic_bb_values":{"19":3,"20":10}, """);
        check(ResourceAllocation.Apply(Ordinary(yvonne), ice).Totals[chen] == 37500, "Yvonne shares only freeze and stack increments");
        check(ResourceAllocation.Apply(Ordinary(yvonne), [Buff(pulse, chen, 1, "1")]).Totals.Count == 2,
            "An incompatible element never funds Yvonne");
        tracker = new();
        tracker.Observe(Buff(pulse, chen, 1, "1"));
        tracker.Observe(Buff(Conduct, Minghe, 5, "34", 900, """{"count":2,"duration":18}"""));
        tracker.Observe(Buff(Thunder, Minghe, 6, "43"));
        tracker.Observe(Buff(Crush, actor, 7, "44"));
        var detonation = Hit(Explosion, Minghe, """ "dynamic_bb_values":{"7":3.3,"8":6.6}, """);
        check(tracker.Direct(detonation)?.Weights is { } weights && weights[Minghe] == .75 && weights[chen] == .25 && tracker.Direct(detonation) == null,
            "Thunder inherits the native level, converter and consumed layer, then clears on explosion");
        check(!StatusEffect(Conduct, "physical") && !StatusEffect(Conduct, "ether") && StatusEffect(Conduct, "fire"),
            "Minghe keeps the special physical and ether benefits");
        // Two independent effects from the same provider. Only the actual status is shared.
        var allyHit = Hit("ally");
        var allyFields = (Dictionary<string,EvidenceValue>)allyHit.Fields;
        allyFields["rdps_contributions"] = Obj("""{"chr_admin":100000,"chr_0037_minghe":28000,"chr_arts":9000}""");
        allyFields["_resource_effects"] = new EvidenceArray([Obj("""{"provider":"chr_0037_minghe","line":5,"credit":20000,"rate":0.25}""")]);
        var ally = Ordinary(allyHit) with { Totals = new Dictionary<string, double> { [actor]=100000, [Minghe]=28000, ["chr_arts"]=9000 } };
        var status = ResourceAllocation.Apply(ally, [Buff(pulse, chen, 1, "1"), Buff(Conduct, Minghe, 5, "34", 900, """{"count":2,"duration":18}""")]);
        check(status.Totals[actor] == 100000 && status.Totals["chr_arts"] == 9000 && status.Totals[chen] == 2500
            && status.Totals[Minghe] == 25500, "External conduct pays from its own credit only, preserving other buffs and arts");
        // The hitter also supplied the pulse. Its incoming conduct share cannot be paid out again.
        allyFields["skill_key"] = new EvidenceText(Crush);
        var mixed = new ContributionSources(ally.Hits, true);
        var combined = ResourceAllocation.Apply(ally, [Buff(pulse, actor, 1, "2"), .. records,
            Buff(Conduct, Minghe, 5, "34", 18100, """{"count":2,"duration":18}""")], sources: mixed);
        check(mixed.Total(actor, 52500) == new RDamageSources(50000, 0, 2500)
            && mixed.Hit(0, actor, actor, 52500) == mixed.Total(actor, 52500)
            && mixed.Total("chr_arts", 9000) == new RDamageSources(0, 9000, 0)
            && mixed.Total(Minghe, 25500) == mixed.Hit(0, actor, Minghe, 25500),
            "Incoming resource shares stay distinct from the same hit's own damage and buff shares");
        check(combined.Totals[actor] == 52500 && combined.Totals[chen] == 50000 && combined.Totals[Minghe] == 25500
            && combined.Totals["chr_arts"] == 9000, "Independent status and direct pools each split exactly once");
        allyFields["skill_key"] = new EvidenceText("ally");
        allyFields["ts_ms"] = new EvidenceInteger(12100);
        var prolonged = ResourceAllocation.Apply(ally, [Buff(pulse, chen, 1, "1"), Buff(Conduct, Minghe, 5, "34", 18100, """{"count":2,"duration":18}""")]);
        check(prolonged.Totals[chen] == 10000 && prolonged.Totals[Minghe] == 18000 && prolonged.Totals[actor] == 100000,
            "Only consumed layers sustain forced conduction after the baseline duration");
        var initial = Buff("buff_common_try_natural_fire_triggered", "chr_0032_lizhiyan", 5, "40", 110,
            """{"corrupt_duration":15,"max_def_decrease":-40}""");
        var corrosion = Buff("buff_common_natural_fire_triggered", "chr_0032_lizhiyan", 6, "42", 25100,
            """{"duration":25,"max_def_decrease":-44,"consumed_layer":1}""");
        var source = Buff("buff_common_energy_shard_attached_fire", chen, 1, "1");
        var effectHit = Hit("ordinary", "chr_0032_lizhiyan", """ "_resource_effects":[{"line":6,"provider":"chr_0032_lizhiyan","rate":44,"fraction":0.3055555555555556}], """);
        const string jue = "chr_0032_lizhiyan";
        var teamHit = Hit("teammate");
        var teamFields = (Dictionary<string,EvidenceValue>)teamHit.Fields;
        teamFields["rdps_contributions"] = Obj("""{"chr_admin":100000,"chr_0032_lizhiyan":28000}""");
        teamFields["_resource_effects"] = new EvidenceArray([Obj("""{"provider":"chr_0032_lizhiyan","line":6,"rate":44,"credit":22000}""")]);
        var team = Ordinary(teamHit) with { Totals = new Dictionary<string, double> { [actor]=100000, [jue]=28000 } };
        var teamResult = ResourceAllocation.Apply(team, [source, initial, corrosion]);
        var quarter = ResourceAllocation.Apply(team, [source, initial, corrosion], weights:new(AttackerPercent:25));
        check(quarter.Totals[actor] == 100000 && quarter.Totals[chen] == 15000 && quarter.Totals[jue] == 13000,
            "The adjustable split applies to the corrosion provider's eligible credit, preserving both the cap and attacker");
        check(teamResult.Totals[actor] == 100000 && teamResult.Totals[chen] == 10000 && teamResult.Totals[jue] == 18000,
            "Only the 40/44 ordinary part of a teammate's 22000 corrosion credit is eligible");
        var capped = ResourceAllocation.Apply(Ordinary(effectHit), [source, initial, corrosion]);
        check(Math.Abs(capped.Totals[chen] - 100000d * 20 / 144) < 1e-6, "Corrosion above the ordinary cap stays with its enhancer");
        ((Dictionary<string,EvidenceValue>)effectHit.Fields)["ts_ms"] = new EvidenceInteger(15100);
        check(ResourceAllocation.Apply(Ordinary(effectHit), [source, initial, corrosion]).Totals.Count == 2,
            "Extension after ordinary corrosion expires is exclusive");
    }
}
