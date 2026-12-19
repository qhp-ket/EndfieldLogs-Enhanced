using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class MoltenFlame
{
    internal const string Actor = "chr_0016_laevat", Skill = Actor + "_normal_skill";
    internal const string Absorb = "buff_" + Actor + "_absorb_fire_inflict", Energy = "buff_" + Actor + "_energy",
        Full = "buff_" + Actor + "_has_max_energy", Spend = "buff_" + Actor + "_remove_energy",
        Reset = Spend + "_out_of_fight", Burn = "buff_common_fire_fire_burning_triggered";
    private readonly List<Origin> energy = [];
    private readonly Queue<Origin> absorbed = [];
    private readonly Dictionary<string, (double End, Origin Source)> burns = [];
    private double absorptionTime, spent = -1, expiry;
    private Origin? empowered;

    internal static bool Tracked(string key) => key is Absorb or Energy or Full or Spend or Reset;

    internal void Observe(EvidenceObject row, ResourceProvenance book)
    {
        if (Text(row,"source_character_key") != Actor) return;
        var time = Number(row,"ts_ms");
        var key = Text(row,"event_key");
        if (absorptionTime != time) absorbed.Clear();
        switch (key)
        {
            case Reset:
                empowered = null;
                energy.Clear();
                absorbed.Clear();
                break;
            case Absorb when book.Attached("fire",time) is { } fire:
                absorptionTime = time;
                foreach (var owner in fire.Owners) absorbed.Enqueue(new([owner]));
                book.ClearSpell(time);
                break;
            case Energy:
                if (time > expiry) energy.Clear();
                expiry = time + 30000;
                var count = Math.Max(1, Layers(Number(row.Get("bb_values") as EvidenceObject, "count")));
                for (var i = 0; i < count && energy.Count < 4; i++)
                    energy.Add(absorbed.TryDequeue(out var layer) ? layer : new([Actor]));
                break;
            // Skill action 17 marks the empowered cast. Action 29 can remove the
            // energy directly without a separate remove_energy record.
            case Full:
            case Spend when energy.Count == 4:
                empowered = time > expiry ? null : Origin.Pool(energy,4);
                spent = time;
                energy.Clear();
                break;
            case Burn when empowered != null && time - spent <= 5000 && Text(row,"uid") is { Length: > 0 } uid:
                burns[uid] = (Number(row,"end_ts_ms"), empowered);
                break;
        }
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        var time = Number(hit,"ts_ms");
        var key = Text(hit,"skill_key");
        if (key == Burn && burns.TryGetValue(Text(hit,"event_inst_id"),out var burn) && (burn.End == 0 || time <= burn.End))
            return burn.Source;
        if (time - spent > 5000) return null;
        return (key, Number(hit,"action_id")) is (Skill,36) or (Skill + "_during_ult",72) ? empowered : null;
    }
}
