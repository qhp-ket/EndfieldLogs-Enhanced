using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Realtime;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Resources;

internal static class StatusArtsSpecs
{
    private static EvidenceObject Change(EvidenceObject source, params (string Key, EvidenceValue Value)[] changes)
    {
        var fields = new Dictionary<string, EvidenceValue>(source.Fields);
        foreach (var (key, value) in changes) fields[key] = value;
        return new(fields);
    }

    public static void Run(Action<bool,string> check, HitAllocator allocator, ReportHitInput hit,
        EvidenceObject fracture, EvidenceObject guard, EvidenceObject consume)
    {
        var ledger = new DamageShareLedger(allocator, new Dictionary<string, EvidenceObject>(), true);
        var status = Change(fracture, ("source_static_arts_strength", new EvidenceInteger(60)));
        var buff = (EvidenceObject)EvidenceJson.Parse("""
            {"uid":"7","event_key":"talent","source_character_key":"chr_donor","target_character_key":"chr_breaker",
             "start_ts_ms":800,"start_line_no":3,"end_ts_ms":900,"end_line_no":6,
             "zone_effects":[{"zone":"arts_strength","element":"all","rate":40,"external_rdps_allowed":true}]}
            """);
        var expired = Change(buff, ("end_line_no", new EvidenceInteger(5)));
        var later = Change(buff, ("start_ts_ms", new EvidenceInteger(900)), ("start_line_no", new EvidenceInteger(6)),
            ("end_ts_ms", new EvidenceInteger(1200)));
        var cache = new LiveAllocationCache();
        DamageShareResult Compute(ReportHitInput input, params EvidenceObject[] windows) =>
            ledger.Compute([input], windows, [guard, consume], cache:cache);
        DamageShareResult Split(DamageShareResult result) => ResourceAllocation.Apply(result, [guard, consume]);
        static bool Near(double a, double b) => Math.Abs(a - b) < 1e-8;
        // With 60 personal and 40 external points, F(100)/F(60) = 9/8.
        // The donor earns 20/9 and the status retains 160/9 before resource sharing.
        var ordinary = Compute(hit, status, buff);
        var trial = Split(ordinary);
        check(Near(ordinary.Totals["attacker"],100) && Near(ordinary.Totals["chr_donor"],20.0/9)
            && Near(ordinary.Totals["chr_breaker"],160.0/9) && Near(trial.Totals["chr_supplier"],80.0/9)
            && Near(trial.Totals["chr_breaker"],80.0/9) && Near(trial.Totals["chr_donor"],20.0/9)
            && Near(trial.Totals.Values.Sum(),120), "Only the base of the applied fracture is resource eligible");
        AlternateContributions Project(DamageShareResult result, AttributionViews view, int percent = 50) =>
            new ResourceEvidence(result, new(result.Hits, false), [guard, consume], [])
                .Calculate(new(DirectPercent: percent) { Views = view });
        // Keep both worked examples in the settings page tied to the actual allocator.
        static bool Shown(double value, int expected) => Math.Round(value) == expected;
        const double rankFour = .24;
        ReportHitInput Example(double damage) => hit with
        {
            Evidence = Change(hit.Evidence, ("hit_value", new EvidenceReal(damage)))
        };
        EvidenceObject FractureAt(double rate, int personal) => Change(fracture,
            ("source_static_arts_strength", new EvidenceInteger(personal)),
            ("zone_effects", new EvidenceArray([Change((EvidenceObject)((EvidenceArray)fracture.Get("zone_effects")).Items[0],
                ("rate", new EvidenceReal(rate)))])));
        var ownDamage = (EvidenceObject)EvidenceJson.Parse("""
            {"uid":"9","event_key":"personal","source_character_key":"attacker","target_character_key":"attacker",
             "target_actor_id":"1","start_ts_ms":800,"end_ts_ms":1100,
             "zone_effects":[{"zone":"dmg_inc","element":"all","rate":1.5}]}
            """);
        var solo = Compute(Example(100_000 * 2.5 * 1.4), FractureAt(.40, 150), ownDamage);
        var soloSelf = Project(solo, AttributionViews.Self);
        check(Shown(solo.Totals["attacker"],250000) && Shown(solo.Totals["chr_breaker"],100000) &&
            Shown(soloSelf.Totals["attacker"],282854) && Shown(soloSelf.Totals["chr_breaker"],67146),
            "Settings example: 150% personal damage and 40% fracture");
        var strengthenedRate = rankFour * StatusArts.Factor(200 + 45);
        check(Near(rankFour * StatusArts.Factor(200), .432) && Shown((strengthenedRate - rankFour) * 10000, 2158),
            "Rank-four fracture before and after Minghe's 45 points");
        const double baseHit = 100_000;
        var strengthened = Compute(Example(baseHit * (1 + strengthenedRate)), FractureAt(strengthenedRate, 200),
            Change(buff, ("zone_effects", EvidenceJson.Parse("""
                [{"zone":"arts_strength","element":"all","rate":45,"external_rdps_allowed":true}]
                """))));
        var enhancedSelf = Project(strengthened, AttributionViews.Self);
        var artsPool = baseHit * (strengthenedRate - rankFour);
        bool ArtsRatio(double breaker, double donor, int expectedPerMille) =>
            Near(breaker + donor - baseHit * rankFour, artsPool) &&
            Shown(donor / artsPool * 1000, expectedPerMille);
        check(ArtsRatio(strengthened.Totals["chr_breaker"], strengthened.Totals["chr_donor"], 110) &&
            ArtsRatio(enhancedSelf.Totals["chr_breaker"], enhancedSelf.Totals["chr_donor"], 184),
            "Settings example: only arts enhancement, excluding base fracture and hit damage");
        var selfOnly = Project(ordinary, AttributionViews.SelfResource);
        check(Near(selfOnly.Totals["chr_breaker"],32.0/3) && Near(selfOnly.Totals["chr_donor"],8.0/3)
            && Near(selfOnly.Totals["chr_supplier"],20.0/3),
            "Nested personal arts participate even without a self buff on the attacking character");
        var equipment = Change(status, ("_static_arts_items", new ItemAmounts(30,20,10).Export()));
        var weapon = Change(buff, ("event_key", new EvidenceText("buff_wpn_test")));
        var gear = Compute(hit, equipment, weapon);
        var gearOff = new ContributionSources(gear.Hits, false);
        var gearOn = Project(gear, AttributionViews.SelfResource);
        var gearCombined = Project(gear, AttributionViews.SelfCombined);
        var casterGear = gearOn.Sources.Total("chr_breaker",gearOn.Totals["chr_breaker"]).Items.Support;
        check(Near(gearOff.Total("chr_breaker",160.0/9).Items.Support.Total,40.0/9)
            && Near(gearOff.Total("chr_donor",20.0/9).Items.Support.Weapon,20.0/9)
            && Near(casterGear.Weapon,2) && Near(casterGear.Equipment,4.0/3) && Near(casterGear.Suit,2.0/3)
            && Near(gearOn.Sources.Total("chr_supplier",20.0/3).Items.Support.Total,0),
            "Status arts preserve each equipment source and exclude the resource owner");
        check(Near(gearCombined.Sources.Total("chr_donor",2.0/3).Items.Support.Weapon,2.0/3)
            && Near(gearCombined.Sources.Total("chr_breaker",gearCombined.Totals["chr_breaker"]).Items.Support.Total,1),
            "Nested item credits follow both direct-retention steps");
        var gearResources = Project(gear, AttributionViews.Resource);
        check(Near(gearResources.Sources.Total("chr_breaker",80.0/9).Items.Support.Total,20.0/9)
            && Near(gearResources.Sources.Hit(0,"attacker","chr_breaker",80.0/9).Items.Support.Total,20.0/9),
            "Resource transfers reduce the retained item portion of that status in totals and hits");
        var support = Project(ordinary, AttributionViews.Support);
        var both = Project(ordinary, AttributionViews.Combined);
        // 20 -> 10 status -> 5/9 external arts + 85/9 base (85/18 guard).
        check(Near(support.Totals["attacker"],110) && Near(support.Totals["chr_donor"],5.0/9)
            && Near(support.Totals["chr_breaker"],85.0/9) && !support.Totals.ContainsKey("chr_supplier")
            && support.Sources.Total("chr_donor",5.0/9).Resource == null,
            "Each multiplier yields once to its own base without invoking resource tracking");
        check(Near(both.Totals["attacker"],110) && Near(both.Totals["chr_donor"],5.0/9)
            && Near(both.Totals["chr_supplier"],85.0/18) && Near(both.Totals["chr_breaker"],85.0/18)
            && Near(both.Totals.Values.Sum(),120), "Only the revised status base funds guard consumption");
        var zero = Project(ordinary, AttributionViews.Combined, 0);
        var full = Project(ordinary, AttributionViews.Combined, 100);
        var quarter = Project(ordinary, AttributionViews.Support, 25);
        check(Near(quarter.Totals["attacker"],105) && Near(quarter.Totals["chr_donor"],1.25),
            "The slider controls the direct share of each amplification, not the support share");
        check(Near(full.Totals["attacker"],120) && Near(full.Totals.Values.Sum(),120)
            && trial.Totals.All(row => Near(zero.Totals[row.Key],row.Value)) && Near(ordinary.Totals["attacker"],100),
            "The support slider endpoints restore all credit or retain the original resource calculation");
        var after = Split(Compute(hit, status, expired, later));
        check(!after.Totals.ContainsKey("chr_donor") && Near(after.Totals["chr_supplier"],10),
            "An end on the application line and a later start are excluded, while personal arts stay in the base");
        var snapshot = Change(status, ("start_line_no", new EvidenceInteger(8)), ("start_ts_ms", new EvidenceInteger(950)),
            ("snapshot_update", new EvidenceBoolean(true)));
        var original = Change(status, ("end_ts_ms", new EvidenceInteger(950)));
        check(Near(Compute(hit, original, snapshot, buff).Totals["chr_donor"],20.0/9),
            "A refresh retains the original status application snapshot");
        var self = hit with { Evidence = Change(hit.Evidence, ("character_key",new EvidenceText("chr_breaker"))) };
        var own = Split(Compute(self, status, buff));
        check(Near(own.Totals["chr_supplier"],80.0/9) && Near(own.Totals["chr_donor"],20.0/9)
            && Near(own.Totals.Values.Sum(),120), "The same split applies when the status caster also attacks");
        var selfBuff = Project(Compute(self, status, buff), AttributionViews.SelfResource);
        var ownSources = selfBuff.Sources.Total("chr_breaker", selfBuff.Totals["chr_breaker"]);
        var nested = Project(Compute(self, status, buff), AttributionViews.SelfCombined);
        var nestedSources = nested.Sources.Hit(0, "chr_breaker", "chr_breaker", nested.Totals["chr_breaker"]);
        check(Near(ownSources.Attacker, 100) && Near(ownSources.Support, 32.0/3) &&
            Near(selfBuff.Totals["chr_supplier"], 20.0/3) && Near(selfBuff.Totals["chr_donor"], 8.0/3) &&
            Near(nestedSources.Attacker, 110) && Near(nestedSources.Support, 31.0/6) &&
            Near(nested.Totals["chr_supplier"], 25.0/6) && Near(nested.Totals["chr_donor"], 2.0/3),
            "Self-cast status pays the resource share from support after reserving the nested arts credit");
        var donor = hit with { Evidence = Change(hit.Evidence, ("character_key",new EvidenceText("chr_donor"))) };
        var donated = Compute(donor, status, buff);
        var sources = new ContributionSources(donated.Hits, false).WithResources(false);
        var total = donated.Totals["chr_donor"];
        check(Near(sources.Total("chr_donor",total).Attacker,100) && Near(sources.Hit(0,"chr_donor","chr_donor",total).Support,20.0/9),
            "The attacker can independently earn support from another character's debuff");
        var donatedSelf = Project(donated, AttributionViews.SelfResource);
        var donorParts = donatedSelf.Sources.Total("chr_donor", donatedSelf.Totals["chr_donor"]);
        check(Near(donorParts.Attacker,100) && Near(donorParts.Support,8.0/3)
            && Near(donatedSelf.Totals["chr_breaker"],32.0/3) && Near(donatedSelf.Totals["chr_supplier"],20.0/3),
            "The arts donor is external to the status even when dealing the hit with self attribution enabled");
        var returned = Project(donated, AttributionViews.Combined);
        var actorZones = returned.Sources.Hit(0,"chr_donor","chr_donor",returned.Totals["chr_donor"]);
        check(Near(actorZones.Attacker,110) && Near(actorZones.Support,5.0/9) && Near(returned.Totals.Values.Sum(),120),
            "The attacker retains a separate nested arts credit after both splits");
        var selfStatus = Project(Compute(self, status, buff), AttributionViews.Combined);
        check(Near(selfStatus.Totals["chr_supplier"],85.0/18) && Near(selfStatus.Totals["chr_donor"],5.0/9)
            && Near(selfStatus.Totals.Values.Sum(),120), "The attacker can also be the direct status caster");
        var spell = hit with { Evidence = Change(hit.Evidence, ("damage_element",new EvidenceText("fire")), ("damage_school",new EvidenceText("spell"))) };
        var conduct = Change(status, ("event_key",new EvidenceText(ResourceRules.Conduct)),
            ("zone_effects",EvidenceJson.Parse("""[{"zone":"vuln_taken","element":"all","rate":0.2}]""")));
        check(Near(Compute(spell, conduct, buff).Totals["chr_donor"],20.0/9)
            && !Compute(spell, Change(conduct, ("event_key", new EvidenceText("unrelated"))), buff).Totals.ContainsKey("chr_donor"),
            "Conductivity uses the debuff curve, ordinary vulnerability does not");
        var corrosion = Change(status, ("event_key",new EvidenceText(ResourceRules.ForcedCorrosion)),
            ("zone_effects", EvidenceJson.Parse("""[{"zone":"res","element":"fire","rate":20}]""")));
        var observed = spell with { Evidence = Change(spell.Evidence,
            ("packet_attr_details", EvidenceJson.Parse("""{"defender":["98:-20"]}"""))) };
        check(Near(Compute(observed, corrosion, buff).Totals["chr_donor"],20.0/9)
            && !Compute(spell, corrosion, buff).Totals.ContainsKey("chr_donor"),
            "Only a resolved resistance credit can pay the arts providers of corrosion");
        var mixed = Change(corrosion, ("dynamic_effects", EvidenceJson.Parse("""
            [{"zone":"res","element":"fire","external_rdps_allowed":true,"parameter_keys":["def_decrease","additional_def_decrease"],
              "parameter_snapshots":[{"ts_ms":940,"line_no":7,"operation_seq":2,"status":"attribute_parameters_observed",
              "bb_values":{"def_decrease":-15,"additional_def_decrease":-5}}]}]
            """)));
        check(Near(Compute(observed, mixed, buff).Totals["chr_donor"],5.0/3),
            "A separate flat reduction does not give the arts donor extra credit");
        var other = Change(buff, ("uid",new EvidenceText("alt")), ("source_character_key",new EvidenceText("chr_other")),
            ("end_ts_ms",new EvidenceInteger(1100)), ("target_character_key",new EvidenceText("attacker")),
            ("zone_effects",EvidenceJson.Parse("""[{"zone":"dmg_inc","element":"all","rate":0.25}]""")));
        var baseline = Compute(hit, fracture, other);
        var enhanced = Compute(hit, status, other, buff);
        check(Near(baseline.Totals["attacker"], enhanced.Totals["attacker"])
            && Near(baseline.Totals["chr_other"], enhanced.Totals["chr_other"])
            && Near(baseline.Totals["chr_breaker"], enhanced.Totals["chr_breaker"] + enhanced.Totals["chr_donor"]),
            "A nested arts pool neither dilutes another support zone nor changes the damage baseline");
    }
}
