using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class MoltenFlame
{
    internal const string Actor = "chr_0016_laevat", Skill = Actor + "_normal_skill", UltSkill = Skill + "_during_ult";
    internal const string Absorb = "buff_" + Actor + "_absorb_fire_inflict", Energy = "buff_" + Actor + "_energy",
        Passive = "buff_" + Actor + "_passive_teammate_cd",
        Full = "buff_" + Actor + "_has_max_energy", Spend = "buff_" + Actor + "_remove_energy",
        Reset = Spend + "_out_of_fight", Burn = "buff_common_fire_fire_burning_triggered";
    private readonly List<Origin> energy = [];
    // Overflow can displace the oldest source without ending the buff instance.
    private readonly HashSet<double> energyLines = [];
    private readonly Queue<Origin> absorbed = [];
    private readonly Dictionary<string, (double End, Origin Source)> burns = [];
    private double absorptionTime, passive = -1, marked = -1;
    private Origin? defeat;
    private string cast = "", instance = "";
    private Origin? empowered;
    private int reserved;
    private bool consumed;

    internal static bool Tracked(string key) => key is Absorb or Passive or Energy or Full or Spend or Reset;

    // Defeats have an explicit absorption marker. The teammate passive instead
    // removes the fire layers directly on each enemy before granting molten stacks.
    internal bool Released(double time, Origin layers)
    {
        if (time != passive) return false;
        QueueLayers(time, layers);
        return true;
    }

    private void QueueLayers(double time, Origin layers)
    {
        if (time != absorptionTime) absorbed.Clear();
        absorptionTime = time;
        foreach (var owner in layers.Owners) absorbed.Enqueue(new([owner]));
    }

    internal void Observe(EvidenceObject row, ResourceProvenance book)
    {
        var time = Number(row,"ts_ms");
        var key = Text(row,"event_key");
        if (key is Skill or UltSkill)
        {
            Begin(key, Text(row, "skill_inst_id"));
            return;
        }
        if (Text(row,"source_character_key") != Actor) return;
        if (absorptionTime != time)
        {
            absorbed.Clear();
            defeat = null;
        }
        switch (key)
        {
            case Reset:
                passive = -1;
                defeat = null;
                energy.Clear();
                energyLines.Clear();
                Begin("", "");
                burns.Clear();
                absorbed.Clear();
                break;
            case Passive:
                passive = time;
                break;
            case Absorb when book.Attached("fire",time) is { } fire:
                absorptionTime = time;
                defeat = fire;
                book.ClearSpell(time);
                break;
            case Energy:
                // The energy buff is infinite. Its unused duration field is not a timeout.
                // Defeat grants the absorbed batch. The teammate passive grants
                // one per action; the saved stack counter is not a fresh batch.
                if (row.Get("snapshot_update") is EvidenceBoolean { Value: true })
                {
                    // New evidence can carry the end of the same stock.
                    if (energy.Count > 0 && Number(row, "end_line_no") > 0)
                        energyLines.Add(Number(row, "line_no"));
                    break;
                }
                if (energy.Count < 4)
                {
                    energyLines.Add(Number(row, "line_no"));
                    if (defeat != null)
                        LayerHistory.Grant(energy, 4, defeat, defeat.Owners.Length);
                    else if (time == passive)
                        energy.Add(absorbed.TryDequeue(out var layer) ? layer : new Origin([""]));
                    else
                    {
                        var total = Layers(Number(row.Get("bb_values") as EvidenceObject, "count"));
                        var count = Math.Clamp(total - energy.Count, 1, 4 - energy.Count);
                        LayerHistory.Grant(energy, 4, new Origin([Actor]), count);
                    }
                }
                defeat = null;
                break;
            // Actions 17 / 22 check four stacks at cast time. They are not the
            // removal (29 / 65): a hit in between can grant a stack at the cap.
            case Full:
                Mark(time);
                break;
            case Spend:
                if (energy.Count == 4 && (marked < 0 || consumed)) Mark(time);
                Consume();
                break;
            case Burn when marked >= 0 && time - marked is >= 0 and <= 5000 &&
                Text(row, "uid") is { Length: > 0 } uid:
                var source = Text(row, "source_skill_key");
                if (source.StartsWith(Actor + "_", StringComparison.Ordinal) &&
                    (source is not (Skill or UltSkill) || cast.Length != 0 && source != cast)) break;
                if (Consume() is { } origin)
                {
                    burns[uid] = (ObservedEnd(row), origin);
                    book.Status.Burning = burns[uid];
                }
                break;
        }
    }

    internal void End(EvidenceObject row)
    {
        // A real energy removal precedes the extra hit. A late end from an
        // already spent stack must never remove a new generation.
        var line = Number(row, "line_no");
        if (!energyLines.Contains(line)) return;
        if (!consumed && (marked >= 0 || cast.Length != 0))
        {
            marked = Number(row, "end_ts_ms");
            Consume();
        }
        else
        {
            energy.Clear();
            energyLines.Clear();
        }
    }

    private void Begin(string skill, string id)
    {
        cast = skill;
        instance = id;
        marked = -1;
        consumed = false;
        // Remember only which layers were already there. No transfer at cast start or cap.
        reserved = energy.Count;
        empowered = null;
    }

    private void Mark(double time)
    {
        // Older traces may have the buff without a cast event.
        if (cast.Length == 0 || consumed || marked >= 0) Begin("", "");
        marked = time;
    }

    // A single cast may hit multiple targets. Only its first confirmed spend clears the stock.
    private Origin? Consume()
    {
        if (consumed) return empowered;
        consumed = true;
        // An unobserved layer never increases a known provider's share.
        if (reserved > 0) empowered = Origin.Pool(energy.Take(reserved), 4);
        energy.Clear();
        energyLines.Clear();
        absorbed.Clear();
        defeat = null;
        return empowered;
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        var time = Number(hit,"ts_ms");
        var key = Text(hit,"skill_key");
        var id = Text(hit, "event_inst_id");
        if (key == Burn && burns.TryGetValue(id, out var burn) && (burn.End == 0 || time <= burn.End))
            return burn.Source;
        if ((key, Number(hit, "action_id")) is not ((Skill, 36) or (UltSkill, 72))) return null;
        if (cast.Length != 0 && cast != key) return null;
        // The exact extra action on a matched cast also proves consumption if
        // the short-lived full marker was missed. Time alone never proves it.
        if (instance is not ("" or "0" or "unknown") && id is not ("" or "0" or "unknown"))
        {
            if (id != instance) return null;
        }
        else if (marked < 0 || time - marked is < 0 or > 5000) return null;
        cast = key;
        if (id is not ("" or "0" or "unknown")) instance = id;
        return Consume();
    }
}
