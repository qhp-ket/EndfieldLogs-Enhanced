using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Tracing;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Keep only the events that cannot be reconstructed from buff and damage records.
internal sealed class ResourceSignals
{
    private readonly List<EvidenceObject> events = [];
    private readonly HashSet<string> swords = [];
    internal EvidenceObject[] Snapshot() => events.ToArray();

    internal void Observe(int line, TraceEvent item)
    {
        var data = item.Data;
        var key = Text(data, "skill");
        var detail = data.Get("detail") as EvidenceObject;
        var id = SkillWire.IdentityToken((detail ?? data).Get("entity_id"));
        switch (item.Type)
        {
            case "skill_cast" when key is MifuKaitian.Chase or MifuKaitian.Skill && Text(data, "phase") is "start" or "end":
                events.Add(BuffEvidence.Object(("event_key", new EvidenceText(key)), ("line_no", new EvidenceInteger(line)),
                    ("target_actor_id", data.Get("owner_id")), ("phase", data.Get("phase")), ("skill_inst_id", data.Get("skill_inst_id"))));
                return;
            case "blackboard_dynamic" when key == MifuKaitian.CrushCount &&
                data.Get("action_id") is EvidenceInteger { Value.IsZero: true } or EvidenceReal { Value: 0 }:
                id = Text(data, "owner_id");
                if (id is "" or "0" or "unknown") return;
                break;
            case "ability_spawn" when key == Qingting.Spawn && Number(data, "action_id") is 8 or 9 or 12 or 13:
                if (id is "unknown" or "0" || !swords.Add(id)) return;
                break;
            case "entity_die" when swords.Remove(id):
                key = Qingting.Remove;
                break;
            case "skill_cast" when Text(data, "phase") == "start" && key is
                Qingting.Skill or Qingting.UltSkill or Typhoeus.Combo or Typhoeus.AirCombo
                or Typhoeus.Ult or Typhoeus.AirUlt or "chr_0036_jsspsi_combo_skill":
                id = Text(data, "owner_id");
                break;
            case "blackboard_dynamic" when key is Qingting.Skill or Qingting.UltSkill &&
                Number(data, "action_id") is 49 or 50 or 53 or 57 or 64 or 67:
                id = Text(data, "owner_id");
                key = Qingting.Generation;
                break;
            default: return;
        }
        events.Add(BuffEvidence.Object(("event_key", new EvidenceText(key)), ("line_no", new EvidenceInteger(line)),
            ("ts_ms", new EvidenceInteger(item.CapturedAtMs)), ("target_actor_id", new EvidenceText(id)),
            ("action_id", data.Get("action_id")), ("value", data.Get("value"))));
    }
}
