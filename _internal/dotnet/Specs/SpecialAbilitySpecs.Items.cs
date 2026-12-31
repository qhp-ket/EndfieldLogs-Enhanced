using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;

internal static partial class SpecialAbilitySpecs
{
    private static void TimedBonuses(Action<bool,string> check, AbilityContribution spear)
    {
        var hit = Obj("""
            {"source_actor_id":"12","character_key":"chr_0015_lifeng","ts_ms":450,"line_no":13,
             "attacker_stats_snapshot_ts_ms":310,"attacker_stats_snapshot_line_no":9}
            """);
        var first = Obj("""
            {"source_character_key":"chr_0015_lifeng","source_actor_id":"12","target_actor_id":"12",
             "ts_ms":300,"line_no":3,"event_key":"buff_wpn_lance_0012_attribute","raw_duration_ms":15000,
             "bb_values":{"all_attr_up":0.08}}
            """);
        var second = Set(first, ("event_key",new EvidenceText("buff_wpn_lance_0012_attribute2")),
            ("bb_values",Obj("""{"all_attr_up2":0.08}""")));
        var effects = new[] { first, Set(first), second };
        var actors = new HashSet<string>{"chr_0015_lifeng"};
        var rate = TimedWeaponAbility.Rate(hit, effects);
        check(AbilityTalents.Select(actors,effects,false).Length==0 && Near(rate.Total,.16) &&
            spear.Points(41,40,39,116,100).Total==0 &&
            Near(spear.Points(41,40,39,116,100,temporary:rate).Weapon,16) &&
            spear.Points(41,40,39,115,100,temporary:rate).Total==0,
            "Two independently confirmed all-stat procs stack, duplicate observations do not, and a stale value is rejected");
        var terms = spear.Points(41,40,39,116,100,temporary:rate).Terms.ToDictionary(x=>x.Key.Effect,x=>x.Value);
        check(terms.Count==2 && Near(terms["break_all"],8) && Near(terms["fragile_all"],8),
            "The two effects of the same third affix keep separate names and point shares");
        var ended = Set(second,("end_ts_ms",new EvidenceInteger(450)),("end_line_no",new EvidenceInteger(12)));
        check(Near(TimedWeaponAbility.Rate(hit,[first,ended]).Total,.08) &&
            TimedWeaponAbility.Rate(Set(hit,("ts_ms",new EvidenceInteger(15300))),effects)==default &&
            TimedWeaponAbility.Rate(Set(hit,("source_actor_id",new EvidenceText("13"))),effects)==default &&
            TimedWeaponAbility.Rate(Set(hit,("attacker_stats_snapshot_ts_ms",new EvidenceInteger(290))),effects)==default,
            "Timed percentages require a matching owner, a panel after the trigger and an active status at damage time");
    }

    private static void AbilityBonuses(Action<bool,string> check)
    {
        var deriver = new StaticMultiplierDeriver(new Dictionary<string,EvidenceObject>(),
            new Dictionary<string,EvidenceObject>
            {
                ["wpn_sword_0019"]=Obj("""{"weapon_skill_ids":["wpn_attr_agi_mid","sk_wpn_sword_0019"]}"""),
                ["wpn_funnel_0012"]=Obj("""{"weapon_skill_ids":["wpn_attr_will_mid","sk_wpn_funnel_0012"]}"""),
                ["wpn_lance_0012"]=Obj("""{"weapon_skill_ids":["wpn_attr_agi_high","sk_wpn_lance_0012"]}""")
            },new Dictionary<string,string>(),Obj("{}"));
        var row = Obj("""
            {"weapon_template":"wpn_sword_0019",
             "weapon_source_skills":[{"skill_id":"wpn_attr_agi_mid","bb":{"agi":16}},
               {"skill_id":"sk_wpn_sword_0019","bb":{"second_attr_up":0.08}}],
             "equipment_baseline_attributes":[
               {"attr_type":41,"source_type":"equip_baseline","evidence_kind":"official_EquipTable_attribute_zero_or_exact",
                "source_table_sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","value":216},
               {"attr_type":0,"modify_attribute_type":2,"modifier_type":6,"source_type":"equip_baseline",
                "evidence_kind":"official_EquipTable_attribute_zero_or_exact",
                "source_table_sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","value":0.2070178350109774}]}
            """);
        var gear = AbilityContribution.From(row,deriver);
        var raw = gear.Points(41,40,41,408.078,86.0722);
        var whole = gear.Points(41,40,41,408.078,86.0722,whole:true);
        check(Near(raw.Weapon,91.0058*.08/.2870178350109774) && Near(raw.Total,307.0058) &&
            Near(whole.Total,307) && Near(whole.Weapon,91*.08/.2870178350109774) &&
            Near(gear.Points(40,40,41,265.366,101.366).Weapon,16),
            "A sword's flat Agi and secondary percentage combine with armor, sharing one rounded stat increase");
        var support = AbilityEffects.Fraction(AbilityEffects.Arclight,408.078,raw,.0008*1.3*408.078,5);
        check(Near(support.Weapon,raw.Weapon/408.078) && Near(support.Equipment,raw.Equipment/408.078),
            "The same observed Intellect points feed the passive without attack rounding or a second conversion");
        var mainOnly = AbilityContribution.From(Obj("""
            {"weapon_template":"wpn_funnel_0012",
             "weapon_source_skills":[{"skill_id":"sk_wpn_funnel_0012","bb":{"all_attr_up":0.1}}]}
            """),deriver);
        check(Near(mainOnly.Points(42,42,41,110,100).Weapon,10) && mainOnly.Points(41,42,41,110,100).Total==0,
            "The all_attr_up field selects Main only, as specified by its card modifier");
        var conflict = AbilityContribution.From(Obj("""
            {"weapon_template":"wpn_sword_0019","weapon_source_skills":[
              {"skill_id":"sk_wpn_sword_0019","bb":{"second_attr_up":0.1}},
              {"skill_id":"sk_wpn_sword_0019","bb":{"second_attr_up":0.2}}]}
            """),deriver);
        check(conflict.Points(41,40,41,110,100).Total==0, "Conflicting weapon levels cannot supply a percentage");
        var spear = AbilityContribution.From(Obj("""
            {"weapon_template":"wpn_lance_0012","weapon_source_skills":[
              {"skill_id":"sk_wpn_lance_0012","bb":{"all_attr_up":0.08,"all_attr_up2":0.08}}]}
            """),deriver,itemDetails:true);
        TimedBonuses(check, spear);
        var set = Obj("""
            {"active":true,"required_piece_count":3,"piece_count":3,"suit_id":"suit_wisd01","value":{"wisd_up":50}}
            """);
        double Suit(params EvidenceObject[] effects) =>
            AbilityContribution.From(Set(Obj("{}"),("suit_effects",new EvidenceArray(effects))),deriver)
                .Points(41,40,39,150,100).Suit;
        check(Suit(set)==50 && Suit(Set(set,("active",new EvidenceBoolean(false))))==0 &&
            Suit(Set(set,("piece_count",new EvidenceInteger(2))))==0 && Suit(set,set)==0,
            "Only a single active three-piece bonus can contribute its 50 points to a non-main talent");
    }
}
