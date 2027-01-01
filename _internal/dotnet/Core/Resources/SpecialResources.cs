using EndfieldLogs.Core.Compatibility;
using static EndfieldLogs.Core.Resources.ResourceRules;

namespace EndfieldLogs.Core.Resources;

// Conversions that cross actor IDs (enemy -> operator, operator -> summon).
internal sealed class SpecialResources(ResourceWeights? weights = null, ResourceClock clock = default)
{
    private MifuKaitian? kaitian = (weights ?? ResourceWeights.Default).IncludeMifuKaitian ? new(clock) : null;
    private Qingting swords = new(clock);
    private ConductionSignals conversion = new(clock);
    private Typhoeus arrows = new(clock);
    private MoltenFlame flame = new(clock);
    private SiCombo si = new(clock);
    private DaPanTalent daPan = new(clock);
    private PogranichnikCombo pogranichnik = new(clock);
    private PulsePotential potential = new(clock);
    private ThunderBursts bursts = new();

    internal static bool Tracked(string key) => key is Qingting.Trigger or Qingting.Target or Qingting.Strike
        or Qingting.UltStrike or ConductionSignals.PulseBurst or Qingting.Free or Qingting.Extra or SiCombo.Marker or PulsePotential.Key or MifuKaitian.Unlock
        or SiCombo.Potential or DaPanTalent.Key
        || MoltenFlame.Tracked(key) || Typhoeus.Tracked(key) || PogranichnikCombo.Rank(key) > 0;

    internal ConductionInputs? Observe(EvidenceObject row, ResourceProvenance book)
    {
        if (Text(row,"event_key") is ThunderBursts.Spawn or Explosion)
            bursts.Observe(row, book, clock.Time(row));
        swords.Observe(row);
        arrows.Observe(row, book);
        flame.Observe(row, book);
        si.Observe(row);
        potential.Observe(row);
        return conversion.Observe(row);
    }

    internal void SettleFlame(double time, Dictionary<string, ResourceProvenance> targets) =>
        flame.Settle(time, targets, si);

    internal void Reduce(EvidenceObject row, ResourceProvenance book)
    {
        if (book.Reduce(row) is not { } removed) return;
        var element = Attachment(Text(row, "attachment"));
        if (element is not ("fire" or "cryst")) return;
        var time = clock.Time(row);
        if (element == "fire") flame.Released(time, removed);
        var id = Text(row, "target_actor_id");
        si.Spent(id, time, removed);
        if (book.SpellSnapshot is { End: > 0 } rest)
            si.Track(id, rest.End, rest.EndLine, rest.Layers);
    }

    internal void Detach(EvidenceObject row, ResourceProvenance book)
    {
        if (Text(row, "event_key") is Typhoeus.Energy or Typhoeus.Ammo)
        {
            arrows.End(row);
            return;
        }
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
        var time = clock.End(row);
        if (element is "fire" or "cryst") si.Detach(Text(row, "target_actor_id"), time, line);
        if (book.Detach(line) is { } source && element == "fire" && flame.Released(time, source))
            book.ClearSpell(time);
    }

    internal void After(EvidenceObject row, ResourceProvenance book)
    {
        var key = Text(row, "event_key");
        if (key is Crush or Fracture or DaPanTalent.Key) daPan.Observe(row, book);
        if (key is Crush or Fracture or MifuKaitian.CrushCount or PogranichnikCombo.Cast || PogranichnikCombo.Rank(key) > 0)
            pogranichnik.Observe(row, book);
        if (key is MifuKaitian.Chase or MifuKaitian.Skill or MifuKaitian.Unlock or MifuKaitian.CrushCount or Crush)
            kaitian?.Observe(key, row, book);
        var id = Text(row, "target_actor_id");
        if (Attachment(key) is "fire" or "cryst" && book.SpellSnapshot is { End: > 0 } spell)
            si.Track(id, spell.End, spell.EndLine, spell.Layers);
        if (Reaction(key) == "pulse" && book.Conduction != null)
            swords.Register(id, book.Status);
        if (key == Conduct && book.PulseConsumption is { } consumed && consumed.Time == clock.Time(row))
            potential.Register(consumed.Time, consumed.Layers);
    }

    internal Origin? Direct(EvidenceObject hit, ResourceProvenance? target = null)
    {
        if (Text(hit, "skill_key") == Crush) pogranichnik.ConfirmCrush(hit);
        if (Text(hit, "skill_key") == Explosion && Text(hit, "character_key") == Minghe)
            return bursts.Direct(hit, target);
        var source = Text(hit, "character_key") switch
        {
            Qingting.Actor => swords.Direct(hit),
            Typhoeus.Actor => arrows.Direct(hit, target),
            MoltenFlame.Actor => flame.Direct(hit),
            SiCombo.Actor => si.Direct(hit),
            PogranichnikCombo.Actor => pogranichnik.Direct(hit),
            MifuKaitian.Actor => kaitian?.Direct(hit),
            _ => null
        };
        return source ?? target?.Direct(hit);
    }

    internal Origin? Effect(int line) => arrows.Effect(line);
    internal (double Fraction, Origin Source, int Line)? PersonalBonus(EvidenceObject hit) =>
        Text(hit, "character_key") switch
        {
            Minghe => potential.Bonus(hit),
            DaPanTalent.Actor => daPan.Bonus(hit),
            SiCombo.Actor => si.Bonus(hit),
            _ => null
        };

    internal SpecialResources Fork(IReadOnlyDictionary<string, ResourceProvenance> targets)
    {
        var copy = (SpecialResources)MemberwiseClone();
        copy.kaitian = kaitian?.Fork();
        copy.swords = swords.Fork(targets);
        copy.conversion = conversion.Fork();
        copy.arrows = arrows.Fork();
        copy.flame = flame.Fork();
        copy.si = si.Fork();
        copy.daPan = daPan.Fork();
        copy.pogranichnik = pogranichnik.Fork();
        copy.potential = potential.Fork();
        copy.bursts = bursts.Fork();
        return copy;
    }
}
