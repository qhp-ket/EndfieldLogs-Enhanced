using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Runtime.Configuration;

namespace EndfieldLogs.Runtime.Overlays;

// Resolve the skin once per window configuration. Never trim the shared timer snapshot.
public sealed class EnemyBuffFilter
{
    private readonly HashSet<string> enabled = new(StringComparer.Ordinal);
    private readonly bool all;
    private EnemyBuffFilter(bool all = false) => this.all = all;
    public static EnemyBuffFilter None { get; } = new();
    public static EnemyBuffFilter All { get; } = new(true);
    public bool Any => all || enabled.Count > 0;

    public static EnemyBuffFilter From(EvidenceObject settings)
    {
        // Older custom skins only expose show_enemies.
        if (settings.Get("enemy_groups") is not EvidenceArray groups)
            return settings.Get("show_enemies") is EvidenceText { Value: "off" } ? None : All;
        EnemyBuffFilter filter = new();
        NativeSkin? defaults = null;
        foreach (var group in SettingsData.Strings(groups))
        {
            if (group is not ("attachments" or "abnormalities" or "modifiers")) continue;
            var key = "enemy_" + group;
            var choices = settings.Get(key);
            if (choices is not EvidenceArray)
            {
                defaults ??= NativeSkins.Builtin("buff_duration");
                choices = defaults.Settings.Single(x => x.Get("key") is EvidenceText t && t.Value == key).Get("default");
            }
            filter.enabled.UnionWith(SettingsData.Strings(choices));
        }
        return filter;
    }

    public bool Includes(string code, bool fromParty)
    {
        var option = AttachmentTemplate.Element(code) ?? TimedBuffNames.Anomaly(code)?.Key ??
            (fromParty ? "party" : "other");
        return all || enabled.Contains(option);
    }
}
