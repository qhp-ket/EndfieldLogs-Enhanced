using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

internal sealed class Qingting
{
    internal const string Actor = "chr_0030_zhuangfy";
    internal const string Skill = Actor + "_normal_skill", UltSkill = Skill + "_ult";
    internal const string Spawn = Skill + "_gene_sword_projhit", Remove = "sword_removed", Generation = "sword_generation";
    internal const string Trigger = "buff_" + Skill + "_trigger_sword", Target = Trigger + "_tar";
    internal const string Strike = "buff_" + Actor + "_sword_triggerd", UltStrike = Strike + "_ult";
    internal const string Free = "buff_" + Actor + "_ult_skill_free", Extra = "buff_" + Actor + "_potential1_more_sword";
    private sealed record Sword(string Id, Origin Owner, bool Native, double Created);
    private readonly List<Sword> swords = [];
    private readonly Dictionary<string, string> bindings = [];
    private readonly HashSet<string> seen = [];
    private readonly List<(string Target, double End, int Rank, Origin Source)> conducts = [];
    private (string Target, double Time)? target;
    private double cast = -1, increment, basis;
    private int rank, generated, native, expected;
    private Origin? consumed;
    private bool free, extra;
    internal int Count => swords.Count;

    internal void Register(string id, (double End, int Rank, Origin Source) status)
    {
        conducts.RemoveAll(x => x.Target == id);
        conducts.Add((id, status.End, status.Rank, status.Source));
    }

    private void Begin(double time)
    {
        swords.RemoveAll(x => time - x.Created > 46000);
        conducts.RemoveAll(x => x.End < time);
        cast = time;
        generated = rank = 0;
        expected = free ? 3 : 0;
        native = (free ? 3 : swords.Count < 3 ? 1 : 0) + (extra ? 1 : 0);
        free = extra = false;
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
                Begin(time);
                break;
            case Free: free = true; break;
            case Extra: extra = true; break;
            case Target: target = (id,time); break;
            case Generation when cast >= 0 && time - cast <= 5000:
                var action = Number(row,"action_id");
                if (action == 49)
                {
                    rank = Layers(Number(row,"value"));
                    var matches = conducts.Where(x => x.End == time && x.Rank == rank &&
                        (target?.Time != time || target.Value.Target == x.Target)).ToArray();
                    consumed = matches.Length == 1 ? matches[0].Source : null;
                    if (matches.Length == 1) conducts.Remove(matches[0]);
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
                basis = Number(bb,"atk_scale");
                break;
            case Strike or UltStrike:
                if (Text(row,"uid") is { Length: > 0 } uid)
                    bindings[uid] = id;
                break;
        }
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        if (Text(hit,"character_key") != Actor || Text(hit,"skill_key") is not
            (Strike or UltStrike or UltSkill + "_abilityrange")) return null;
        var id = bindings.GetValueOrDefault(Text(hit,"event_inst_id")) ?? Text(hit,"event_owner_id");
        var sword = swords.Find(s => s.Id == id);
        var time = Number(hit,"ts_ms");
        if (cast < 0 || time - cast > 5000 || sword != null && time - sword.Created > 46000) return null;
        var fraction = consumed != null && increment > 0 && basis > 0 ? increment / (basis + increment) : 0;
        if (consumed != null && Text(hit,"skill_key") == UltSkill + "_abilityrange")
        {
            var calc = hit.Get("calc_bb_values") as EvidenceObject;
            var total = Number(calc?.Get("0") as EvidenceObject,"atk_scale_final");
            var extraRate = Number(calc?.Get("79") as EvidenceObject,"atk_up_final");
            if (extraRate > 0 && total > extraRate) fraction = extraRate / total;
        }
        // Each hit carries its actual value, including the final strike. Only the cross term is shared.
        if (sword is { Native: false })
            return Origin.Mix((sword.Owner, 1 - fraction / 2), (consumed, fraction / 2));
        return fraction > 0 ? Origin.Mix((consumed, fraction)) : null;
    }
}
