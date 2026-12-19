namespace EndfieldLogs.Core.Resources;

// A reaction can pay its own damage and also create a resource. Only the latter
// receives the final attachment or skill converter's optional unit of weight.
public sealed record ResourceWeights(bool IncludeReactionTrigger = true, bool IncludeSkillConverter = true)
{
    internal static readonly ResourceWeights Default = new();

    internal Origin? Convert(Origin? layers, string actor, bool skill)
    {
        if (layers == null || !(skill ? IncludeSkillConverter : IncludeReactionTrigger)) return layers;
        // One vote per input, independent of the output rank. Preserve unknown slots.
        return new([.. layers.Owners, actor]);
    }
}
