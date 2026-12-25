using System.Text.Json;
using System.Text.Json.Nodes;
using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Runtime.Endaxis.AxisProject;
using static EndfieldLogs.Runtime.Endaxis.EndaxisExport;

namespace EndfieldLogs.Runtime.Endaxis;

internal static class AxisWriter
{
    internal static (string, AxisResult) Create(EvidenceObject report, AxisRules rules)
    {
        var input = JsonSerializer.SerializeToNode(EndaxisExport.Input(report))!;
        List<string> issues = [
            "敌人、初始资源、技能等级、信赖、天赋、突破和武器等级及词条采用默认值，装备按未精锻处理。",
            "按释放时间取整到 30 FPS。主控切换取首次观测，未推测按键、闪避和拾取。请核对自主攻击、切人和打断。"
        ];
        var tracks = new JsonObject?[4];
        Dictionary<string, (AxisOperator Actor, JsonObject Track)> actors = [];
        foreach (var item in input.Items("team"))
        {
            var key = item.Str("key");
            var actor = AxisRules.ByKey(key);
            if (actor == null || actors.Count == 4 || actors.Values.Any(t => t.Actor == actor))
            {
                issues.Add($"无法加入队伍 {key}");
                continue;
            }
            var index = item.Int("slot", -1);
            if (index is < 0 or >= 4 || tracks[index] != null) index = Array.IndexOf(tracks, null);
            var track = Track(item, index, actor, rules, issues);
            tracks[index] = track;
            actors.Add(key, (actor, track));
        }
        var first = -150;
        var last = Math.Max(1, Frame(input.Num("duration")));
        HashSet<(string Owner, string Skill, double Time)> seen = [];
        Dictionary<string, List<int>> skipped = [];
        var count = 0;
        foreach (var cast in input.Items("casts"))
        {
            var owner = cast.Str("owner");
            var key = AxisRules.Normalize(cast.Str("skill"));
            var ms = cast.Num("ms");
            var startFrame = Frame(ms);
            if (!actors.TryGetValue(owner, out var slot) || !slot.Actor.Skills.TryGetValue(key, out var skill)
                || !seen.Add((owner, key, ms)))
            {
                if (!skipped.TryGetValue(key, out var frames)) skipped.Add(key, frames = []);
                frames.Add(startFrame);
                continue;
            }
            first = Math.Min(first, startFrame);
            last = Math.Max(last, startFrame + 1);
            var source = new JsonObject { ["kind"]="operatorSkill", ["skillGroupKey"]=skill.Group, ["skillKey"]=key };
            if (skill.Group != "plungingAttack")
                source["action"] = skill.Action == "finisher" ? "basicAttack" : skill.Action;
            slot.Track["skillCasts"]!.AsArray().Add(new JsonObject
            {
                ["id"] = $"cast-{++count}", ["source"] = source, ["placement"] = new JsonObject { ["startFrame"] = startFrame }
            });
        }
        if (count == 0) throw new InvalidDataException("没有可映射的技能释放，未使用伤害命中推测动作");
        foreach (var (key, frames) in skipped)
            issues.Add($"跳过未映射或重复动作 {key} × {frames.Count}，工程帧 {string.Join("、", frames)}");
        List<object> markers = [];
        string? control = null;
        foreach (var change in input.Items("controls"))
        {
            var frame = Frame(change.Num("ms"));
            if (!actors.TryGetValue(change.Str("owner"), out var slot) || frame < first || frame >= last) continue;
            var trackId = slot.Track.Str("id");
            if (control == trackId) continue;
            markers.Add(new { id = $"switch-{markers.Count}", kind = "controlSwitch", frame, owner = new { scope = "operator", trackId } });
            control = trackId;
        }
        var empty = new JsonObject();
        var scene = new
        {
            id = "scenario:1", name = "实战还原", tracks, markers, connections = Array.Empty<object>(),
            level = new { kind = "singleEnemy", enemy = new { id = "enemy", enemy = new
            {
                source = new { kind = "custom", level = 90 }, rank = "mob",
                editable = new { hp = 100000, defense = 100, superArmor = 0, finisherMultiplier = 1, resistances = empty,
                    stagger = new { maximum = 300, knotThresholds = new[] { .5 }, knotBreakDurationFrames = 60,
                        brokenDurationFrames = 300, finisherSpRecovery = 100 } }
            } } },
            battle = new { prepFrames = -first, durationFrames = last, automaticControlSwitches = true, automaticPickup = true,
                resourceRules = new { maxSp = 300, initialSp = 200, spRecoveryPerSecond = 8 } },
            globalConfig = empty, mechanics = new { selections = Array.Empty<object>() },
            editor = new { trackHeightWeights = new[] { 1, 1, 1, 1 }, prepExpanded = false }
        };
        var document = JsonSerializer.Serialize(new
        {
            kind = "EndaxisProject", schemaVersion = 4, createdWith = "EndfieldLogs-Enhanced",
            createdAt = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture),
            fps = Fps, activeScenarioId = scene.id, scenarios = new[] { scene },
            definitionLibrary = new { operators = empty, weapons = empty, gears = empty, gearSets = empty }
        }, new JsonSerializerOptions { WriteIndented = true });
        Parse(document);
        return (document, new($"{actors.Count} 名干员，{count} 次释放，{markers.Count} 个主控标记，跳过 {skipped.Values.Sum(x => x.Count)} 条记录", [.. issues]));
    }

    private static JsonObject Track(JsonObject item, int index, AxisOperator actor, AxisRules rules, List<string> issues)
    {
        var level = item.Int("level");
        var potential = item.Int("potential", -1);
        if (level is < 1 or > 90) { level = 90; issues.Add(actor.Key + " 等级未知，按 90 级处理"); }
        if (potential is < 0 or > 5) { potential = 0; issues.Add(actor.Key + " 潜能未知，按零潜处理"); }
        var weaponSlug = item.Str("weapon");
        var definition = rules.Weapon(weaponSlug, actor);
        var refine = Math.Clamp(item.Int("refine"), 0, 5);
        var traits = Rows(definition?.Get("skilllist")).Select((_, i) => i < 2 ? 9 : 4 + refine).ToArray();
        if (definition == null) issues.Add(actor.Key + " 武器未匹配，留空");
        var gears = new JsonObject { ["armor"]=null, ["gloves"]=null, ["accessory1"]=null, ["accessory2"]=null };
        foreach (var gear in item["gears"]!.AsArray())
        {
            var gearSlug = gear!.GetValue<string>();
            var entry = rules.Gear(gearSlug);
            var slot = Number(entry, "partType") switch
            {
                0 => "armor", 1 => "gloves", 2 => gears["accessory1"] == null ? "accessory1" : "accessory2", _ => ""
            };
            if (slot == "" || gears[slot] != null) { issues.Add("未映射装备 " + gearSlug); continue; }
            gears[slot] = JsonSerializer.SerializeToNode(new { gearSlug, artificingLevels = new int[Rows(entry?.Get("displayAttrModifiers")).Count()] });
        }
        return JsonSerializer.SerializeToNode(new
        {
            id = $"track-{index}", @operator = new { operatorSlug = actor.Slug, level, promoted = true, potential, trustLevel = 4,
                skillLevels = new { basicAttack = 12, battleSkill = 12, comboSkill = 12, ultimate = 12 },
                talentStates = new Dictionary<string, int> { ["0"] = 2, ["1"] = 2 } },
            weapon = definition == null ? null : new { weaponSlug, level = 90, tuned = true, potential = refine, traitLevels = traits },
            gears, initialState = new { ultimateEnergy = 0 }, skillCasts = Array.Empty<object>()
        })!.AsObject();
    }
}
