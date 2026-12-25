namespace EndfieldLogs.Runtime.Endaxis;

/// <summary>工程输入按绝对帧触发，动作进度按各自的时钟推进。演出期间施放者保持正常速度。</summary>
internal sealed class AxisClock
{
    private AxisCast? presentation;
    private int until;
    private readonly Dictionary<AxisActor, AxisCast> active = [];
    private readonly PriorityQueue<(AxisCast Cast, AxisImpact Hit), (int Frame, int Order)> detached = new();
    private int order;

    private void Finish(AxisCast cast, int frame)
    {
        cast.End = frame;
        // 已飞出的投射物与已生成的持续范围脱离动作，后续释放不能改变其归属。
        foreach (var hit in cast.Skill.Hits.Skip(cast.Index))
        {
            if (!hit.Projectile) continue;
            bool ongoing = !cast.Interrupted || cast.Index > 0 && cast.Key is "chr_0014_aurora_ultimate_skill"
                or "chr_0034_typhoea_combo_skill" or "chr_0034_typhoea_combo_skillfloating"
                or "chr_0017_yvonne_combo_skill" or "chr_0038_purrche_ultimate_skill";
            var remaining = (int)Math.Ceiling(hit.Frame - cast.Progress);
            if (!ongoing && remaining > 3) continue;
            detached.Enqueue((cast, hit), (frame + Math.Max(0, remaining - (cast.Interrupted ? 1 : 0)), ++order));
        }
    }

    internal double Speed(int frame, AxisActor? actor = null) =>
        presentation == null || frame > until || presentation.Actor == actor ? 1 :
        presentation.Skill.Action == "ultimate" ? 0 : .01;

    internal void Begin(AxisCast cast)
    {
        if (active.TryGetValue(cast.Actor, out var previous))
        {
            previous.Interrupted = true;
            Finish(previous, cast.Frame);
            if (presentation == previous) presentation = null;
        }
        active[cast.Actor] = cast;
        if (cast.Skill.Stop <= 0) return;
        presentation = cast;
        until = cast.Frame + cast.Skill.Stop;
    }

    internal IEnumerable<(AxisCast Cast, AxisImpact Hit)> Advance(int frame)
    {
        foreach (var (actor, cast) in active)
        {
            if (cast.Frame < frame) cast.Progress += Speed(frame, actor);
            // 单目标近身冲刺触发 JumpToAction，落到冲刺结束帧。
            if (cast.Key == "chr_0037_minghe_ultimate_skill" && cast.Progress >= 67 && cast.Progress < 96)
                cast.Progress = 96;
            while (cast.Index < cast.Skill.Hits.Length && cast.Skill.Hits[cast.Index].Frame <= cast.Progress + 1e-8)
                yield return (cast, cast.Skill.Hits[cast.Index++]);
            if (cast.Progress >= cast.Skill.Duration)
            {
                Finish(cast, frame);
                active.Remove(actor);
            }
        }
        while (detached.TryPeek(out var item, out var priority) && priority.Frame <= frame)
        {
            detached.Dequeue();
            item.Cast.Index++;
            yield return item;
        }
    }
}
