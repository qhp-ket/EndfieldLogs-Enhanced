using System.Globalization;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;

namespace EndfieldLogs.Runtime.Tracing;

internal static partial class CaptureReplay
{
    // Earlier recorders cleared the instance-to-skill lookup on reconnect.
    // A previous cast by this exact actor and instance can be older than the
    // replay window. Keep only character bindings, never complete cast rows.
    private sealed class CastBindings
    {
        private sealed record Binding(string Session, string Actor, string Character, EvidenceText Skill);
        private readonly Dictionary<string, Binding> known = new(StringComparer.Ordinal);

        private static bool Valid(string text) => ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture,
            out var id) && id is not (0 or uint.MaxValue);

        internal Frame Observe(Frame row, bool joined)
        {
            var data = row.Data;
            if (row.Session is not { Length: > 0 } session ||
                data.Get("skill_inst_id") is not EvidenceText instance || !Valid(instance.Value)) return row;
            var id = instance.Value;
            if (data.Get("owner_id") is not EvidenceText actor || !Valid(actor.Value) ||
                data.Get("owner") is not EvidenceText owner || !owner.Value.StartsWith("chr_", StringComparison.Ordinal))
            {
                if (data.Get("phase") is EvidenceText { Value: "start" }) known.Remove(id);
                return row;
            }
            if (data.Get("skill") is EvidenceText skill)
            {
                if (known.TryGetValue(id, out var old) && old.Session == session && old.Actor == actor.Value &&
                    old.Character == owner.Value && old.Skill == skill) return row;
                known.Remove(id);
                if (known.Count < Limit && skill.Value.StartsWith(owner.Value + "_", StringComparison.Ordinal) &&
                    ActorIdentity.CharacterKey(owner.Value) == owner.Value)
                    known[id] = new(session, actor.Value, owner.Value, skill);
                return row;
            }
            if (!known.TryGetValue(id, out var prior)) return row;
            if (!joined || prior.Session == session || prior.Actor != actor.Value || prior.Character != owner.Value ||
                data.Get("binding") is not EvidenceNull || data.Get("source_actor_id") is not EvidenceNull ||
                data.Get("skill_source") is not EvidenceNull)
            {
                known.Remove(id);
                return row;
            }
            return Named(row, prior.Skill, "prior_connection_cast");
        }

        // Some casts have never appeared earlier in the battle. The immediate
        // dynamic action names its skill template, instance and actual owner.
        // The same numeric ID in a Buff environment is unrelated.
        internal Frame WithAction(Frame row, Frame next)
        {
            if (next.Event?.Type != "blackboard_dynamic" || row.Event == null ||
                row.Session is not { Length: > 0 } session || next.Session != session ||
                row.Operation is not { } op || next.Operation != op + 1 ||
                row.Event.ClientTickMs is not > 0 || row.Event.ClientTickMs != next.Event.ClientTickMs ||
                row.Event.CapturedAtMs != next.Event.CapturedAtMs ||
                row.Data.Get("skill_inst_id") is not EvidenceText instance || !Valid(instance.Value) ||
                row.Data.Get("owner_id") is not EvidenceText actor || !Valid(actor.Value) ||
                row.Data.Get("owner") is not EvidenceText owner || ActorIdentity.CharacterKey(owner.Value) != owner.Value ||
                row.Data.Get("binding") is not EvidenceNull || row.Data.Get("source_actor_id") is not EvidenceNull ||
                row.Data.Get("skill_source") is not EvidenceNull ||
                next.Data.Get("observation") is not EvidenceObject action ||
                action.Get("template_type") is not EvidenceText { Value: "Skill" } ||
                action.Get("trigger_type") is not EvidenceInteger { Value.IsZero: true } ||
                !instance.Equals(action.Get("environment_inst_id")) || !actor.Equals(action.Get("owner_id")) ||
                !actor.Equals(next.Data.Get("owner_id")) || !actor.Equals(next.Event.Source.Get("owner_id")) ||
                next.Data.Get("skill") is not EvidenceText skill || !skill.Value.StartsWith(owner.Value + "_", StringComparison.Ordinal))
                return row;
            if (known.TryGetValue(instance.Value, out var old) && old.Skill != skill) known.Remove(instance.Value);
            return Named(row, skill, "adjacent_skill_action");
        }

        private static Frame Named(Frame row, EvidenceText name, string source)
        {
            var fields = row.Data.Fields.ToDictionary();
            fields["skill"] = name;
            fields["skill_resolution"] = new EvidenceText(source);
            var resolved = new EvidenceObject(fields);
            return new(resolved, row.Event! with { Data = resolved }, row.Line);
        }

        internal void Entity(Frame row)
        {
            if (row.Data.Get("entity_id") is not EvidenceText actor) return;
            var current = row.Event?.Type == "entity_die" ? null : row.Data.Get("template") as EvidenceText;
            foreach (var (id, binding) in known)
                if (binding.Actor == actor.Value && binding.Character != current?.Value)
                    known.Remove(id);
        }
    }
}
