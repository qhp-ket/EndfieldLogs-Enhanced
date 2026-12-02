using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Catalog;

internal static class TypedResourceBinding
{
    private static readonly string[] Fields = ["gameAssemblySha256", "metadataSha256", "schemaSha256"];
    private static readonly EvidenceObject November05 = Binding(
        "ab00f1c41e13edf9816f142b166e3c2536d5bc7707992c39e5ed52d1cc888e2c",
        "461321d9dca6a832bce3bd2390402efc7c83c145554e97a8058bb68fbec1c8ca",
        "42bd4483f3f6f5937fd4a1f8bd43f3152ee62d33e259c67260a4be25a8a4bcf2");
    private static readonly EvidenceObject November25 = Binding(
        "92a1dc8de00d43a18b62f4042f5d87df8a069d71ea9a71762c97677451a9e616",
        "37c838f5ec9f5bee914b2b88b0ea7684a1b61b87b1cf13d5fd5d86b9778d794f",
        "d345b3cac7b65107e96598157f0a18c4c0b3034f0a63500dea6eab155c4ed166");
    private static readonly EvidenceObject[] Bindings = [November25, November05];

    private static EvidenceObject Binding(string assembly, string metadata, string schema) =>
        new(new Dictionary<string, EvidenceValue>(StringComparer.Ordinal)
        {
            [Fields[0]] = new EvidenceText(assembly),
            [Fields[1]] = new EvidenceText(metadata),
            [Fields[2]] = new EvidenceText(schema),
        });

    public static EvidenceObject? Match(EvidenceObject decoder) =>
        Bindings.FirstOrDefault(binding =>
            binding.Fields.All(pair => EvidenceJson.PythonEquals(decoder.Get(pair.Key), pair.Value)));

    public static bool Matches(EvidenceObject decoder) => Match(decoder) is not null;

    // The keyword map in ZMDLogs 3.0.18 still uses the November 5 evidence.
    public static bool MatchesKeywordDecoder(EvidenceObject decoder) => Fields.Take(2)
        .All(key => EvidenceJson.PythonEquals(decoder.Get(key), November05.Get(key)));
}
