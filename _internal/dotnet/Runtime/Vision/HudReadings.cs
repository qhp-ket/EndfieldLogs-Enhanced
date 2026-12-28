using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Tracing;

namespace EndfieldLogs.Runtime.Vision;

// Observation time is monotonic in the capture process. Never compare a packet's game tick to this clock.
internal readonly record struct ChargeSample(double Value, double Mono);
internal sealed record HudCalibration(IReadOnlyDictionary<string, ChargeSample> Samples, bool CostChanged, string Diagnostics,
    bool Paused = false, IReadOnlyDictionary<string, double>? Casts = null, double PausedSeconds = 0,
    IReadOnlyDictionary<string, double?>? Efficiency = null)
{
    internal static readonly HudCalibration Empty = new(new Dictionary<string, ChargeSample>(), false, "");
}

internal sealed class ChargeTrack
{
    private DialReading? last;
    private double lastSeen, lastCast, spentAt = double.NegativeInfinity;
    private int readyCount;
    private double? absolute, pendingDrop;

    public EvidenceObject Read(int index, VisionMember? member, DialReading? dial, double now, double received,
        HudCalibration calibration, bool panelMissing = false)
    {
        var key = member?.CharacterKey ?? "";
        var rule = UltimateRules.Find(key);
        var max = calibration.CostChanged ? null : rule?.Cost(member?.Potential);
        var id = member?.BattleId;
        var realTime = now + calibration.PausedSeconds;
        if (id != null && calibration.Casts?.TryGetValue(id, out var cast) == true && cast > lastCast)
        {
            lastCast = cast;
            Discharge(now);
            dial = null;
        }
        // The previous ready artwork can remain visible through the opening frames of the cut-in.
        if (now - spentAt < 2 && dial is { } echo && (echo.Ready || echo.Fraction > .8)) dial = null;
        double? measured = null;
        if (dial is { } raw && id != null && calibration.Samples.TryGetValue(id, out var sample) &&
            sample.Mono >= received && sample.Mono > lastCast && realTime - sample.Mono is >= 0 and < .2 &&
            sample.Value > 0 && max is > 0 && sample.Value <= max &&
            Math.Abs(sample.Value / max.Value - raw.Fraction) <= .08)
        {
            measured = sample.Value;
            dial = new(sample.Value / max.Value, sample.Value == max.Value, raw.Element);
        }

        // Both a completely filled ring and the ready symbol are valid. Two frames reject capture flashes.
        var full = dial is { Ready: true } or { Fraction: >= 1 };
        readyCount = full ? Math.Min(2, readyCount + 1) : 0;
        if (full && (measured.HasValue || readyCount == 2 || last is { Ready: true }))
        {
            dial = last is { Ready: true } ready ? ready : new(1, true, dial!.Value.Element);
            pendingDrop = null;
        }
        else if (last is { Ready: true })
        {
            // A full gauge cannot drift backwards. Without a packet, require two matching low arcs.
            if (dial is { Fraction: < .7 } low && !full && ConfirmDrop(low.Fraction))
                Discharge(now);
            else if (dial is not { Fraction: < .7 } || full) pendingDrop = null;
            dial = null;
        }
        else if (full) { dial = null; pendingDrop = null; }
        else if (dial is { } next && last is { } prior && prior.Fraction - next.Fraction > .18)
        {
            if (!ConfirmDrop(next.Fraction)) dial = null;
        }
        else pendingDrop = null;

        if (max is null || absolute > max) absolute = null;
        if (dial is { } observed)
        {
            last = observed;
            lastSeen = now;
            absolute = measured;
        }
        else if (!panelMissing && last is not { Ready: true } && now - lastSeen > 3) { last = null; absolute = null; }

        var charged = last is { Ready: true };
        var held = last != null && dial == null && now != spentAt;
        double? fraction = last?.Fraction;
        if (absolute != null && max is > 0) fraction = absolute / max;
        var color = last?.Element;
        return TraceData.Make(("slot", index), ("character_key", key), ("display_name", member?.DisplayName),
            ("element", string.IsNullOrEmpty(color) ? rule?.Element : color),
            ("quality", last is null ? "unknown" : held ? "held" : absolute.HasValue ? "observed" : "estimated"),
            ("ready", charged), ("confirming", !charged && readyCount == 1), ("maximum", max),
            ("charge_efficiency", id == null ? null : calibration.Efficiency?.GetValueOrDefault(id)),
            ("observed", absolute), ("progress", fraction is double p ? Math.Round(p, 3) : null));
    }

    private bool ConfirmDrop(double fraction)
    {
        if (pendingDrop is null || Math.Abs(pendingDrop.Value - fraction) > .12)
        { pendingDrop = fraction; return false; }
        pendingDrop = null;
        return true;
    }

    private void Discharge(double now)
    {
        last = new(0, false, last?.Element ?? "");
        lastSeen = spentAt = now;
        readyCount = 0;
        pendingDrop = absolute = null;
    }
}

internal sealed class ResourceTrack
{
    private double? value;
    private double lastSeen;
    private int? pending;

    public EvidenceObject Read(VisionMember member, CounterValue counter, double now, bool panelMissing = false)
    {
        // Wait for a second matching sample on the small, uncapped digit badge.
        int? incoming = counter.Value;
        if (counter.Id == "stacks")
        {
            if (pending != incoming && incoming != value) { pending = incoming; incoming = null; }
            else pending = incoming;
        }
        if (incoming.HasValue) { value = incoming; lastSeen = now; }
        if (!panelMissing && now - lastSeen > 8) value = null;
        return Row(member, counter.Id, counter.Name, counter.Cap, value, value is null ? "unknown" :
            incoming is null ? "held" : "observed", false);
    }

    // Time is read from an arc or bar. Duration can vary with passives and extensions, so seconds are estimates.
    public EvidenceObject Timer(VisionMember member, string id, string name, double? fraction, double duration, double now, bool panelMissing = false)
    {
        if (fraction.HasValue) { value = Math.Round(fraction.Value * duration, 1); lastSeen = now; }
        if (!panelMissing && (now - lastSeen > 2 || value == 0 && !fraction.HasValue)) value = null;
        return Row(member, id, name, duration, value, value is null ? "unknown" :
            fraction is null ? "held" : "estimated", true);
    }

    private static EvidenceObject Row(VisionMember member, string id, string name, double? max, double? amount, string quality, bool timer) =>
        TraceData.Make(("slot", member.Slot), ("character_key", member.CharacterKey), ("display_name", member.DisplayName),
            ("id", id), ("name", name), ("maximum", max), ("value", amount), ("quality", quality), ("timer", timer));
}
