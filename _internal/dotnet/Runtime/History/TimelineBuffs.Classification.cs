using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Runtime.History;

// Display order within a recipient. Never use these groups to allocate damage.
public enum TimelineBuffKind
{
    Combo, Damage, Attack, Amplification, ArtsStrength, Fragile, Vulnerability, Resistance,
    Physical, Heat, Electric, Cryo, Nature, Other
}

public static partial class TimelineBuffs
{
    private static readonly (string Alias, string Suffix, TimelineBuffKind Kind)[] endings =
    [
        ("连击增伤", "连击", TimelineBuffKind.Combo), ("连击", "连击", TimelineBuffKind.Combo),
        ("碎甲", "碎甲", TimelineBuffKind.Vulnerability), ("导电", "导电", TimelineBuffKind.Vulnerability),
        ("承伤易伤", "易伤", TimelineBuffKind.Vulnerability), ("受伤增加", "易伤", TimelineBuffKind.Vulnerability),
        ("受到伤害增加", "易伤", TimelineBuffKind.Vulnerability), ("易伤", "易伤", TimelineBuffKind.Vulnerability),
        ("脆弱", "脆弱", TimelineBuffKind.Fragile),
        ("伤害提升", "增伤", TimelineBuffKind.Damage), ("伤害增加", "增伤", TimelineBuffKind.Damage),
        ("增伤", "增伤", TimelineBuffKind.Damage),
        ("攻击力提升", "加攻", TimelineBuffKind.Attack), ("攻击提升", "加攻", TimelineBuffKind.Attack),
        ("攻击力增加", "加攻", TimelineBuffKind.Attack), ("加攻", "加攻", TimelineBuffKind.Attack),
        ("增幅", "增幅", TimelineBuffKind.Amplification),
        ("源石技艺强度提升", "源石技艺增加", TimelineBuffKind.ArtsStrength),
        ("源石技艺强度增加", "源石技艺增加", TimelineBuffKind.ArtsStrength),
        ("源石技艺强度", "源石技艺增加", TimelineBuffKind.ArtsStrength),
        ("源石技艺提升", "源石技艺增加", TimelineBuffKind.ArtsStrength),
        ("源石技艺增加", "源石技艺增加", TimelineBuffKind.ArtsStrength),
        ("技艺提升", "源石技艺增加", TimelineBuffKind.ArtsStrength),
        ("减抗", "减抗", TimelineBuffKind.Resistance)
    ];

    private static (TimelineBuffKind Kind, string Name) Classify(BuffEpisode episode, string label)
    {
        var id = episode.Key.Event;
        if (id == Combo) return (TimelineBuffKind.Combo, "连击");
        if (SkillDisplayNames.ResistanceIgnore(id) is { } passive) return (TimelineBuffKind.Resistance, passive.Name);
        // Anomalies keep their own names even when they also modify damage taken.
        var mechanism = label switch
        {
            "碎甲" or "导电" => TimelineBuffKind.Vulnerability,
            "腐蚀" => TimelineBuffKind.Resistance,
            "灼热附着" or "燃烧" => TimelineBuffKind.Heat,
            "电磁附着" => TimelineBuffKind.Electric,
            "寒冷附着" or "冻结" => TimelineBuffKind.Cryo,
            "自然附着" => TimelineBuffKind.Nature,
            "破防" => TimelineBuffKind.Physical,
            _ => TimelineBuffKind.Other
        };
        if (mechanism != TimelineBuffKind.Other) return (mechanism, label);

        // Older reports can lack effects. Prefer a known zone over an ambiguous label.
        var fallback = TimelineBuffKind.Other;
        foreach (var (alias, suffix, kind) in endings)
        {
            if (!label.EndsWith(alias, StringComparison.Ordinal)) continue;
            label = label[..^alias.Length] + suffix;
            fallback = kind;
            break;
        }
        var groups = episode.Evidence.SelectMany(row => Rows(row.Get("effects")))
            .GroupBy(row => Text(row, "zone") switch
            {
                "dmg_inc" or "prod_dmg_inc" => (TimelineBuffKind.Damage, "增伤"),
                "atk" => (TimelineBuffKind.Attack, "加攻"),
                "amp" => (TimelineBuffKind.Amplification, "增幅"),
                "arts_strength" => (TimelineBuffKind.ArtsStrength, "源石技艺增加"),
                "combo" => (TimelineBuffKind.Combo, "连击"),
                "fragile" => (TimelineBuffKind.Fragile, "脆弱"),
                "vuln_taken" or "prod_vuln_taken" => (TimelineBuffKind.Vulnerability, "易伤"),
                "res" => (TimelineBuffKind.Resistance, "减抗"),
                _ => (TimelineBuffKind.Other, "")
            })
            .Where(group => group.Key.Item1 != TimelineBuffKind.Other)
            .OrderBy(group => group.Key.Item1).ToArray();
        if (groups.Length == 0) return (fallback, label);

        string Name(IGrouping<(TimelineBuffKind Kind, string Suffix), EvidenceObject> group)
        {
            var (kind, suffix) = group.Key;
            var name = kind == fallback ? label : suffix;
            if (name != suffix || kind is not (TimelineBuffKind.Damage or TimelineBuffKind.Amplification
                or TimelineBuffKind.Fragile or TimelineBuffKind.Vulnerability or TimelineBuffKind.Resistance)) return name;
            var elements = group.Select(row => Text(row, "element")).Distinct().Take(2).ToArray();
            var element = elements is [var one] ? one switch
            {
                "physical" => "物理", "cryst" => "寒冷", "pulse" => "电磁", "fire" => "灼热",
                "natural" => "自然", "arts" or "spell" => "法术", "ether" => "源石", _ => ""
            } : "";
            return element + name;
        }
        return (groups[0].Key.Item1, string.Join(" / ", groups.Select(Name)));
    }
}
