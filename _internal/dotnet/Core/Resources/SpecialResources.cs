using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Conversions that cross actor IDs (enemy -> operator, operator -> summon).
internal sealed class SpecialResources(ResourceWeights? weights = null)
{
    private readonly MifuKaitian? kaitian = (weights ?? ResourceWeights.Default).IncludeMifuKaitian ? new() : null;
    private readonly Qingting swords = new();
    private readonly QingtingConduction conversion = new();
    private readonly Typhoeus arrows = new();
    private readonly MoltenFlame flame = new();
    private readonly SiCombo si = new();
    private readonly PulsePotential potential = new();

    internal static bool Tracked(string key) => key is Qingting.Trigger or Qingting.Target or Qingting.Strike
        or Qingting.UltStrike or QingtingConduction.PulseBurst or Qingting.Free or Qingting.Extra or SiCombo.Marker or PulsePotential.Key or MifuKaitian.Unlock
        || MoltenFlame.Tracked(key) || Typhoeus.Tracked(key);

    internal ConductionInputs? Observe(EvidenceObject row, ResourceProvenance book)
    {
        swords.Observe(row);
        arrows.Observe(row, book);
        flame.Observe(row, book);
        si.Observe(row);
        potential.Observe(row);
        return conversion.Observe(row);
    }

    internal void Detach(EvidenceObject row, ResourceProvenance book)
    {
        if (Text(row, "event_key") == MoltenFlame.Energy)
        {
            flame.End(row);
            return;
        }
        var element = Attachment(Text(row, "event_key"));
        var line = Number(row, "end_line_no");
        if (element == "physical")
        {
            book.DetachGuard(line);
            return;
        }
        var time = ObservedEnd(row);
        if (element is "fire" or "cryst") si.Detach(Text(row, "target_actor_id"), time, line);
        if (book.Detach(line) is { } source && element == "fire" && flame.Released(time, source))
            book.ClearSpell(time);
    }

    internal void After(EvidenceObject row, ResourceProvenance book)
    {
        var key = Text(row, "event_key");
        if (key is MifuKaitian.Chase or MifuKaitian.Skill or MifuKaitian.Unlock or MifuKaitian.CrushCount or Crush)
            kaitian?.Observe(key, row, book);
        var id = Text(row, "target_actor_id");
        if (Attachment(key) is "fire" or "cryst" && book.SpellSnapshot is { End: > 0 } spell)
            si.Track(id, spell.End, spell.EndLine, spell.Layers);
        if (Reaction(key) == "pulse" && book.Conduction != null)
            swords.Register(id, book.Status);
        if (key == Conduct && book.PulseConsumption is { } consumed && consumed.Time == Number(row, "ts_ms"))
            potential.Register(consumed.Time, consumed.Layers);
    }

    internal Origin? Direct(EvidenceObject hit, ResourceProvenance? target = null) => Text(hit, "character_key") switch
    {
        Qingting.Actor => swords.Direct(hit),
        Typhoeus.Actor => arrows.Direct(hit, target),
        MoltenFlame.Actor => flame.Direct(hit),
        SiCombo.Actor => si.Direct(hit),
        MifuKaitian.Actor => kaitian?.Direct(hit),
        _ => null
    };

    internal Origin? Effect(int line) => arrows.Effect(line);
    internal (double Fraction, Origin Source, int Line)? PulseBonus(EvidenceObject hit) => potential.Bonus(hit);
}
