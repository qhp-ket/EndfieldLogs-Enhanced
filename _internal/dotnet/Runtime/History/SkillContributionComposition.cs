using EndfieldLogs.Core.Allocation;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Runtime.History;

public sealed record SkillContribution(string Owner, string Character, string Section, string Category,
    string Skill, string Code, int Count, double Total, double Maximum, double? Weight = null);

// This projection only groups settled amounts. It never replays buffs or re-splits an item baseline.
public static class SkillContributionComposition
{
    private sealed record Endpoint(string Category, string Name, string Code);
    private readonly record struct Cast(string Actor, string Key, string Group);
    private static IEnumerable<EvidenceObject> Rows(EvidenceValue value) =>
        value is EvidenceArray array ? array.Items.OfType<EvidenceObject>() : [];
    private static string Text(EvidenceObject row, string key) => (row.Get(key) as EvidenceText)?.Value ?? "";

    public static IReadOnlyList<SkillContribution> Build(EvidenceObject snapshot, ResourceFiles? resources = null,
        bool mergeCategories = false)
    {
        var catalog = resources == null ? null : new ItemEffectCatalog(resources);
        Dictionary<string, ItemContributionLabels> loadouts = [];
        var names = Rows(snapshot.Get("participants")).ToDictionary(p => Text(p, "character_key"),
            p => TimelineSkills.CharacterName(Text(p, "character_key"), Text(p, "character_name")));
        Dictionary<(string Owner, string Section, string Id, string Origin), Endpoint> labels = [];
        Dictionary<(string Owner, string Section, Endpoint Skill), Dictionary<Cast, double>> amounts = [];
        Dictionary<(string Owner, string Section, Endpoint Skill), double> weights = [];
        int index = 0;
        foreach (var hit in Rows(snapshot.Get("timeline_events")))
        {
            if (Text(hit, "event_type") != "damage") continue;
            index++;
            var actor = Text(hit, "source_character_key");
            var skill = Text(hit, "event_key");
            var group = Text(hit, "event_group_key");
            var cast = new Cast(actor, skill, group.Length > 0 ? group : "#" + index);
            foreach (var credit in Rows(hit.Get("rdps_contributions")))
            {
                string owner = Text(credit, "character_key");
                if (!names.ContainsKey(owner)) names[owner] = TimelineSkills.CharacterName(owner, Text(credit, "character_name"));
                if (credit.Get("rdmg_sources") is not EvidenceObject sources)
                {
                    Add("未细分", "", BattleEvidence.Number(credit.Get("value")) ?? 0);
                    continue;
                }
                Add("直伤区", skill, BattleEvidence.Number(sources.Get("attacker")) ?? 0);
                Split("拐力区", "support");
                Split("资源区", "resource");

                void Split(string section, string key)
                {
                    var total = BattleEvidence.Number(sources.Get(key)) ?? 0;
                    if (total <= 0) return;
                    var terms = credit.Get(key + "_terms") as EvidenceObject;
                    var covered = terms?.Fields.Values.Sum(v => Math.Max(0, BattleEvidence.Number(v) ?? 0)) ?? 0;
                    var tolerance = 1e-9 * Math.Max(1, total);
                    // Never let dictionary order decide who gets paid when evidence conflicts.
                    if (terms == null || covered <= 0 || covered > total + tolerance)
                    {
                        Add(section, "", total);
                        return;
                    }
                    var units = key == "resource" ? credit.Get("resource_weights") as EvidenceObject : null;
                    foreach (var (id, value) in terms.Fields)
                        Add(section, id, BattleEvidence.Number(value) ?? 0, units == null ? null : BattleEvidence.Number(units.Get(id)) ?? 0);
                    if (total - covered > tolerance) Add(section, "", total - covered);
                }

                void Add(string section, string id, double amount, double? units = null)
                {
                    if (amount <= 0) return;
                    var origin = section == "直伤区" || (section == "资源区" && id == skill) ? Text(hit, "source_skill_key") : "";
                    var cacheKey = (owner, section, id, origin);
                    if (!labels.TryGetValue(cacheKey, out var endpoint))
                    {
                        endpoint = id == "" ? new("其他", "未细分", "") : section switch
                        {
                            "拐力区" => Support(owner, id),
                            "资源区" => Resource(id, actor, origin),
                            _ => Direct(id, Text(hit, "event_name"), actor, origin)
                        };
                        if (mergeCategories) endpoint = new(endpoint.Category, "分类合计", "");
                        labels[cacheKey] = endpoint;
                    }
                    var key = (owner, section, endpoint);
                    if (!amounts.TryGetValue(key, out var casts)) amounts[key] = casts = [];
                    if (units is >= 0) weights[key] = weights.GetValueOrDefault(key) + units.Value;
                    casts[cast] = casts.GetValueOrDefault(cast) + amount;
                }
            }
        }
        return amounts.Select(pair =>
        {
            var (owner, section, endpoint) = pair.Key;
            return new SkillContribution(owner, names[owner], section, endpoint.Category, endpoint.Name,
                endpoint.Code, pair.Value.Count, pair.Value.Values.Sum(), pair.Value.Values.Max(),
                weights.TryGetValue(pair.Key, out var units) ? units : null);
        }).ToArray();

        Endpoint Support(string owner, string id)
        {
            var parts = id.Split('|', 4);
            if (parts.Length != 4) return new("其他", "未细分", id);
            var key = parts[0];
            var skill = parts[1];
            var zone = parts[2];
            if (ItemTerm.Parse(parts[3]) is { Component: not ItemComponent.None } term)
            {
                if (!loadouts.TryGetValue(owner, out var items)) loadouts[owner] = items = ItemContributionLabels.Find(snapshot, owner);
                return new("武器装备", items.Name(term, catalog), parts[3]);
            }
            var mechanism = key switch
            {
                "buff_chr_0016_laevat_ignore_fire_resist" => "无视灼热抗性",
                "buff_common_affixes_combo_trigger" => "连击增伤",
                "buff_common_poise_break_damage_taken_scale" => "失衡易伤",
                "buff_chr_0031_mifu_vulnerablephysic_comboskill" => "连携 · 物理脆弱",
                "chr_0037_minghe_specialfracture_thunderskill" when zone == "reaction" => "殷雷 · 猛击增伤",
                _ => SkillDisplayNames.Mechanism(key)
            };
            if (zone == "status_arts") return new("其他", "源石技艺 → " + (mechanism ?? "异常强化"), key + "|status_arts");
            var source = key.StartsWith("buff_chr_") ? key[5..] : skill.Length > 0 && mechanism == null ? skill : key;
            var label = TimelineSkills.Label(source, "", owner);
            var category = EffectCategory(key, label.Category, skill, owner);
            if (key == "buff_chr_0031_mifu_vulnerablephysic_comboskill") category = "连携";
            var effect = zone == "res" ? "抗性降低" : ItemEffectLabels.Describe(new(ItemComponent.None, zone), "");
            if (key.StartsWith("buff_common_affixes_") && mechanism == null)
                effect = key.Split('_').Last() switch
                {
                    "physical" => "物理" + effect, "pulse" => "电磁" + effect, "fire" => "灼热" + effect,
                    "natural" => "自然" + effect, "crystal" or "cryst" => "寒冷" + effect, _ => effect
                };
            var name = mechanism ?? (label.Name != source && label.Name != "未知技能" ? label.Name : category);
            if (name == "其他") name = effect;
            else if (mechanism == null && effect.Length > 0 && effect != name) name += " · " + effect;
            return new(category, name, (key.Length > 0 ? key : skill) + "|" + zone);
        }
    }

