using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using EndfieldLogs.Runtime.History;

internal static class ItemContributionSpecs
{
    private static EvidenceObject Obj(string text) => (EvidenceObject)EvidenceJson.Parse(text);

    internal static void Run(Action<bool, string> check, ReportHitInput input)
    {
        var trigger = new ItemTerm(ItemComponent.WeaponTrigger, "dmg_inc:fire", "buff_wpn_pistol_0013_up");
        foreach (var data in new[] { "{}", """{"loadout":[{"character_key":"caster","weapon_template":"wpn_pistol_0013"}]}""" })
        {
            var labels = ItemContributionLabels.Find(Obj(data), "caster");
            check(labels.Name(trigger, null) == "明日之星 · 强攻·全般支援 · 全队物理和法术增伤" &&
                labels.Name(trigger with { Effect = "dmg_inc:cryst" }, null) == labels.Name(trigger, null),
                "Morning Star team bonus keeps a single label even without a loadout snapshot");
        }
        var snapshot = Obj("""
            {"loadout":[{"character_key":"caster","weapon_name":"热熔切割器","weapon_template":"wpn_sword_0012",
              "weapon_catalog_skilllist":[{"skillName":"意志提升·大"},{"skillName":"攻击提升·大"},{"skillName":"流转·高热解放"}],
              "suit_effects":[{"suit_name":"未激活","active":false},{"suit_name":"拓荒","active":true}]},
              {"character_key":"other","weapon_name":"四二式·肃阵","weapon_template":"wpn_funnel_0016"}],
             "participants":[{"character_key":"caster","total_rd":1000,
              "rdmg_sources":{"attacker":520,"support":380,"resource":100,
                "items":{"direct":{"weapon":110,"equipment":80,"suit":10,
                     "terms":{"1will":50,"2atk":20,"3atk":35,"4atk|buff_wpn_sword_0012_atk_up":5,
                         "5will":40,"5will_pct":22,"5ultimate":18,"7dmg_inc|buff_equipsuit_combosuit_01_adddamage":10}},
                  "support":{"weapon":120,"equipment":40,"suit":20,
                     "terms":{"4atk|buff_wpn_sword_0012_atk_up":120,"5arts_strength":40,
                         "7dmg_inc|buff_equipsuit_combosuit_01_adddamage":20}}}}}]}
            """);
        var copy = new EvidenceObject(new Dictionary<string, EvidenceValue>(snapshot.Fields)
            { ["self_combined_participants"] = snapshot.Get("participants") });
        var summary = HistorySummaryCache.Project(copy);
        check(!PythonSortedJson.Serialize(summary).Contains("\"terms\"", StringComparison.Ordinal) &&
            new ItemContributionDetails(summary).ForOperator(0).Sum(r => r.Total) == 380 &&
            new ItemContributionDetails(copy).ForOperator(0).Count == 9,
            "Compact history summaries keep totals and omit term dictionaries without changing any full report view");
        var details = new ItemContributionDetails(snapshot);
        var rows = details.ForOperator(0);
        check(rows.Count == 9 && rows.Select(r => r.Category).Distinct().SequenceEqual(
            new[] { ItemCategory.Weapon, ItemCategory.Equipment, ItemCategory.Suit }) &&
            rows.Sum(r => r.Direct) == 200 && rows.Sum(r => r.Support) == 180 &&
            rows[1].Name == "热熔切割器 · 意志提升·大" && rows[3].Name == "热熔切割器 · 攻击提升·大" &&
            rows[2].Name == "热熔切割器 · 流转·高热解放 · 常驻攻击力提升" && rows[2].Total == 35 &&
            rows[0] is { Name: "热熔切割器 · 流转·高热解放 · 全队攻击力提升", Direct: 5, Support: 120, Fraction: .125 } &&
            rows[^1] is { Name: "套装效果 · 拓荒 · 全队伤害提升", Direct: 10, Support: 20 } &&
            details.ForOperator(-1).Count == 0 && details.ForOperator(5).Count == 0,
            "Display one term per effect across both pools, using personal rDMG including resource as denominator");
        var participant = (EvidenceObject)((EvidenceArray)snapshot.Get("participants")).Items[0];
        var perHit = details.ForShare(new ContributionShare("caster", "骏卫", 1000, 100)
            { Sources = BattleEvidence.Sources(participant) });
        check(rows.SequenceEqual(perHit) && rows.GroupBy(r => r.Category).All(group =>
            group.SequenceEqual(group.OrderByDescending(r => r.Total))),
            "Within each category rank merged direct and support totals, across affixes, in both views");
        check(rows.Any(r => r.Name == "装备 · 意志提升") && rows.Any(r => r.Name == "装备 · 意志百分比提升") &&
            rows.Any(r => r.Name == "装备 · 终结技伤害提升") && rows.Any(r => r.Name == "装备 · 源石技艺强度提升"),
            "Equipment uses the increased stat and modifier, not the piece slot");
        var amount = 900d/7;
        var arts = default(ItemAmounts).Add(ItemGain.Weapon, amount, new(ItemComponent.WeaponTrigger,
            "vuln_taken", "buff_wpn_funnel_0016_will_dmg"));
        var share = new ContributionShare("other", "诀", Math.Round(amount,4), 100)
            { Sources = new(0, amount) { Items = new(default, arts) } };
        check(details.ForShare(share).Single() is { Fraction: 1, Name: "四二式·肃阵 · 迸发·陷坚挫锐 · 法术脆弱后法术易伤" },
            "A rounded timeline credit does not overstate a 100% item share or use the attacker's weapon");
        var old = new ContributionShare("caster", "骏卫", 80, 100)
            { Sources = new(80, 0) { Items = new(new(50, 20, 10), default) } };
        check(details.ForShare(old).All(r => r.Name.EndsWith("未细分", StringComparison.Ordinal)) &&
            details.ForShare(old).Sum(r => r.Total) == 80 && details.ForShare(old with { Sources = null }).Count == 0,
            "An old aggregate remains unresolved; the current loadout cannot manufacture terms");
        var first = ItemTerm.Static(ItemGain.Equipment, Obj("""{"attr_type":28,"item_id":"piece_1"}"""), "dmg_inc");
        var second = ItemTerm.Static(ItemGain.Equipment, Obj("""{"attr_type":28,"item_id":"piece_2"}"""), "dmg_inc");
        var merged = default(ItemAmounts).Add(ItemGain.Equipment, 12, first).Add(ItemGain.Equipment, 8, second);
        var restored = ItemAmounts.Read(EvidenceJson.Parse(PythonSortedJson.Serialize((merged + arts).Export())));
        check(restored.Terms.Count() == 2 && restored.Terms.Single(r => r.Key == first).Value == 20 &&
            restored.Terms.Single(r => r.Key.Component == ItemComponent.WeaponTrigger).Key.TriggerId == "buff_wpn_funnel_0016_will_dmg" &&
            (restored * .5).Terms.Single(r => r.Key == first).Value == 10 && merged.Terms.Single().Value == 20,
            "Two equal piece effects coalesce and survive serialization and independent projection without mutating the source");
        foreach (var (key, component) in new[] { ("buff_equipsuit_physuit_01", ItemComponent.SuitTrigger),
            ("sk_wpn_lance_0010", ItemComponent.WeaponTrigger) })
        {
            var hit = input with { Evidence = Obj("{\"skill_key\":\"" + key + "\"}") };
            var state = new HitAllocation(new(hit, []) { TrackResources = true, ItemDetails = true })
                { Attacker = "caster", HitValue = 120 };
            state.SelfByZone["dmg_inc"] = .2;
            GainPlan.AddStatic(state, Obj("""{"source_type":"equip","attr_index":3,"attr_type":50,"element":"physical"}"""), "dmg_inc", .2);
            GainPlan.Capture(state, LogMarginalAllocation.Allocate(state));
            var amounts = ItemAttribution.Read(((EvidenceObject)state.Hit.Get("_items")).Get("caster")).Direct;
            check(Math.Abs(amounts.Total - 120) < 1e-8 && Math.Abs(amounts.Equipment - 20) < 1e-8 &&
                Math.Abs(amounts.Terms.Single(r => r.Key.Component == component).Value - 100) < 1e-8,
                "An independent item hit credits only the residual base to its proc: " + key);
        }
    }
}
