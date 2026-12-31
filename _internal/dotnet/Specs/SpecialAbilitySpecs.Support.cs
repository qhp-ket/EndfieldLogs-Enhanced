using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Realtime;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Reporting.AbilityEffects;

internal static partial class SpecialAbilitySpecs
{
    private static void Scales(Action<bool,string> check)
    {
        var points = new ItemAmounts(100,50,0);
        double Gain(string key, double value, double rate, int? potential) =>
            Fraction(key,value,points,rate,potential).Total * rate;
        check(Near(Gain(Arclight,300,.312,3),.156) && Near(Gain(Arclight,300,.15,0),.075) &&
            Gain(Arclight,300,.312,2)==0, "Arclight's third potential changes the Intellect rate, not the number of contributors");
        check(Near(Gain(Xaihi,500,.39,0),.045) && Near(Gain(Xaihi,500,.429,5),.0495) &&
            Near(Gain(Xaihi,1300,.60,0),.015) && Gain(Xaihi,1400,.60,0)==0,
            "Xaihi keeps fixed amplification and ignores points above the tier-specific cap");
        check(Near(Gain(Lino,1600,.60,0),.02) && Near(Gain(Lino,1600,.72,5),.024),
            "Lino credits the marginal increase below the boosted cap, without the flat attack bonus");
        check(Near(Gain(Mimino,400,.18,0),.03) && Near(Gain(Mimino,600,.242,5),.033),
            "Mimino applies potential five to both the fixed and capped Will terms");
        check(Near(Gain(Jue,420.499,.0925624,0),.01875) && Near(Gain(Jue,420.499,.1525624,1),.01875) &&
            Near(Gain(Jue,500,.17,5),.03) && Near(Gain(Jue,650,.198,5),.028),
            "Jue's two Will formulas preserve both potential bonuses and the ultimate cap");
        check(Near(Gain(Jue,560,.11,0),.01875) && Gain(Jue,1600d/3,.32/3,0)==0 && Gain(Jue,500,.123,0)==0 && Gain(Jue,100,.10,0)==0 &&
            Gain("chr_future",300,.15,0)==0 && Gain(Arclight,double.NaN,.15,0)==0,
            "Ambiguous cap tiers, unrelated rates and missing or contradictory evidence remain personal");
        check(Zone(Xaihi,"buff_common_affixes_enhance_natural")=="amp" &&
            Zone(Xaihi,"buff_chr_0011_seraph_ultimate_effect")==null &&
            Zone(Jue,"buff_common_affixes_vulnerable_crystal_lizhiyan_child")==null &&
            Zone(Lino,"buff_common_affixes_enhance_crystal")==null &&
            Zone(Mimino,"buff_common_affixes_enhance_physical")==null &&
            Zone(Arclight,"buff_chr_0007_ikut_atk_buff_talent")=="dmg_inc",
            "Only selected final buff templates can transfer the caster's item share");
    }

