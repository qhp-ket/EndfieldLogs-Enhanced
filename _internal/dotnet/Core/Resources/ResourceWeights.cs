namespace EndfieldLogs.Core.Resources;

public sealed record ResourceWeights(bool IncludeReactionTrigger = true, bool IncludeSkillConverter = true,
    bool IncludeMifuKaitian = true, int AttackerPercent = 50, int DirectPercent = 50)
{
    // Runtime demand only. Each bit represents a distinct view of the ordinary ledger.
    public AttributionViews Views { get; init; } = AttributionViews.Resource;

    internal static readonly ResourceWeights Default = new();
    internal double ProviderShare => (100 - Math.Clamp(AttackerPercent, 0, 100)) / 100d;

    // Only the resource created by the reaction receives the optional unit of weight.
    internal Origin? Convert(Origin? layers, string actor, bool skill, string sourceSkill = "")
    {
        if (layers == null || !(skill ? IncludeSkillConverter : IncludeReactionTrigger)) return layers;
        // One vote per input, independent of the output rank. Preserve unknown slots.
        return layers.HasSkills || sourceSkill.Length > 0 ? layers.Append(Origin.Single(new(actor, sourceSkill))) : new([.. layers.Owners, actor]);
    }
}
