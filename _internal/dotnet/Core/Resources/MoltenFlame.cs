using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class MoltenFlame(ResourceClock clock = default)
{
    internal const string Actor = "chr_0016_laevat", Skill = Actor + "_normal_skill", UltSkill = Skill + "_during_ult";
    internal const string Absorb = "buff_" + Actor + "_absorb_fire_inflict", Energy = "buff_" + Actor + "_energy",
        Passive = "buff_" + Actor + "_passive_teammate_cd",
        Full = "buff_" + Actor + "_has_max_energy", Spend = "buff_" + Actor + "_remove_energy",
        Reset = Spend + "_out_of_fight", Burn = "buff_common_fire_fire_burning_triggered",
        Burning = "buff_common_burning_status";
    private List<Origin> energy = [];
    // Several observations can refer to the same unspent stock.
    private HashSet<double> energyLines = [];
    private Queue<Origin> absorbed = [];
    private Queue<int> pendingLayers = [];
    private Dictionary<string, (double End, Origin Source, string Target, bool Child)> burns = [];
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
        for (int i = 0; i < layers.Owners.Length; i++)
        {
            var layer = Origin.Single(layers.Layer(i));
            if (pendingLayers.TryDequeue(out var slot)) energy[slot] = layer;
            else absorbed.Enqueue(layer);
        }
        return true;
    }

    // FinishBuffAdvanced may omit the target when it leaves fire layers in place.
    // First allow all explicit reductions from this tick to claim their grants.
    internal void Settle(double now, Dictionary<string, ResourceProvenance> targets, SiCombo si)
    {
        if (pendingLayers.Count == 0 || now == passive) return;
        ResourceProvenance? source = null;
        string id = "";
        foreach (var pair in targets)
        {
            if (!pair.Value.HasActiveFire(passive)) continue;
            if (source != null) { source = null; break; }
            (id, source) = pair;
        }
        if (source?.TakePartialFire(passive, pendingLayers.Count) is { } removed)
        {
            Released(passive, removed);
            si.Spent(id, passive, removed);
            if (source.SpellSnapshot is { End: > 0 } rest)
                si.Track(id, rest.End, rest.EndLine, rest.Layers);
        }
        pendingLayers.Clear();
    }

    private void ClearAbsorption()
    {
        absorbed.Clear();
        pendingLayers.Clear();
        defeat = null;
    }

    internal void Observe(EvidenceObject row, ResourceProvenance book)
    {
        var time = clock.Time(row);
        var key = Text(row,"event_key");
        if (key == Burning)
        {
            // The periodic hit carries the child's instance, not the forced burn's.
            if (burns.TryGetValue(Text(row, "parent_uid"), out var parent) && !parent.Child &&
                parent.Target == Text(row, "target_actor_id") && (parent.End == 0 || time <= parent.End))
                burns[Text(row, "uid")] = parent with { Child = true };
            return;
        }
        if (key is Skill or UltSkill)
        {
            Begin(key, Text(row, "skill_inst_id"));
            return;
        }
        if (Text(row,"source_character_key") != Actor) return;
        if (absorptionTime != time)
        {
            ClearAbsorption();
            absorptionTime = time;
        }
        switch (key)
        {
            case Reset:
                passive = -1;
                ClearAbsorption();
                energy.Clear();
                energyLines.Clear();
                Begin("", "");
                burns.Clear();
                break;
            case Passive:
                ClearAbsorption();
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
                        LayerHistory.Fill(energy, 4, defeat, defeat.Owners.Length);
                    else if (time == passive)
                    {
                        // A partial reduction may be reported after its energy grant.
                        if (!absorbed.TryDequeue(out var layer)) pendingLayers.Enqueue(energy.Count);
                        energy.Add(layer ?? new Origin([""]));
                    }
                    else
                    {
                        var total = Layers(Number(row.Get("bb_values") as EvidenceObject, "count"));
                        var count = Math.Clamp(total - energy.Count, 1, 4 - energy.Count);
                        LayerHistory.Fill(energy, 4, Origin.Single(new(Actor, Origin.SkillOf(row))), count);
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
                    var end = clock.End(row);
                    burns[uid] = (end, origin, Text(row, "target_actor_id"), false);
                    book.Status.Burning = (end, origin);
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
            marked = clock.End(row);
            Consume();
        }
        else
        {
            energy.Clear();
            energyLines.Clear();
            ClearAbsorption();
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
        ClearAbsorption();
        return empowered;
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        var time = clock.Time(hit);
        var key = Text(hit,"skill_key");
        var id = Text(hit, "event_inst_id");
        if (key is Burn or Burning && burns.TryGetValue(id, out var burn) && burn.Child == (key == Burning) &&
            burn.Target == Text(hit, "target_actor_id") && (burn.End == 0 || time <= burn.End))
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

    internal MoltenFlame Fork()
    {
        var copy = (MoltenFlame)MemberwiseClone();
        copy.energy = new(energy);
        copy.energyLines = new(energyLines);
        copy.absorbed = new(absorbed);
        copy.pendingLayers = new(pendingLayers);
        copy.burns = new(burns);
        return copy;
    }
}
