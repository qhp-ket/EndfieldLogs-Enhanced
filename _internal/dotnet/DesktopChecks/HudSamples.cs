using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Tracing;
using EndfieldLogs.Runtime.Vision;

namespace EndfieldLogs.Desktop.Verification;

// Synthetic evidence, also used by the interaction and animation lifetime checks.
internal static class HudSamples
{
    private static readonly string[] Keys = ["chr_0016_laevat", "chr_0034_typhoea", "chr_0030_zhuangfy", "chr_0036_jsspsi"];
    internal static VisionMember[] Squad => Keys.Select((key, i) => new VisionMember(i, key, UltimateRules.Find(key)!.Name, Potential: 0)).ToArray();
    private static EvidenceObject Message(string type, string field, EvidenceObject[] rows, int sequence)
        => TraceData.Make(("type", type), ("stream_id", "hud-check"), ("sequence", sequence),
            ("schema_version", type == HudStreams.Combo ? 2 : 1),
            ("snapshot", type == HudStreams.Buffs
                ? TraceData.Make(("controlled", "chr_0005_chen"), (field, rows),
                    ("wolf_blood", new[] { TraceData.Make(("source", "洛茜"), ("maximum", 16),
                        ("count", sequence == 1 ? 12 : 0), ("remaining", sequence == 1 ? 0 : 18.3), ("duration", 20)) }))
                : TraceData.Make(("status", "识别中"), ("layout", "keyboard"), (field, rows))));

    internal static EvidenceObject Damage() => (EvidenceObject)EvidenceJson.Parse("""
        {"type":"analysis_summary","snapshot":{"battle":{"duration_ms":10000,"total_damage":240000,"total_dps":24000},
         "participants":[{"character_key":"chr_0031_mifu","character_name":"弭弗","total_damage":120000,"total_rd":90000,"rdmg_sources":{"attacker":62000,"support":18000,"resource":10000},"crit_rate":0.33,
            "energy":{"spent":200,"refunded":50,"recovered":30,"heavy_execution":78}},
           {"character_key":"chr_0029_pograni","character_name":"骏卫","total_damage":70000,"total_rd":85000,"rdmg_sources":{"attacker":28000,"support":57000,"resource":0},"crit_rate":0.16,
            "energy":{"spent":0,"refunded":0,"recovered":250}},
           {"character_key":"chr_0005_chen","character_name":"陈千语","total_damage":50000,"total_rd":65000,"rdmg_sources":{"attacker":25000,"support":10000,"resource":30000},"crit_rate":0.28,
            "energy":{"spent":100,"refunded":0,"recovered":100}}],
         "atb_events":[{"ts_ms_from_start":0,"value":200,"recovery_speed":8},{"ts_ms_from_start":3000,"line_no":8,"value":174,"recovery_speed":8},
            {"ts_ms_from_start":3000,"line_no":9,"value":209,"recovery_speed":8}],
         "energy_events":[{"ts_ms_from_start":1000,"kind":"spent","character_key":"chr_0031_mifu","amount":100},
            {"ts_ms_from_start":3000,"line_no":8,"kind":"refunded","character_key":"chr_0031_mifu","amount":50},
            {"ts_ms_from_start":3000,"line_no":9,"kind":"recovered","character_key":"chr_0029_pograni","amount":35},
            {"ts_ms_from_start":5000,"kind":"heavy_execution","character_key":"chr_0031_mifu","amount":50},
            {"ts_ms_from_start":6000,"kind":"spent","character_key":"chr_0005_chen","amount":100}]}}
        """);

    internal static EvidenceObject Example(string module, bool ready = true, int sequence = 1)
    {
        var squad = Squad;
        EvidenceObject Slot(int i, params (string Key, object? Value)[] fields) =>
            TraceData.Make([("slot", i), ("character_key", squad[i].CharacterKey), ("display_name", squad[i].DisplayName), .. fields]);
        EvidenceObject Gauge(int i, string element, string quality, int? max, double? amount, bool full = false, double? observed = null) =>
            Slot(i, ("element", element), ("quality", quality), ("maximum", max), ("progress", amount),
                ("ready", full), ("observed", observed),
                ("charge_efficiency", i switch { 0 => 1.0, 1 => 1.136, 2 => 2.034, _ => (double?)null }));
        EvidenceObject Resource(int i, string id, string label, int? max, double value, string quality = "observed", bool timer = false) =>
            Slot(i, ("id", id), ("name", label), ("maximum", max), ("value", value), ("quality", quality), ("timer", timer));
        EvidenceObject Buff(string name, string source, double seconds, int stack = 0, int layers = 0) => TraceData.Make(("name", name),
            ("target_key", stack == 0 ? "enemy" : "chr_0005_chen"),
            ("from_party", true), ("enemy_bonus", stack == 0 && layers == 0), ("enemy_attachment", layers > 0),
            ("target", stack == 0 ? "敌方" : "陈千语"), ("source", source), ("stack_group", stack),
            ("layer_count", layers), ("duration", stack == 0 && layers == 0 ? 15 : 20), ("remaining", seconds),
            ("code", layers > 0 ? "buff_common_energy_shard_attached_pulse" : "buff_test"));
        return module switch
        {
            "ultimate" => Message(HudStreams.Ultimate, "slots",
            [
                Gauge(0, "Fire", "estimated", 300, ready ? 1 : .12, ready),
                Gauge(1, "Natural", "observed", 200, .715, observed: 143),
                Gauge(2, "Pulse", "estimated", 240, .674),
                Gauge(3, "Cryst", "estimated", null, .48),
            ], sequence),
            "combo_skill" => Message(HudStreams.Combo, "slots",
            [
                Slot(0, ("status", ready ? "ready" : "cooldown"), ("progress", ready ? 1 : .12)),
                Slot(1, ("status", "cooldown"), ("estimated_remaining_ms", 2368), ("progress", .9)),
                Slot(2, ("status", "ready"), ("held", true), ("progress", 1)),
                Slot(3, ("status", "dead")),
            ], sequence),
            "special_resource" => Message(HudStreams.Resources, "rows",
            [
                Resource(0, "flame", "熔火", 4, ready ? 4 : 3),
                Resource(0, "lasting", "终结技持续", 15, 9.2, "estimated", true),
                Resource(1, "arrow", "猎矢", 4, 3), Resource(1, "sign", "启示", 8, 6, "held"),
                Resource(2, "sword", "青霆剑", 9, 5), Resource(3, "stacks", "伤害层数", null, 137),
                Resource(3, "skill", "战技记录", 20, 6.8, "estimated", true),
            ], sequence),
            "buff_duration" => Message(HudStreams.Buffs, "rows",
            [
                ready ? Buff("电磁附着", "明河", 5.8, layers: 4) : Buff("殷雷", "明河", 5.7),
                Buff("物理脆弱", "陈千语", ready ? 1.9 : 7.1),
                Buff("热熔切割器 · 攻击提升", "骏卫", 10.9, 1), Buff("热熔切割器 · 攻击提升", "骏卫", 8.2, 1),
                Buff("终结技伤害提升与抗性修正的长名称", "庄方宜", 12.1, 2),
            ], sequence),
            _ => throw new ArgumentException(module),
        };
    }
}
