using System.Diagnostics;
using System.IO;
using System.Text.Json;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Runtime.Capture;
using EndfieldLogs.Runtime.Vision;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Desktop.Verification;

// Local, untimed replay of the same callbacks used with or without trace recording.
// The report contains aggregate counts and static labels only, no raw events or identifiers.
internal static class HudBuffReplay
{
    internal static int Run(string source, string output)
    {
        var resources = new ResourceFiles(Path.Combine(ProductApplication.ResolveRoot(), "_internal"));
        var timers = BuffDurations.Load(resources);
        int starts = 0, ends = 0, samples = 0, withEffects = 0, peak = 0, unknown = 0, duplicates = 0;
        var names = new Dictionary<string, int>();
        Dictionary<string, int> teamLabels = [], activeLabels = [];
        HudClock clock = new();
        VisionMember[] team = [];
        string? front = null;
        int pauses = 0, resumes = 0, casts = 0, secondary = 0;
        var effects = new Dictionary<string, int>();
        // Both bridges own a copy of each input. Compare what live analysis would receive, without
        // persisting the user's events or holding more than one source message's output at a time.
        Queue<string> expected = [];
        long next = 0, observedTicks = 0, snapshotTicks = 0, matchedEvents = 0;
        var catalog = new SkillResourceCatalog(resources);
        var control = new TraceBridge(_ => { }, catalog, clock: () => 1, eventSink: e => expected.Enqueue(TraceJsonl.Serialize(e)));
        var bridge = new TraceBridge(_ => { }, catalog, clock: () => 1, eventSink: e =>
        {
            if (!expected.TryDequeue(out var reference) || TraceJsonl.Serialize(e) != reference)
                throw new InvalidDataException("启用计时后战斗事件发生变化");
            matchedEvents++;
        });
        bridge.SkillStarted = (owner, skill) =>
        {
            if (!skill.Contains("_ultimate_skill", StringComparison.Ordinal)) return;
            if (team.Any(m => m.BattleId == TraceData.I(owner) && skill == m.CharacterKey + "_ultimate_skill")) casts++;
            else secondary++;
        };
        bridge.BuffChanged = change =>
        {
            change = change with { Timestamp = clock.Time(change.Timestamp) };
            if (change.Values is null) ends++; else starts++;
            var start = Stopwatch.GetTimestamp();
            timers.Observe(change);
            observedTicks += Stopwatch.GetTimestamp() - start;
            if (next > change.Timestamp) return;
            next = change.Timestamp + 100;
            start = Stopwatch.GetTimestamp();
            var snapshot = timers.Snapshot(change.Timestamp, team, front);
            var rows = TraceData.Rows(snapshot.Get("rows")).ToArray();
            foreach (var row in TraceData.Rows(snapshot.Get("team_rows")))
            {
                var label = TraceData.Text(row.Get("name"));
                teamLabels[label] = teamLabels.GetValueOrDefault(label) + 1;
            }
            foreach (var row in TraceData.Rows(snapshot.Get("active_rows")))
            {
                if (front == null || TraceData.Text(row.Get("target")) != TimelineSkills.CharacterName(front))
                    throw new InvalidDataException("主控筛选包含了其他干员的效果");
                var label = TraceData.Text(row.Get("name"));
                activeLabels[label] = activeLabels.GetValueOrDefault(label) + 1;
            }
            snapshotTicks += Stopwatch.GetTimestamp() - start;
            samples++;
            if (rows.Length > 0) withEffects++;
            peak = Math.Max(peak, rows.Length);
            var last = 0d;
            var found = new HashSet<(string Label, string Source, double Remaining)>();
            foreach (var row in rows.Take(5))
            {
                var name = TraceData.Text(row.Get("name"));
                var actor = TraceData.Text(row.Get("source"));
                var seconds = TraceData.Float(row.Get("remaining")) ?? 0;
                if (name.Length == 0 || seconds <= 0 || seconds < last)
                    throw new InvalidDataException("计时效果缺少名称、已过期或顺序错误");
                names[name] = names.GetValueOrDefault(name) + 1;
                var key = TraceData.Text(row.Get("code")) + " · " + name;
                effects[key] = effects.GetValueOrDefault(key) + 1;
                if (actor == "未知来源") unknown++;
                if (!found.Add((name, actor, seconds))) duplicates++;
                last = seconds;
            }
        };
        foreach (var raw in SessionVolumes.ReadLines(SessionVolumes.Resolve(source, default), default))
            if (EvidenceJson.Parse(raw) is EvidenceObject e)
            {
                switch (TraceData.Text(e.Get("type")))
                {
                    case "SC_SELF_SCENE_INFO":
                        team = VisionMember.SceneMembers(e);
                        front = null;
                        break;
                    case "BattleOpUpdateAtbInfo":
                        if (TraceData.Id(e.Get("owner_id")) is { } id)
                            front = team.FirstOrDefault(m => m.BattleId == TraceData.I(id))?.CharacterKey;
                        break;
                    case "SC_GAME_TIME_FREEZE_START_RSP":
                    case "SC_GAME_TIME_FREEZE_END_RSP":
                        if (e.Get("in_time_freeze") is EvidenceBoolean frozen && TraceData.Int(e.Get("timestamp_ms")) is { } stamp)
                        {
                            var before = clock.Time((long)stamp);
                            clock.SetPaused(frozen.Value, (long)stamp);
                            if (frozen.Value) pauses++; else resumes++;
                            if (before != clock.Time((long)stamp)) throw new InvalidDataException("计时时钟发生跳变");
                        }
                        break;
                }
                control.Handle(e);
                bridge.Handle(e);
                if (expected.Count != 0) throw new InvalidDataException("启用计时后缺少战斗事件");
            }
        control.EndCaptureSession();
        bridge.EndCaptureSession();
        if (expected.Count != 0) throw new InvalidDataException("启用计时后缺少收尾事件");
        if (TraceData.Rows(timers.Snapshot(long.MaxValue).Get("rows")).Any()) throw new InvalidDataException("计时结束后仍有残留");
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            starts, ends, samples, withEffects, peak, unknown, duplicates, matchedEvents,
            teamLabels, activeLabels, pauses, resumes, casts, secondary,
            observeMs = observedTicks * 1000d / Stopwatch.Frequency, snapshotMs = snapshotTicks * 1000d / Stopwatch.Frequency,
            labels = names.OrderByDescending(v => v.Value).ToDictionary(),
            effects = effects.OrderByDescending(v => v.Value).ToDictionary(),
        }));
        return 0;
    }
}
