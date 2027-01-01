using EndfieldLogs.Runtime.Events;
using System.Numerics;
using EndfieldLogs.Runtime.Overlays;

namespace EndfieldLogs.Runtime.Capture;

// One observation per live UID, independent of recording and of the number of open overlays.
// Called under CaptureHud's gate. Catalog work and countdown projection stay off the packet thread.
internal sealed class LiveBuffInstances
{
    private readonly record struct Entry(BuffChange Start, long Updated, bool Enabled);
    private readonly Dictionary<BigInteger, Entry> current = [];
    private readonly Dictionary<(BigInteger Target, string Code), BigInteger> attachments = [];

    public void Clear() { current.Clear(); attachments.Clear(); }
    public IEnumerable<BuffChange> Enabled => current.Values.Where(x => x.Enabled).Select(x => x.Start);

    // EnhanceAndRefresh keeps one real UID per enemy and element. Later applications may
    // come from other operators and use the same placeholder across all enemies.
    private BuffChange? RefreshAttachment(BuffChange change)
    {
        if (change.Values is null || change.TargetId is not { } target ||
            !attachments.TryGetValue((target, change.Template), out var id) ||
            !current.TryGetValue(id, out var prior) || change.Timestamp < prior.Updated) return null;
        var start = prior.Start;
        if (start.Values?.TryGetValue("duration", out var seconds) == true &&
            change.Timestamp - start.Timestamp >= seconds * 1000) return null;
        var renewed = start with
        {
            Timestamp = change.Timestamp, ClientTick = change.ClientTick, Applications = start.Applications + 1,
            Source = change.Source is "" or "?" ? start.Source : change.Source,
            Values = change.Values.TryGetValue("duration", out var duration) && duration > 0
                ? new Dictionary<string, double>(change.Values, StringComparer.Ordinal) : start.Values,
        };
        current[id] = new(renewed, change.Timestamp, prior.Enabled);
        return prior.Enabled ? renewed : null;
    }

    private void Unbind(BuffChange start)
    {
        if (start.Applications == 0 || start.TargetId is not { } target) return;
        var key = (target, start.Template);
        if (attachments.GetValueOrDefault(key) == start.Instance) attachments.Remove(key);
    }

    public BuffChange? Observe(BuffChange change)
    {
        var id = change.Instance;
        if (id <= 0) return null;
        if (id == uint.MaxValue) return RefreshAttachment(change);
        var known = current.TryGetValue(id, out var prior);
        if (known && change.Timestamp < prior.Updated) return null;
        if (change.RemainingLayers is int remaining)
        {
            if (!known || prior.Start.TargetId != change.TargetId || prior.Start.Template != change.Template) return null;
            var updated = prior.Start with { Applications = remaining };
            current[id] = new(updated, change.Timestamp, prior.Enabled);
            return prior.Enabled ? updated : null;
        }
        if (change.Ended)
        {
            if (!current.Remove(id)) return null;
            Unbind(prior.Start);
            return change;
        }
        if (change.Enabled is bool enabled)
        {
            if (!known) return null;
            current[id] = new(prior.Start, change.Timestamp, enabled);
            if (prior.Enabled == enabled) return null;
            // Re-enable the original lifetime, without granting a fresh duration.
            return enabled ? prior.Start : change with { Enabled = null };
        }
        if (known) Unbind(prior.Start);
        if (change.TargetId is { Sign: > 0 } target && TimedBuffNames.Attachment(change.Template) != null)
        {
            attachments[(target, change.Template)] = id;
            // Additional evidence for the original UID does not create a layer.
            var same = known && prior.Start.TargetId == target && prior.Start.Template == change.Template;
            change = change with { Applications = same ? prior.Start.Applications : 1 };
        }
        // BattleEventBuilder may amend the blackboard after this notification.
        if (change.Values is { Count: > 0 } values)
            change = change with { Values = new Dictionary<string, double>(values, StringComparer.Ordinal) };
        current[id] = new(change, change.Timestamp, true);
        return change;
    }
}
