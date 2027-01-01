using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Chase consumes guard on enemies. The unlock and the follow-up cast belong to Mifu,
// so every victim of one Kaitian uses the same snapshot, even after retargeting.
internal sealed class MifuKaitian(ResourceClock clock = default)
{
    internal const string Actor = "chr_0031_mifu";
    internal const string Chase = Actor + "_normalskill_2", Skill = Actor + "_normalskill_3";
    internal const string Unlock = "buff_" + Skill;
    internal const string CrushCount = "buff_physical_crushed";

    private Dictionary<string, Origin?> strongest = [];
    private Dictionary<string, (double Time, int Count, Origin? Source)> pending = [];
    private string owner = "", activeInstance = "";
    private bool chasing;
    private double? unlockEndLine;
    private int maximum;
    private Origin? active;

    private void Record(string target, int count, Origin? source)
    {
        if (count is not (3 or 4) || count < maximum) return;
        if (count > maximum) strongest.Clear();
        maximum = count;
        strongest[target] = source;
    }

    internal void Observe(string key, EvidenceObject row, ResourceProvenance book)
    {
        var target = Text(row, "target_actor_id");
        switch (key)
        {
            case Chase:
                chasing = Text(row, "phase") == "start";
                pending.Clear();
                if (!chasing) break;
                active = null;
                owner = target;
                unlockEndLine = null;
                maximum = 0;
                strongest.Clear();
                break;
            case Unlock when chasing && target == owner && Text(row, "source_character_key") == Actor:
                unlockEndLine = clock.Order(Number(row, "end_line_no"));
                break;
            case CrushCount when chasing:
                // Some victims have no do_crushed creation record. Require the actual
                // Mifu hit as well as a matching guard end before paying their providers.
                var time = clock.Time(row);
                var count = Layers(Number(row, "value"));
                if (count is 3 or 4) pending[target] = (time, count, book.ExpiringGuard(time, count));
                break;
            case Crush when chasing && Text(row, "source_character_key") == Actor:
                pending.Remove(target);
                Record(target, Layers(Number(row.Get("bb_values") as EvidenceObject, "count")),
                    book.Effect((int)Number(row, "line_no")));
                break;
            case Skill:
                // Skill instance IDs can be reused. Bind once at cast start, before the
                // unlock buff disappears, and close the binding on end or the next cast.
                active = null;
                chasing = false;
                pending.Clear();
                activeInstance = Text(row, "skill_inst_id");
                if (Text(row, "phase") == "start" && target == owner && owner is not ("" or "0")
                    && activeInstance is not ("" or "0") && strongest.Count > 0
                    && unlockEndLine is { } end && (end == 0 || clock.Order(Number(row, "line_no")) < end))
                {
                    // Unknown tied targets retain their share in the denominator.
                    active = Origin.Mix(strongest.Values.Select(source => (source, 1d / strongest.Count)).ToArray()) with { Units = maximum };
                }
                strongest.Clear();
                unlockEndLine = null;
                break;
        }
    }

    internal Origin? Direct(EvidenceObject hit)
    {
        var key = Text(hit, "skill_key");
        if (chasing && key == Crush && Number(hit, "action_id") == 3)
        {
            var target = Text(hit, "target_actor_id");
            if (pending.Remove(target, out var observed) && observed.Time == clock.Time(hit))
                Record(target, observed.Count, observed.Source);
        }
        return active != null && key == Skill && Number(hit, "action_id") == 55
            && Text(hit, "event_inst_id") == activeInstance ? active : null;
    }

    internal MifuKaitian Fork()
    {
        var copy = (MifuKaitian)MemberwiseClone();
        copy.strongest = new(strongest);
        copy.pending = new(pending);
        return copy;
    }
}
