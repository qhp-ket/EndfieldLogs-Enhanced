using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Reporting;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class Qingting
{
    internal const string Actor = "chr_0030_zhuangfy";
    internal const string Skill = Actor + "_normal_skill", UltSkill = Skill + "_ult";
    internal const string Combo = Actor + "_combo_skill", UltCombo = Combo + "_ult", Area = UltSkill + "_abilityrange";
    internal const string Conversion = "conduct_inputs", Upgrade = "conduct_upgrade";
    internal const string Spawn = Skill + "_gene_sword_projhit", Remove = "sword_removed", Generation = "sword_generation";
    internal const string Trigger = "buff_" + Skill + "_trigger_sword", Target = Trigger + "_tar";
    internal const string Strike = "buff_" + Actor + "_sword_triggerd", UltStrike = Strike + "_ult";
    internal const string Free = "buff_" + Actor + "_ult_skill_free", Extra = "buff_" + Actor + "_potential1_more_sword";
    private sealed record Sword(string Id, Origin Owner, bool Native, double Created);
    private readonly List<Sword> swords = [];
    private readonly Dictionary<string, (double Created, Origin? Source)> ranges = [];
    private bool ultimate;
    private readonly Dictionary<string, string> bindings = [];
    private readonly HashSet<string> seen = [];
    // Keep a reference to the victim's stock. An earlier consumer in the same
    // packet must leave no second copy for a sword or another skill.
    private readonly Dictionary<string, StatusConsumption> conducts = [];
    private (string Target, double Time)? target;
    private double cast = -1, increment, basis;
    private int rank, generated, native, expected;
    private Origin? consumed;
    private EvidenceObject? freeMarker, extraMarker;
    private bool free;
    internal int Count => swords.Count;

    internal void Register(string id, StatusConsumption status) => conducts[id] = status;

    private void Begin(EvidenceObject row, bool inUltimate)
    {
        var time = Number(row, "ts_ms");
        bool Valid(EvidenceObject? marker) => marker != null && Text(marker, "target_actor_id") == Text(row, "target_actor_id")
            && ReportSourcePreparation.DuringBuff(marker, row);
        free = inUltimate && Valid(freeMarker);
        var extra = Valid(extraMarker);
        freeMarker = extraMarker = null;
        swords.RemoveAll(x => time - x.Created > 46000);
        foreach (var entry in conducts)
            if (entry.Value.Conduction is not { } pulse || pulse.End < time) conducts.Remove(entry.Key);
        foreach (var id in ranges.Where(x => time - x.Value.Created > 5000).Select(x => x.Key).ToArray()) ranges.Remove(id);
        cast = time;
        ultimate = inUltimate;
        generated = rank = 0;
        expected = free ? 3 : 0;
        native = (free ? 3 : swords.Count < 3 ? 1 : 0) + (extra ? 1 : 0);
        consumed = null;
        increment = basis = 0;
        bindings.Clear();
    }

    internal void Observe(EvidenceObject row)
    {
        var key = Text(row,"event_key");
        var id = Text(row,"target_actor_id");
        var time = Number(row,"ts_ms");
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
            case Generation when !free && cast >= 0 && time - cast <= 5000:
                var action = Number(row,"action_id");
                if (action == 49)
                {
                    rank = Layers(Number(row,"value"));
                    var matches = conducts.Where(x => x.Value.Conduction is { } status && status.End == time && status.Rank == rank &&
                        (target?.Time != time || target.Value.Target == x.Key)).Take(2).ToArray();
                    consumed = matches.Length == 1 ? matches[0].Value.SpendConduction(time) : null;
                    expected = Math.Min(3, rank + 1);
                }
                if (action is 57 or 67) native = Math.Max(native, (swords.Count < 3 ? 1 : 0) + 1);
                if (action != 49) expected = Layers(Number(row,"value"));
                break;
            case Spawn when cast >= 0 && time - cast <= 5000:
                if (!seen.Add(id)) break;
                // No per-projectile flag distinguishes a bonus sword within the same generation.
                var own = generated < native || consumed == null;
                var owner = own ? new Origin([Actor]) : consumed!;
                if (++generated > 4 || expected > 0 && generated > expected) break;
                swords.Add(new(id,owner,own,time));
                if (swords.Count > 9)
                {
                    // Keep the newest batch. Prefer a native sword on tied spawn times.
                    var oldest = swords[0].Created;
                    var index = swords.FindIndex(s => s.Created == oldest && !s.Native);
                    swords.RemoveAt(index < 0 ? 0 : index);
                }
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
        return Origin.Mix(shares.Select(source => (source, 1d / shares.Length)).ToArray());
    }

    private double Fraction(double baseRate, double extraRate) =>
        consumed != null && baseRate > 0 && extraRate > 0 ? extraRate / (baseRate + extraRate) : 0;

    private Origin? Split(Sword? sword, double fraction)
    {
        // Each hit carries its actual value, including the final strike. Only the cross term is shared.
        if (sword is { Native: false })
            return Origin.Mix((sword.Owner, 1 - fraction / 2), (consumed, fraction / 2));
        return fraction > 0 ? Origin.Mix((consumed, fraction)) : null;
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        if (Text(hit,"character_key") != Actor || Text(hit,"skill_key") is not (Strike or UltStrike or Area)) return null;
        var time = Number(hit,"ts_ms");
        var uid = Text(hit,"event_inst_id");
        if (Text(hit,"skill_key") == Area)
        {
            if (Number(hit, "action_id") is not (17 or 19 or 28)) return null;
            return ranges.TryGetValue(uid, out var range) && time - range.Created is >= 0 and <= 5000 ? range.Source : null;
        }
        var id = bindings.GetValueOrDefault(uid) ?? Text(hit,"event_owner_id");
        var sword = swords.Find(s => s.Id == id);
        if (cast < 0 || time - cast is < 0 or > 5000 || sword != null && time - sword.Created > 46000) return null;
        return Split(sword, Fraction(basis, increment));
    }
}
