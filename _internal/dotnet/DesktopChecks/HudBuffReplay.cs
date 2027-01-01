using System.Diagnostics;
using System.IO;
using System.Text.Json;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Tracing;
using EndfieldLogs.Desktop.Overlays;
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
    internal static int Run(string source, string output, bool screenshots = false)
    {
        var resources = new ResourceFiles(Path.Combine(ProductApplication.ResolveRoot(), "_internal"));
        var timers = BuffDurations.Load(resources);
        LiveBuffInstances instances = new();
        Dictionary<string, EvidenceObject> frames = [];
        int peakTimers = 0, shared = 0, wolfLayers = 0, wolfTimers = 0, peakWolf = 0;
        int starts = 0, ends = 0, switches = 0, samples = 0, withEffects = 0, peak = 0, unknown = 0, duplicates = 0;
        Dictionary<string, int> layered = [], tied = [];
        var names = new Dictionary<string, int>();
        Dictionary<string, int> expiring = [], attachmentRows = [];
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
            if (change.Enabled.HasValue) switches++;
            else if (change.Ended) ends++;
            else starts++;
            var start = Stopwatch.GetTimestamp();
            if (instances.Observe(clock.Stamp(change)) is { } updated) timers.Observe(updated);
            observedTicks += Stopwatch.GetTimestamp() - start;
        };
        void Sample(long timestamp)
        {
            if (clock.Paused || next > timestamp) return;
            next = timestamp + 100;
            var start = Stopwatch.GetTimestamp();
            var snapshot = timers.Snapshot(clock.BuffTime(timestamp), team, front);
            var all = BuffRows.Select(snapshot, "all", 12);
            var rows = all.SkipWhile(x => x.Capacity > 0).ToArray();
            var pinned = BuffRows.Select(snapshot, "none", 1, EnemyBuffFilter.None);
            if (!all.Take(all.Length - rows.Length).SequenceEqual(pinned) || rows.Any(x => x.Capacity > 0))
                throw new InvalidDataException("特定监控未独立置顶");
            foreach (var row in pinned)
            {
                if (row.Counting) { wolfLayers++; peakWolf = Math.Max(peakWolf, row.Stacks); }
                else wolfTimers++;
            }
            var partyRows = BuffRows.Select(snapshot, "team", 12, wolfBlood: false);
            var controlled = BuffRows.Select(snapshot, "active", 12, wolfBlood: false);
            snapshotTicks += Stopwatch.GetTimestamp() - start;
            if (screenshots && controlled.Length >= 5 && frames.Count < 3)
            {
                if (pinned is [{ Counting: true, Stacks: >= 8 and < 16 }])
                    frames.TryAdd("layers", snapshot);
                else if (pinned is [{ Counting: false, Remaining: > 5 and < 15 }])
                    frames.TryAdd("full", snapshot);
                else if (pinned.Length == 0 && frames.ContainsKey("full"))
                    frames.TryAdd("absent", snapshot);
            }
            foreach (var (scope, visible) in new[] { ("all", rows), ("team", partyRows), ("active", controlled) })
                foreach (var item in visible.Take(5).Where(r => r.Remaining <= 3 && r.Target == "敌方"))
                {
                    var key = scope + " · " + item.Name;
                    expiring[key] = expiring.GetValueOrDefault(key) + 1;
                }
            peakTimers = Math.Max(peakTimers, TraceData.Rows(snapshot.Get("rows")).Count());
            foreach (var row in partyRows)
            {
                teamLabels[row.Name] = teamLabels.GetValueOrDefault(row.Name) + 1;
                if (row.Target == "敌方") shared++;
            }
            foreach (var row in controlled)
            {
                if (row.Target != "敌方" && (front == null || row.Target != TimelineSkills.CharacterName(front)))
                    throw new InvalidDataException("主控筛选包含了其他干员的效果");
                activeLabels[row.Name] = activeLabels.GetValueOrDefault(row.Name) + 1;
            }
            samples++;
            if (rows.Length > 0) withEffects++;
            peak = Math.Max(peak, rows.Length);
            var last = 0d;
            var found = new HashSet<(string Label, string Source, int Layer, double Remaining, double Duration)>();
            foreach (var group in rows.Where(r => r.Layer > 0).GroupBy(r => (r.Name, r.Source, r.Code)))
            {
                if (group.Select(r => r.Layer).Distinct().Count() < 2) continue;
                var label = group.Key.Name;
                layered[label] = layered.GetValueOrDefault(label) + 1;
                if (group.GroupBy(r => r.Remaining).Any(g => g.Select(r => r.Layer).Distinct().Count() > 1))
                    tied[label] = tied.GetValueOrDefault(label) + 1;
            }
            foreach (var row in rows.Take(5))
            {
                if (row.Name.Length == 0 || row.Remaining <= 0 || row.Remaining < last)
                    throw new InvalidDataException("计时效果缺少名称、已过期或顺序错误");
                names[row.Name] = names.GetValueOrDefault(row.Name) + 1;
                if (row.LayerCount > 0) attachmentRows[row.DisplayName] = attachmentRows.GetValueOrDefault(row.DisplayName) + 1;
                var key = row.Code + " · " + row.Name;
                effects[key] = effects.GetValueOrDefault(key) + 1;
                if (row.Source == "未知来源") unknown++;
                if (!found.Add((row.DisplayName, row.Source, row.Layer, row.Remaining, row.Duration))) duplicates++;
                last = row.Remaining;
            }
        }
        foreach (var raw in SessionVolumes.ReadLines(SessionVolumes.Resolve(source, default), default))
            if (EvidenceJson.Parse(raw) is EvidenceObject e)
            {
                var type = TraceData.Text(e.Get("type"));
                switch (type)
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
                if (TraceData.Int(e.Get("timestamp_ms")) is { } time)
                {
                    if (TraceData.GameTick(e.Get(HudClock.TickField(type))) is long tick)
                        clock.ObserveTick((long)time, tick);
                    Sample((long)time);
                }
                if (expected.Count != 0) throw new InvalidDataException("启用计时后缺少战斗事件");
            }
        control.EndCaptureSession();
        bridge.EndCaptureSession();
        if (expected.Count != 0) throw new InvalidDataException("启用计时后缺少收尾事件");
        if (TraceData.Rows(timers.Snapshot(long.MaxValue).Get("rows")).Any()) throw new InvalidDataException("计时结束后仍有残留");
        foreach (var (name, frame) in frames)
            HudOverlayChecks.SaveBuffFrame(frame, Path.ChangeExtension(output, name + ".png"));
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            starts, ends, switches, samples, withEffects, peak, peakTimers, unknown, duplicates, matchedEvents, layered, tied, shared,
            teamLabels, activeLabels, expiring, attachmentRows, pauses, resumes, casts, secondary,
            wolfLayers, wolfTimers, peakWolf,
            observeMs = observedTicks * 1000d / Stopwatch.Frequency, snapshotMs = snapshotTicks * 1000d / Stopwatch.Frequency,
            labels = names.OrderByDescending(v => v.Value).ToDictionary(),
            effects = effects.OrderByDescending(v => v.Value).ToDictionary(),
        }));
        return 0;
    }
}
