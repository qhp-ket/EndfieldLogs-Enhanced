using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Effects;

// 明日之星 · only the team effect, never the trigger or the holder's passive.
// The bundled root table predates this weapon. Use the recorded rate, not a rank estimate.
internal static class MorningStar
{
    internal const string Key = "buff_wpn_pistol_0013_up";
    internal static readonly EvidenceObject Approval = (EvidenceObject)EvidenceJson.Parse("""
        {"guard":{"weapon_id":"wpn_pistol_0013","target_kind":"character"},
         "effects":[{"zone":"dmg_inc","element":"all","bb_key":"dmg_up"}],
         "ignored_bb_keys":["duration","max_stack"],"stack_limit":1,"_rdps_whitelist_keys":["buff_wpn_pistol_0013_up"]}
        """);

    internal static readonly EvidenceObject Projection = new(new Dictionary<string, EvidenceValue>
    {
        ["damageModifier"] = new EvidenceArray([]),
        ["attributeModifier"] = new EvidenceObject(new Dictionary<string, EvidenceValue>
        {
            ["isConvertedAttribute"] = new EvidenceBoolean(false),
            ["attributeModifiers"] = new EvidenceArray(new[] { "Physical", "Fire", "Pulse", "Cryst", "Natural" }
                .Select(element => EvidenceJson.Parse($$"""
                    {"attributeType":"{{element}}DamageIncrease","formulaItem":"BaseAddition",
                     "modifyAttributeType":"Specific","param":{"useBlackboardKey":true,"blackboardKey":"dmg_up"} }
                    """)).ToArray())
        })
    });
}
