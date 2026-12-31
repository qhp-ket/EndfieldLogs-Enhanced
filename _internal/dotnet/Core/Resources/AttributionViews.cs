namespace EndfieldLogs.Core.Resources;

// Each bit requests one independent projection; an OR of bits is a subscription, not another policy.
[Flags]
public enum AttributionViews
{
    Ordinary = 0, Resource = 1, Support = 2, Combined = 4,
    Self = 8, SelfResource = 16, SelfSupport = 32, SelfCombined = 64
}

public static class AttributionView
{
    public static AttributionViews Select(bool resource, bool support, bool self = false) =>
        (resource, support, self) switch
        {
            (false, false, false) => AttributionViews.Ordinary,
            (true, false, false) => AttributionViews.Resource,
            (false, true, false) => AttributionViews.Support,
            (true, true, false) => AttributionViews.Combined,
            (false, false, true) => AttributionViews.Self,
            (true, false, true) => AttributionViews.SelfResource,
            (false, true, true) => AttributionViews.SelfSupport,
            (true, true, true) => AttributionViews.SelfCombined
        };

    public static bool UsesResources(this AttributionViews view) => (view & (AttributionViews.Resource |
        AttributionViews.Combined | AttributionViews.SelfResource | AttributionViews.SelfCombined)) != 0;
    public static bool UsesSupport(this AttributionViews view) => (view & (AttributionViews.Support |
        AttributionViews.Combined | AttributionViews.SelfSupport | AttributionViews.SelfCombined)) != 0;
    public static bool UsesSelf(this AttributionViews view) => (view & (AttributionViews.Self |
        AttributionViews.SelfResource | AttributionViews.SelfSupport | AttributionViews.SelfCombined)) != 0;

    public static string Prefix(this AttributionViews view) => view switch
    {
        AttributionViews.Resource => "resource",
        AttributionViews.Support => "support",
        AttributionViews.Combined => "combined",
        AttributionViews.Self => "self",
        AttributionViews.SelfResource => "self_resource",
        AttributionViews.SelfSupport => "self_support",
        AttributionViews.SelfCombined => "self_combined",
        _ => throw new ArgumentOutOfRangeException(nameof(view))
    };

    public static string Participants(this AttributionViews view) =>
        view == AttributionViews.Ordinary ? "participants" : view.Prefix() + "_participants";

    public static IReadOnlyList<AttributionViews> Alternatives { get; } =
        Array.AsReadOnly(Enum.GetValues<AttributionViews>().Where(view => view != AttributionViews.Ordinary).ToArray());

    internal static IEnumerable<ResourceWeights> Requested(this ResourceWeights weights)
    {
        foreach (var view in Alternatives)
            if ((weights.Views & view) != 0)
                yield return (view.UsesResources() ? weights : new ResourceWeights()) with
                {
                    Views = view, DirectPercent = view.UsesSupport() ? weights.DirectPercent : 50
                };
    }
}
