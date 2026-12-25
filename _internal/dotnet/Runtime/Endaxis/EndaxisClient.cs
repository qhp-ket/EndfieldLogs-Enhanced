using System.Text;
using System.Text.Json.Nodes;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Runtime.Endaxis;

public sealed record AxisScenario(string Id, string Name);
public sealed record AxisDocument(string Content, string Active, IReadOnlyList<AxisScenario> Scenarios)
{
    internal JsonObject[] Scenes { get; init; } = [];
}
public sealed record AxisResult(string Summary, string[] Issues, EvidenceObject? Snapshot = null);

public sealed class EndaxisClient(ResourceFiles resources)
{
    private readonly AxisRules rules = new(resources);
    public async Task<AxisDocument> OpenAsync(string path, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        if (file.Length > AxisProject.MaxBytes) throw new InvalidDataException("工程超过 16 MiB 上限");
        var bytes = new byte[file.Length];
        await file.ReadExactlyAsync(bytes, token);
        return AxisProject.Parse(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'));
    }

    public Task<AxisResult> SimulateAsync(AxisDocument document, string scenario, CancellationToken token) =>
        Task.Run(() =>
        {
            var scene = document.Scenes.FirstOrDefault(s => s.Str("id") == scenario)
                ?? throw new InvalidDataException("找不到选中方案，请重新读取工程");
            return new AxisSimulation(scene, rules, token).Run();
        }, token);

    public async Task<AxisResult> ExportAsync(HistoryRecord record, string destination, CancellationToken token)
    {
        if (!Path.GetExtension(destination).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFullPath(destination).Equals(Path.GetFullPath(record.FilePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请另存为 .json 工程文件");
        var report = await new HistoryAnalyzer(resources).AnalyzeAsync(record, token);
        var (document, result) = AxisWriter.Create(report, rules);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, document, new UTF8Encoding(false), token);
            token.ThrowIfCancellationRequested();
            File.Move(temp, destination, overwrite: true);
        }
        finally { File.Delete(temp); }
        return result;
    }
}
