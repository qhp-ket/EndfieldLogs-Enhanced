using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.History;

/// <summary>Follow context changes during the existing split pass, without retaining hits or replaying reports.</summary>
internal sealed class HistoryTraceContext
{
    private readonly Queue<(int Line, string? DungeonId, string[] Squad)> changes = new();
    private (string? DungeonId, string[] Squad) current = (null, []);
    private string? dungeon;
    private string[] squad = [];
    private readonly SortedDictionary<int, string> slots = new();
    private bool hasSquad;

    // The splitter returns battles in source order. Context can precede the selected byte range.
    public (string? DungeonId, string[] Squad) At(int firstHit)
    {
        while (changes.TryPeek(out var next) && next.Line <= firstHit)
        {
            current = (next.DungeonId, next.Squad);
            changes.Dequeue();
        }
        return current;
    }

    private void Stage(int line, string? id, bool leave = false)
    {
        id = id?.Trim();
        if (leave && (string.IsNullOrEmpty(id) || id == dungeon)) id = null;
        else if (leave || string.IsNullOrEmpty(id)) return;
        if (dungeon == id) return;
        dungeon = id;
        changes.Enqueue((line, dungeon, squad));
    }

    private void Team(int line, IEnumerable<string> members)
    {
        squad = members.Where(name => name.Length > 0).Take(4).ToArray();
        slots.Clear();
        hasSquad = squad.Length > 0;
        changes.Enqueue((line, dungeon, squad));
    }

    private void Slot(int line, string? index, string? template)
    {
        // A partial equipment update must not remove members from an explicit squad.
        if (hasSquad || string.IsNullOrEmpty(template) || !int.TryParse(index, out var slot) || slot is < 0 or > 4) return;
        slots[slot] = template;
        squad = slots.Values.Take(4).ToArray();
        changes.Enqueue((line, dungeon, squad));
    }

    public IEnumerable<TraceEvent> Observe(IEnumerable<TraceEvent> events)
    {
        var line = 0;
        foreach (var item in events)
        {
            switch (item.Type)
            {
                case "dungeon": case "contracts":
                    Stage(line, TraceData.Text(item.Data.Get("dungeon_id")));
                    break;
                case "official_timer": case "battle_timer":
                    if (item.Data.Get("phase") is EvidenceText { Value: "start" })
                        Stage(line, TraceData.Text(item.Data.Get("game_id")));
                    break;
                case "game_instance":
                    Stage(line, TraceData.Text(item.Data.Get("game_id")), item.Data.Get("action") is EvidenceText { Value: "leave" });
                    break;
                case "squad":
                    Team(line, TraceData.Rows(TraceModel.Data(item).Get("members")).Select(row => TraceData.Text(row.Get("template"))));
                    break;
                case "loadout_group":
                    slots.Clear();
                    break;
                case "loadout_slot":
                    var data = TraceModel.Data(item);
                    Slot(line, TraceData.Text(data.Get("slot"), "0"), TraceData.Text(data.Get("template")));
                    break;
            }
            yield return item;
            line++;
        }
    }

    public void Observe(string text, int line)
    {
        if (text.Contains(" DUNGEON_CONTEXT ") || text.Contains(" CONTRACT_TAGS "))
        {
            var fields = TraceFields.Extract(text);
            Stage(line, fields.GetValueOrDefault("dungeonId") ?? fields.GetValueOrDefault("dungeon_id"));
        }
        else if (text.Contains(" OFFICIAL_TIMER_START ") || text.Contains(" GAME_TIMER_START ") ||
                 text.Contains(" GAME_INST_ENTER ") || text.Contains(" GAME_INST_LEAVE"))
        {
            var fields = TraceFields.Extract(text);
            Stage(line, fields.GetValueOrDefault("gameId") ?? fields.GetValueOrDefault("game_id"), text.Contains(" GAME_INST_LEAVE"));
        }
        else if (text.Contains(" SQUAD "))
        {
            Dictionary<string, string> bindings = [];
            ActorIdentity.ObserveSquad(text, new HashSet<string>(), bindings);
            Team(line, bindings.Values);
        }
        else if (text.Contains(" LOADOUT reason=")) slots.Clear();
        else if (text.Contains(" LOADOUT slot="))
        {
            var fields = TraceFields.Extract(text);
            Slot(line, fields.GetValueOrDefault("slot"), fields.GetValueOrDefault("char"));
        }
    }
}