    private static void Support(Action<bool,string> check, HitAllocator allocator, ReportHitInput template, AbilityContribution gear)
    {
        var window = Obj("""
            {"uid":"test","event_key":"buff_chr_0039_mimino_ultimate_skill_vulnerable_physical_kid",
             "source_character_key":"chr_0039_mimino","source_actor_id":"2","target_character_key":"enemy","target_actor_id":"3",
             "start_line_no":5,"start_ts_ms":900,"end_ts_ms":1100,"bb_values":{"rate":0.13},
             "zone_effects":[{"zone":"fragile","element":"physical","rate":0.13}]}
            """);
        var baseline = new StaticBaselineResult(new Dictionary<string,EvidenceObject>(),false,new Dictionary<string,double>(),[],
            new Dictionary<string,HashSet<string>>(),new Dictionary<string,string>())
            { Abilities = new Dictionary<string,AbilityContribution> { [Mimino]=gear, [Jue]=gear, [Arclight]=gear } };
        var observations = new EntityObservationState();
        observations.Observe(new EntityStatsEvidence("2", EntityStatsDecoder.Snapshot(Mimino, "character", 90,
            [new(42,150,100)], 880, true)), 2, 880);
        var panel = AbilityPanel.Capture(observations).Single();
        check(panel == new AbilityPanel(Mimino,"2",880,2,150,100,false),
            "A non-attacking caster keeps just its relevant stat, actor and application coordinates");
        var after = panel with { Value=200, Time=900, Line=6 };
        EvidenceObject Mark(params AbilityPanel[] panels) => AbilitySources.WithSources([window],panels,baseline)[0];
        observations.Observe(new EntityStatsEvidence("2", EntityStatsDecoder.Snapshot(Mimino, "character", 90,
            [new(42,150,100),new(42,160,100)], 890, true)), 3, 890);
        check(ReferenceEquals(Mark(AbilityPanel.Capture(observations)),window),
            "A conflicting replacement panel cannot silently reuse an older matching value");
        var marked = Mark(panel,after);
        var item = AbilitySources.Fraction(marked,"fragile",.13);
        check(Near(item.Weapon*13,.6) && Near(item.Equipment*13,.4) && !window.Fields.ContainsKey("_ability_fraction") &&
            AbilitySources.Fraction(marked,"amp",.13).Total==0 && AbilitySources.Fraction(marked,"fragile",.1).Total==0,
            "Only the active caster panel before application and the matching resolved rate can fund a buff");
        check(ReferenceEquals(Mark(after),window) && ReferenceEquals(Mark(panel with { Actor="3" }),window) &&
            ReferenceEquals(Mark(panel with { Character="unknown" }),window),
            "A later panel or a different actor cannot fill missing evidence");
        var jue = Set(window,("event_key",new EvidenceText("buff_common_affixes_vulnerable_natural")),
            ("source_character_key",new EvidenceText(Jue)),("bb_values",Obj("""{"rate":0.15}""")));
        var form = panel with { Character=Jue, Value=400 };
        check(!ReferenceEquals(AbilitySources.WithSources([jue],[form],baseline)[0],jue) &&
            ReferenceEquals(AbilitySources.WithSources([jue],[form with { IntellectForm=true }],baseline)[0],jue),
            "Jue's Intellect stance cannot borrow a Will-based vulnerability");
        var hit = template with { Evidence=Set(template.Evidence,("hit_value",new EvidenceReal(113))) };
        var ledger = new DamageShareLedger(allocator,new Dictionary<string,EvidenceObject>(),true);
        var old = ledger.Compute([hit],[window],[]);
        var ordinary = ledger.Compute([hit],[marked],[]);
        var contribution = new ContributionSources(ordinary.Hits,false).Total(Mimino,ordinary.Totals[Mimino]);
        check(Near(contribution.Items.Support.Weapon,.6) && Near(contribution.Items.Support.Equipment,.4) &&
            Near(contribution.Support,13) && contribution.Items.Direct.Total == 0 &&
            old.Totals.All(kv => Near(ordinary.Totals[kv.Key],kv.Value)),
            "A support caster needs no hit and receives only its gear fraction within ordinary rDMG");
        var cache = new LiveAllocationCache();
        var later = hit with { Evidence=Set(hit.Evidence,("ts_ms",new EvidenceInteger(1200)),("line_no",new EvidenceInteger(12))) };
        ledger.Compute([hit,later],[marked],[],cache:cache);
        var same = ledger.Compute([hit,later],[Mark(panel)],[],cache:cache);
        check(cache.Diagnostics.ReusedHits>0 && Near(new ContributionSources(same.Hits,false).Total(Mimino,13).Items.Support.Total,1),
            "Equal equipment evidence reuses a live hit with the same support split");
        var missing = ledger.Compute([hit,later],[window],[],cache:cache);
        check(Near(missing.Totals[Mimino],13) && new ContributionSources(missing.Hits,false).Total(Mimino,13).Items.Support.Total==0,
            "Changing only gear evidence invalidates the cached source without changing rDMG");
        var personal = Obj("""
            {"uid":"p","event_key":"self","source_character_key":"attacker","target_character_key":"attacker","target_actor_id":"1",
             "start_ts_ms":890,"end_ts_ms":1100,"zone_effects":[{"zone":"dmg_inc","element":"all","rate":0.2}]}
            """);
        ordinary = ledger.Compute([hit],[personal,marked],[]);
        var evidence = new ResourceEvidence(ordinary,new ContributionSources(ordinary.Hits,false),[],[]);
        foreach (var view in AttributionView.Alternatives)
        {
            var projection = evidence.Calculate(new() { Views=view });
            var source = projection.Sources.Total(Mimino,projection.Totals[Mimino]);
            check(Near(source.Items.Support.Weapon,source.Support*.006/.13) &&
                Near(source.Items.Support.Equipment,source.Support*.004/.13) && source.Support>0 &&
                Near(projection.Totals.Values.Sum(),113), $"Partial item credit follows its donor after reallocation for {view}");
        }

        var self = Obj("""
            {"uid":"s","event_key":"buff_chr_0007_ikut_atk_buff_talent","source_character_key":"chr_0007_ikut",
             "target_character_key":"chr_0007_ikut","source_actor_id":"1","target_actor_id":"1",
             "start_ts_ms":900,"end_ts_ms":1100,"bb_values":{"pulse_up":0.15},
             "zone_effects":[{"zone":"dmg_inc","element":"pulse","rate":0.15}]}
            """);
        var annotated = AbilitySources.WithSources([self],[new(Arclight,"1",820,1,300,130,false)],baseline);
        var attack = hit with { Evidence=Set(hit.Evidence,("damage_element",new EvidenceText("pulse")),
            ("damage_school",new EvidenceText("spell")),("character_key",new EvidenceText(Arclight)),("hit_value",new EvidenceReal(115))) };
        var result = ledger.Compute([attack],annotated,[]);
        var sources = new ContributionSources(result.Hits,false);
        var before = sources.Total(Arclight,115);
        var projected = new ResourceEvidence(result,sources,[],[]).Calculate(new() { Views=AttributionViews.Self });
        var other = projected.Sources.Total(Arclight,115);
        check(Near(before.Items.Direct.Equipment,2) && Near(other.Items.Support.Equipment,2) &&
            Near(other.Support,15) && Near(other.Items.Direct.Total,0),
            "A personal stat-powered team effect follows self-credit selection without duplicating its item amount");
    }
}
