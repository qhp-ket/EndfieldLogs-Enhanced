using System.Numerics;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;

namespace EndfieldLogs.Runtime.Tracing;

internal static partial class CaptureReplay
{
    // Session startup empties the recorder's local labels and line counters.
    // Carry only identities demonstrated by identical hits on both connections.
    private sealed class Continuation
    {
        private readonly Dictionary<string, EvidenceText> labels = new(StringComparer.Ordinal);
        private readonly BigInteger hitOffset, buffOffset;

        internal Continuation(Queue<Frame> previous, List<Frame> replay)
        {
            var suffix = previous.SkipWhile(row => row.Operation != replay[0].Operation).ToArray();
            foreach (var row in suffix)
            {
                if (row.Event?.Type != "damage" || row.Data.Get("actors") is not EvidenceObject actors) continue;
                Bind(actors, "attacker_id", "attacker");
                Bind(actors, "target_id", "target");
            }
            hitOffset = Offset("hit_seq");
            buffOffset = Offset("buff_seq");

            BigInteger Offset(string key)
            {
                var old = suffix.Select(x => x.Data.Get(key)).OfType<EvidenceInteger>().LastOrDefault();
                var current = replay.Select(x => x.Data.Get(key)).OfType<EvidenceInteger>().LastOrDefault();
                return old != null && current != null && current.Value < old.Value ? old.Value - current.Value : 0;
            }
        }

        private void Bind(EvidenceObject row, string key, string field)
        {
            if (row.Get(key) is not EvidenceText id || row.Get(field) is not EvidenceText name) return;
            if (ActorIdentity.CharacterKey(name.Value) != null || ActorIdentity.EnemyKey(name.Value) != null)
                labels[id.Value] = name;
        }

        internal Frame Restore(Frame row)
        {
            var item = row.Event!;
            var data = row.Data;
            switch (item.Type)
            {
                case "entity_stats": case "actor_mapping": case "entity_die":
                    if (data.Get("entity_id") is EvidenceText id) labels.Remove(id.Value);
                    break;
                case "damage" when data.Get("actors") is EvidenceObject actors:
                    var resolved = Resolve(actors, "attacker_id", "attacker");
                    resolved = Resolve(resolved, "target_id", "target");
                    if (resolved != actors) data = With(data, "actors", resolved);
                    break;
                case "buff_apply": case "buff_start":
                    data = Resolve(data, "target_id", "owner");
                    data = Resolve(data, "source_actor_id", "source");
                    break;
                case "skill_cast":
                    data = Resolve(data, "owner_id", "owner");
                    break;
            }
            // These are local display ordinals. Packet operation numbers and
            // event sequence numbers always retain their recorded values.
            if (hitOffset > 0 && data.Get("hit_seq") is EvidenceInteger hit)
                data = With(data, "hit_seq", new EvidenceInteger(hit.Value + hitOffset));
            if (buffOffset > 0 && data.Get("buff_seq") is EvidenceInteger buff)
                data = With(data, "buff_seq", new EvidenceInteger(buff.Value + buffOffset));
            return ReferenceEquals(data, row.Data) ? row : new(data, item with { Data = data }, row.Line);
        }

        private EvidenceObject Resolve(EvidenceObject data, string key, string field)
        {
            if (data.Get(key) is not EvidenceText id || !labels.TryGetValue(id.Value, out var name)) return data;
            if (data.Get(field) is not EvidenceText actual || actual.Value == "id_" + id.Value || actual.Value == "?")
                return With(data, field, name);
            if (actual != name) labels.Remove(id.Value);
            return data;
        }

        private static EvidenceObject With(EvidenceObject row, string key, EvidenceValue value)
        {
            var fields = row.Fields.ToDictionary();
            fields[key] = value;
            return new(fields);
        }
    }
}
