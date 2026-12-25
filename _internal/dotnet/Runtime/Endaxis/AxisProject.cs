using System.Text.Json;
using System.Text.Json.Nodes;

namespace EndfieldLogs.Runtime.Endaxis;

internal static class AxisProject
{
    internal const int Fps = 30, MaxFrames = 600 * Fps, MaxBytes = 16 * 1024 * 1024;
    internal static int Frame(double milliseconds) => checked((int)Math.Floor(milliseconds * Fps / 1000 + .5));
    internal static double Milliseconds(int frame) => frame * 1000d / Fps;
    internal static string Str(this JsonNode? obj, string field, string fallback = "") =>
        obj?[field]?.GetValue<string>() ?? fallback;
    internal static int Int(this JsonNode? obj, string field, int fallback = 0) =>
        obj?[field]?.GetValue<int>() ?? fallback;
    internal static double Num(this JsonNode? obj, string field, double fallback = 0)
    {
        var value = obj?[field]?.GetValue<double>() ?? fallback;
        return double.IsFinite(value) ? value : throw new InvalidDataException("工程数字超出范围");
    }
    internal static IEnumerable<JsonObject> Items(this JsonNode? obj, string field) =>
        obj?[field]?.AsArray().OfType<JsonObject>() ?? [];

    internal static AxisDocument Parse(string content)
    {
        try
        {
            var root = JsonNode.Parse(content, documentOptions: new() { MaxDepth = 64 })?.AsObject();
            if (root.Str("kind") != "EndaxisProject" || root.Int("schemaVersion") != 4 || root.Int("fps") != Fps)
                throw new InvalidDataException("请使用 Endaxis 原生工程 JSON（schema 4，30 FPS），旧工程请先在编辑器中另存。");
            var scenes = root.Items("scenarios").ToArray();
            if (scenes.Length is 0 or > 128 || scenes.Length != root!["scenarios"]!.AsArray().Count)
                throw new InvalidDataException("工程方案数量或格式异常");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var scene in scenes)
            {
                if (!ids.Add(Identity(scene))) throw new InvalidDataException("方案 ID 重复");
                var battle = scene["battle"];
                if (battle.Int("durationFrames") is < 1 or > MaxFrames || battle.Int("prepFrames") is < 0 or > MaxFrames ||
                    scene["tracks"] is not JsonArray { Count: 4 } tracks)
                    throw new InvalidDataException("方案时长或干员槽位无效");
                HashSet<string> actions = [], operators = [];
                foreach (var track in tracks.Where(t => t != null).Select(t => t!.AsObject()))
                {
                    if (!operators.Add(Identity(track))) throw new InvalidDataException("轨道 ID 重复");
                    if (track["skillCasts"] is not JsonArray casts || casts.Any(item => item is not JsonObject))
                        throw new InvalidDataException("轨道技能列表无效");
                    foreach (var cast in track.Items("skillCasts"))
                    {
                        if (!actions.Add(Identity(cast)) || actions.Count > 5000) throw new InvalidDataException("技能实例重复或超过 5000 个");
                        if (cast["placement"]?["startFrame"] == null || cast["placement"].Int("startFrame") < -battle.Int("prepFrames")
                            || cast["placement"].Int("startFrame") > MaxFrames)
                            throw new InvalidDataException("技能起始帧无效");
                    }
                }
            }
            var choices = scenes.Select(s => new AxisScenario(Identity(s), s.Str("name", Identity(s)))).ToArray();
            var active = root.Str("activeScenarioId");
            return new(content, ids.Contains(active) ? active : choices[0].Id, choices) { Scenes = scenes };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("Endaxis 工程格式错误，请检查文件是否完整。", e);
        }
    }

    private static string Identity(JsonObject row) => row.Str("id") is { Length: > 0 and <= 256 } id
        ? id : throw new InvalidDataException("工程对象缺少有效 ID");
}
