using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class Qingting(ResourceClock clock = default)
{
    internal const string Actor = "chr_0030_zhuangfy";
    internal const string Skill = Actor + "_normal_skill", UltSkill = Skill + "_ult";
    internal const string Combo = Actor + "_combo_skill", UltCombo = Combo + "_ult", Area = UltSkill + "_abilityrange";
    internal const string Conversion = "conduct_inputs", Upgrade = "conduct_upgrade";
    internal const string Spawn = Skill + "_gene_sword_projhit", Remove = "sword_removed", Generation = "sword_generation";
    internal const string Trigger = "buff_" + Skill + "_trigger_sword", Target = Trigger + "_tar";
    internal const string Strike = "buff_" + Actor + "_sword_triggerd", UltStrike = Strike + "_ult";
    internal const string Free = "buff_" + Actor + "_ult_skill_free", Extra = "buff_" + Actor + "_potential1_more_sword";
    private sealed record Sword(string Id, Origin? Conduction, double ExtraFraction);
    private List<Sword> swords = [];
    private Dictionary<string, (double Created, Origin? Source)> ranges = [];
    private bool ultimate;
    private Dictionary<string, string> bindings = [];
    // Keep a reference to the victim's stock. An earlier consumer in the same
    // packet must leave no second copy for a sword or another skill.
    private Dictionary<string, StatusConsumption> conducts = [];
    private (string Target, double Time)? target;
    private double cast = -1, increment, basis;
    private int rank, generated, native, expected;
    private Origin? consumed;
    private EvidenceObject? freeMarker, extraMarker;
    private bool free, extra;
    internal int Count => swords.Count;

    internal void Register(string id, StatusConsumption status) => conducts[id] = status;

    private void Begin(EvidenceObject row, bool inUltimate)
    {
        var time = clock.Time(row);
        bool Valid(EvidenceObject? marker) => marker != null && Text(marker, "target_actor_id") == Text(row, "target_actor_id")
            && clock.During(marker, row);
        free = inUltimate && Valid(freeMarker);
        extra = Valid(extraMarker);
        freeMarker = extraMarker = null;
        foreach (var entry in conducts)
            if (entry.Value.Conduction is not { } pulse || pulse.End < time) conducts.Remove(entry.Key);
        foreach (var id in ranges.Where(x => time - x.Value.Created > 5000).Select(x => x.Key).ToArray()) ranges.Remove(id);
        cast = time;
        ultimate = inUltimate;
        generated = rank = 0;
        expected = free ? 3 : 0;
        native = free ? 3 : 0;
        consumed = null;
        increment = basis = 0;
        bindings.Clear();
    }

    internal void Observe(EvidenceObject row)
    {
        var key = Text(row,"event_key");
        var id = Text(row,"target_actor_id");
        var time = clock.Time(row);
        var bb = row.Get("bb_values") as EvidenceObject;
        switch (key)
        {
            case Skill or UltSkill:
                Begin(row, key == UltSkill);
                break;
            case Free: freeMarker = row; break;
            case Extra: extraMarker = row; break;
            case Target: target = (id,time); break;
            // The first ultimate cast generates native swords without consuming conduction.
            case Generation when !free && cast >= 0 && time - cast is >= 0 and <= 5000:
                var action = Number(row,"action_id");
                if (action == 49)
                {
                    // Action 63 checks the field population at generation, not cast start.
                    native = (swords.Count < 3 ? 1 : 0) + (extra ? 1 : 0);
                    rank = Layers(Number(row,"value"));
                    var matches = conducts.Where(x => x.Value.Conduction is { } status && status.End == time && status.Rank == rank &&
                        (target?.Time != time || target.Value.Target == x.Key)).Take(2).ToArray();
                    consumed = matches.Length == 1 ? matches[0].Value.SpendConduction(time) : null;
                    expected = Math.Min(3, rank + 1);
                }
                if (action is 57 or 67) native = Math.Max(native, (swords.Count < 3 ? 1 : 0) + 1);
                if (action != 49)
                    expected = Math.Min(action is 57 or 67 ? 4 : 3, Layers(Number(row,"value")));
                break;
            case Spawn when cast >= 0 && time - cast is >= 0 and <= 5000:
                if (swords.Any(s => s.Id == id)) break;
                if (++generated > 4 || expected > 0 && generated > expected) break;
                // The game removes the exact entity before spawning its replacement.
                // Only a missing removal can leave nine entries here (pick index 0).
                if (swords.Count == 9) swords.RemoveAt(0);
                // All projectiles in this cast are indistinguishable. Reserve the
                // no-conduction output, then spread the remaining gain over the cast.
                var fraction = consumed != null && expected > native ? (expected - native) / (double)expected : 0;
                swords.Add(new(id, consumed, fraction));
                break;
            case Remove:
                swords.RemoveAll(s => s.Id == id);
                break;
            case Trigger:
                increment = Number(bb,"atk_up_final");
                // The trigger's atk_scale has already had atk_up_final added by action 0.
                basis = Number(bb,"atk_scale") - increment;
                break;
            case Area when ultimate && time - cast is >= 0 and <= 5000:
                ranges[id] = (time, RangeOrigin(Number(row, "base"), Number(row, "increment")));
                break;
            case Strike or UltStrike:
                if (Text(row,"uid") is { Length: > 0 } uid)
                    bindings[uid] = id;
                break;
        }
    }

    // Ultimate action 3 shuffles active swords. The range has one instance ID and
    // no per-sword ID. Freeze the pool before damage, not after later spawns or removals.
    private Origin? RangeOrigin(double baseRate, double extraRate)
    {
        var fraction = Fraction(baseRate, extraRate);
        if (swords.Count == 0) return Split(null, fraction);
        var shares = swords.Select(sword => Split(sword, fraction)).ToArray();
        if (shares.All(source => source == null)) return null;
        return Origin.Mix(shares.Select(source => (source, 1d / shares.Length)).ToArray()) with
        {
            Spends = shares.SelectMany(source => source?.Spends ?? []).ToArray()
        };
    }

    private double Fraction(double baseRate, double extraRate) =>
        consumed != null && baseRate > 0 && extraRate > 0 ? extraRate / (baseRate + extraRate) : 0;

    private Origin? Split(Sword? sword, double fraction)
    {
        // Each hit carries its actual value, including the final strike. Only the cross term is shared.
        if (sword is { ExtraFraction: > 0 } && sword.Conduction != null)
        {
            var cross = sword.ExtraFraction * fraction;
            return Origin.Mix((sword.Conduction, sword.ExtraFraction - cross / 2), (consumed, fraction - cross / 2)) with
                { Spends = [sword.Conduction, fraction > 0 ? consumed : null] };
        }
        return fraction > 0 ? Origin.Mix((consumed, fraction)) with { Spends = [consumed] } : null;
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        if (Text(hit,"character_key") != Actor || Text(hit,"skill_key") is not (Strike or UltStrike or Area)) return null;
        var time = clock.Time(hit);
        var uid = Text(hit,"event_inst_id");
        if (Text(hit,"skill_key") == Area)
        {
            if (Number(hit, "action_id") is not (17 or 19 or 28)) return null;
            return ranges.TryGetValue(uid, out var range) && time - range.Created is >= 0 and <= 5000 ? range.Source : null;
        }
        var id = bindings.GetValueOrDefault(uid) ?? Text(hit,"event_owner_id");
        var sword = swords.Find(s => s.Id == id);
        if (cast < 0 || time - cast is < 0 or > 5000) return null;
        return Split(sword, Fraction(basis, increment));
    }

    internal Qingting Fork(IReadOnlyDictionary<string, ResourceProvenance> targets)
    {
        var copy = (Qingting)MemberwiseClone();
        copy.swords = new(swords);
        copy.ranges = new(ranges);
        copy.bindings = new(bindings);
        // Rebind to the checkpoint's stock, not the active target's next generation.
        copy.conducts = conducts.Keys.ToDictionary(key => key, key => targets[key].Status);
        return copy;
    }
}