    private static string EffectCategory(string key, string fallback, string origin, string actor)
    {
        var category = SkillComposition.Category(key, fallback);
        if (category != "其他") return category;
        if (origin.Length > 0 && origin != key)
        {
            var source = SkillComposition.Category(origin, TimelineSkills.Label(origin, "", actor).Category);
            if (source != "其他") return source;
        }
        return category;
    }

    private static Endpoint Direct(string key, string fallback, string actor, string origin)
    {
        var label = TimelineSkills.Label(key, fallback, actor);
        return new(EffectCategory(key, label.Category, origin, actor), label.Name, key);
    }

    private static Endpoint Resource(string key, string actor, string origin)
    {
        var term = ResourceTerm.Read(key);
        key = term.Endpoint;
        if (term.SettlementSkill.Length > 0) origin = term.SettlementSkill;
        // Normal and ultimate variants consume the same resource for the same terminal effect.
        if (key == "chr_0016_laevat_normal_skill_during_ult") key = "chr_0016_laevat_normal_skill";
        var label = Direct(key, "", actor, origin);
        var name = key switch
        {
            "buff_physical_do_crushed" or "buff_physical_crushed" => "破防 → 猛击",
            "buff_physical_do_fracture" => "破防 → 碎甲",
            "chr_0037_minghe_specialfracture_thunderskill" => "导电 → 殷雷",
            "chr_0016_laevat_normal_skill" => "熔火 → 焚灭",
            "chr_0036_jsspsi_combo_skill_abilityrange" => "附着 → 成竹在胸",
            "buff_common_cryst_triggered_physical_break" => "冻结 → 碎冰",
            "chr_0028_wulfa_combo_3_skill" or "chr_0026_lastrite_combo_skill" or
                "chr_0017_yvonne_normal_skill_projhit" => "附着 → " + label.Name,
            "buff_chr_0026_lastrite_talent_1_vul" or "buff_common_affixes_vulnerable_crystal_default_child" => "寒冷附着 → 寒冷脆弱",
            "buff_common_affixes_vulnerable_physical" => "腐蚀 → 物理脆弱",
            "buff_common_affixes_vulnerable_spell" => "腐蚀 → 法术脆弱",
            "chr_0031_mifu_normalskill_3" => "破防 → 开天",
            "chr_0029_pograni_combo_skill" => "破防 → 盈月邀击",
            "buff_chr_0037_minghe_potential_3" => "导电 → 明河三潜",
            "buff_chr_0036_jsspsi_combo_potential2" => "附着 → 祀二潜",
            "buff_chr_0018_dapan_talent_0_dmg_up" => "破防 → 大潘天赋",
            _ when key.Contains("zhuangfy_sword_triggerd") => "导电 → " + label.Name,
            _ => label.Name
        };
        if (term.ProviderSkill.Length == 0) return label with { Name = name };
        var provider = Direct(term.ProviderSkill, "", "", "");
        return new(provider.Category, provider.Name + " · " + name, key);
    }
}
