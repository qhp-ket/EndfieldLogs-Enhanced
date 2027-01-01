using EndfieldLogs.Core.Events;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Keep only the events that cannot be reconstructed from buff and damage records.
internal sealed class ResourceSignals(IReadOnlyDictionary<string, string>? squad = null)
{
    private readonly AttachmentApplications applications = new();
    private readonly ResourceClockCapture clock = new();
    private readonly AppendBuffer<EvidenceObject> events = new();
    private readonly HashSet<string> swords = [];
    internal IReadOnlyList<EvidenceObject> Snapshot() => events.Snapshot();
    internal IReadOnlyList<ResourceStamp> Stamps() => clock.Snapshot();

    internal void ObserveText(ResourceStamp stamp) => clock.ObserveText(stamp);

    internal void Observe(int line, BattleEvent item, string? canonical = null)
    {
        var source = item.Operation;
        if (clock.Begin(source.Session)) swords.Clear();
        var prior = events.Count;
        ObserveSignal(line, item);
        clock.Observe(line, item, source, events.Count != prior, canonical);
    }

    private void ObserveSignal(int line, BattleEvent item)
    {
        var data = item.Data;
        if (item.Type == "buff_end" && Typhoeus.Removal(data) is { } removal)
        {
            events.Add(BuffEvidence.Object(("line_no", new EvidenceInteger(line)), ("event_key", new EvidenceText(removal)),
                ("target_actor_id",data.Get("buff_inst_id")), ("ts_ms", new EvidenceInteger(item.CapturedAtMs))));
            return;
        }
        if (item.Type == "buff_reduce")
        {
            events.Add(BuffEvidence.Object(("line_no", new EvidenceInteger(line)), ("ts_ms", new EvidenceInteger(item.CapturedAtMs)),
                ("target_actor_id", data.Get("target_id")), ("uid", data.Get("buff_inst_id")),
                ("attachment", data.Get("template")), ("remaining_layers", data.Get("remaining_layers")),
                ("reduce_layer", data.Get("reduce_layer"))));
            return;
        }
        if (item.Type == "buff_apply")
        {
            if (AttachmentApplications.NativeGrant(line, item, squad) is { } grant) events.Add(grant);
            if (Text(data, "template") == MoltenFlame.Burning && data.Get("origin") is EvidenceObject origin &&
                Text(origin, "environment_type") == "Buff" && Number(origin, "action_id") == 3 &&
                Text(origin, "environment_inst_id") is not ("" or "0" or "4294967295") &&
                Text(data, "buff_inst_id") is not ("" or "0" or "4294967295") &&
                Text(data, "target_id") is not ("" or "0"))
                events.Add(BuffEvidence.Object(("event_key", new EvidenceText(MoltenFlame.Burning)),
                    ("line_no", new EvidenceInteger(line)), ("ts_ms", new EvidenceInteger(item.CapturedAtMs)),
                    ("target_actor_id", data.Get("target_id")), ("uid", data.Get("buff_inst_id")),
                    ("parent_uid", origin.Get("environment_inst_id"))));
            return;
        }
        if (item.Type is "buff_start" or "buff_creation")
        {
            if (applications.MissingStart(line, item, squad) is { } grant) events.Add(grant);
            return;
        }
        var key = Text(data, "skill");
        var detail = data.Get("detail") as EvidenceObject;
        var id = SkillWire.IdentityToken((detail ?? data).Get("entity_id"));
        switch (item.Type)
        {
            case "blackboard_calculation" when key == SiCombo.Area && Number(data, "action_id") is 19 or 22 &&
                                                 Text(data, "key") == "combolayer_count":
                events.Add(BuffEvidence.Object(("event_key", new EvidenceText(SiCombo.AttackCalc)),
                    ("line_no",new EvidenceInteger(line)), ("ts_ms",new EvidenceInteger(item.CapturedAtMs)),
                    ("target_actor_id",data.Get("owner_id")), ("action_id",data.Get("action_id")),
                    ("value",data.Get("final_value"))));
                return;
            case "ability_spawn" when key == Thunder && Number(data, "action_id") == 4:
                if (id is "unknown" or "0") return;
                events.Add(BuffEvidence.Object(("event_key", new EvidenceText(ThunderBursts.Spawn)),
                    ("line_no",new EvidenceInteger(line)), ("ts_ms",new EvidenceInteger(item.CapturedAtMs)),
                    ("target_actor_id", data.Get("owner_id")), ("entity_id",new EvidenceText(id)),
                    ("uid",new EvidenceText(SkillWire.IdentityToken(data.Get("event_inst_id"))))));
                return;
            case "skill_cast" when key is Explosion or SiCombo.Area && Text(data, "phase") is "start" or "end":
                events.Add(BuffEvidence.Object(("event_key",new EvidenceText(key)), ("line_no",new EvidenceInteger(line)),
                    ("ts_ms",new EvidenceInteger(item.CapturedAtMs)),
                    ("target_actor_id",data.Get("owner_id")), ("phase",data.Get("phase")),
                    ("skill_inst_id",new EvidenceText(SkillWire.IdentityToken(data.Get("skill_inst_id"))))));
                return;
            case "skill_cast" when key is MoltenFlame.Skill or MoltenFlame.UltSkill or PogranichnikCombo.Cast && Text(data, "phase") == "start":
                events.Add(BuffEvidence.Object(("event_key", new EvidenceText(key)), ("line_no", new EvidenceInteger(line)),
                    ("ts_ms", new EvidenceInteger(item.CapturedAtMs)), ("target_actor_id", data.Get("owner_id")),
                    ("skill_inst_id", new EvidenceText(SkillWire.IdentityToken(data.Get("skill_inst_id"))))));
                return;
            case "skill_cast" when key is MifuKaitian.Chase or MifuKaitian.Skill && Text(data, "phase") is "start" or "end":
                events.Add(BuffEvidence.Object(("event_key", new EvidenceText(key)), ("line_no", new EvidenceInteger(line)),
                    ("target_actor_id", data.Get("owner_id")), ("phase", data.Get("phase")), ("skill_inst_id", data.Get("skill_inst_id"))));
                return;
            case "blackboard_dynamic" when key == MifuKaitian.CrushCount &&
                data.Get("action_id") is EvidenceInteger { Value.IsZero: true } or EvidenceReal { Value: 0 }:
                id = Text(data, "owner_id");
                if (id is "" or "0" or "unknown") return;
                break;
            case "blackboard_dynamic" when key == Minghe + "_normalskill_2" && Number(data, "action_id") == 44:
                key = ConductionSignals.MingheRank;
                id = SkillWire.IdentityToken(data.Get("buff_inst_id"));
                break;
            case "blackboard_dynamic" when key == Qingting.Combo && Number(data, "action_id") is 40 or 43 ||
                                           key == Qingting.UltCombo && Number(data, "action_id") is 42 or 45:
                key = Number(data, "action_id") is 40 or 42 ? Qingting.Conversion : Qingting.Upgrade;
                id = SkillWire.IdentityToken(data.Get("buff_inst_id"));
                if (id is "unknown" or "0") return;
                break;
            case "skill_cast" when Text(data, "phase") == "start" && Typhoeus.StartsVolley(key):
                key = Typhoeus.Volley;
                id = Text(data, "owner_id");
                break;
            case "blackboard_calculation" when key == Typhoeus.Shot && Number(data, "action_id") == 3 &&
                                              Text(data, "key") == "atk_scale_total" && Number(data,"value_a") > 0:
                id = SkillWire.IdentityToken(data.Get("buff_inst_id"));
                if (id is "unknown" or "0") return;
                key = Typhoeus.ShotRate;
                break;
            case "blackboard_calculation" when key == Qingting.Area && Text(data, "key") == "atk_scale_final" &&
                                              data.Get("action_id") is EvidenceInteger { Value.IsZero: true } or EvidenceReal { Value: 0 }:
                // One range instance owns all of the shuffled strikes, including the last one.
                var instance = SkillWire.IdentityToken(data.Get("buff_inst_id"));
                if (instance is "unknown" or "0") return;
                events.Add(BuffEvidence.Object(("event_key", new EvidenceText(key)), ("line_no", new EvidenceInteger(line)),
                    ("ts_ms", new EvidenceInteger(item.CapturedAtMs)), ("target_actor_id", new EvidenceText(instance)),
                    ("base", data.Get("value_a")), ("increment", data.Get("value_b"))));
                return;
            case "ability_spawn" when key == Qingting.Spawn && Number(data, "action_id") is 8 or 9 or 12 or 13:
                if (id is "unknown" or "0" || !swords.Add(id)) return;
                break;
            case "entity_die" when swords.Remove(id):
                key = Qingting.Remove;
                break;
            case "skill_cast" when Text(data, "phase") == "start" && key == Qingting.Area:
                id = SkillWire.IdentityToken(data.Get("skill_inst_id"));
                if (id is "unknown" or "0") return;
                break;
            case "skill_cast" when Text(data, "phase") == "start" && key is
                Qingting.Skill or Qingting.UltSkill or Typhoeus.Combo or Typhoeus.AirCombo
                or Typhoeus.Ult or Typhoeus.AirUlt or SiCombo.Cast:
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
            ("action_id", data.Get("action_id")), ("value", data.Get(key == Typhoeus.ShotRate ? "value_b" : "value"))));
    }
}
