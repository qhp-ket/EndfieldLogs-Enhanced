using EndfieldLogs.Core.Compatibility;

namespace EndfieldLogs.Core.Resources;

// Only exact templates and observed actions qualify. No display names or skill-family matching.
internal static class ResourceRules
{
    internal const string Frozen = "buff_common_frozen", FrozenMarker = "buff_common_do_frozen";
    internal const string ForcedFreeze = "buff_common_cryst_cryst_frozen_triggered_do";
    internal const string ForcedCorrosion = "buff_common_natural_natural_corrupt_do";
    internal const string Shatter = "buff_common_cryst_triggered_physical_break";
    internal const string Guard = Ingestion.AttachmentTemplate.Guard;
    internal const string Crush = "buff_physical_do_crushed";
    internal const string Fracture = "buff_physical_do_fracture";
    internal const string Conduct = "buff_common_pulse_pulse_conduct_triggered_do";
    internal const string Thunder = "buff_chr_0037_minghe_thundertrigger";
    internal const string Explosion = "chr_0037_minghe_specialfracture_thunderskill";
    internal const string Minghe = "chr_0037_minghe";

    internal static string Text(EvidenceObject row, string key) => (row.Get(key) as EvidenceText)?.Value ?? "";
    internal static double Number(EvidenceObject? row, string key) => row?.Get(key) switch
    {
        EvidenceReal r when double.IsFinite(r.Value) => r.Value,
        EvidenceInteger i => (double)i.Value,
        _ => 0
    };
    internal static int Layers(double n) => n is >= 1 and <= 12 && n == Math.Truncate(n) ? (int)n : 0;
    internal static string? Attachment(string key) => Ingestion.AttachmentTemplate.Element(key);

    internal static bool Tracked(string key) => Attachment(key) != null || Reaction(key) != null ||
        SpecialResources.Tracked(key) || key is LastRiteTalent.Key or LastRiteTalent.Child or CorrosionConversion.Wrapper or CorrosionConversion.Alias
            or CorrosionConversion.Physical or CorrosionConversion.Spell or Crush or Fracture or Thunder or Shatter or Frozen or FrozenMarker or "buff_common_try_natural_fire_triggered"
            or "buff_common_try_natural_cryst_triggered" or "buff_common_try_natural_pulse_triggered";

    internal static string? Reaction(string key) => key switch
    {
        "buff_common_fire_triggered" or "buff_common_fire_cryst_triggered" or "buff_common_fire_pulse_triggered"
            or "buff_common_fire_natural_triggered" or "buff_common_fire_fire_burning_triggered" => "fire",
        "buff_common_pulse_triggered" or "buff_common_pulse_cryst_triggered" or "buff_common_pulse_fire_triggered"
            or "buff_common_pulse_natural_triggered" or Conduct => "pulse",
        "buff_common_cryst_triggered" or "buff_common_cryst_fire_triggered" or "buff_common_cryst_pulse_triggered"
            or "buff_common_cryst_natural_triggered" or ForcedFreeze => "cryst",
        "buff_common_natural_triggered" or "buff_common_natural_fire_triggered" or "buff_common_natural_cryst_triggered"
            or "buff_common_natural_pulse_triggered" or ForcedCorrosion => "natural",
        _ => null
    };

    // A directly applied status has exactly one owner, regardless of converter
    // options. Check the raw template first: a normalized reaction is not innate.
    internal static Origin? DirectSource(EvidenceObject row)
    {
        var key = Text(row,"event_key");
        var actor = Text(row,"source_character_key");
        if (Text(row,"raw_event_key") is { Length: > 0 } raw && raw != key && Reaction(raw) != null) return null;
        var bb = row.Get("bb_values") as EvidenceObject;
        if (Number(bb,"consumed_layer") > 0) return null;
        var skill = Text(row, "source_skill_key");
        const string sweetpie = "chr_0040_sweetpie_combo_skill";
        var direct = (key, actor) switch
        {
            (Conduct, Minghe or ConductionSignals.Pelica) => Number(bb,"count") == 1,
            (Conduct, "chr_0035_liino") => true,
            (MoltenFlame.Burn, "chr_0006_wolfgd" or "chr_0040_sweetpie") => true,
            (ForcedFreeze, "chr_0014_aurora") => true,
            (ForcedFreeze, "chr_0017_yvonne") => bb?.Get("consumed_layer") is EvidenceReal { Value: 0 } or EvidenceInteger { Value.IsZero: true } ||
                skill is "chr_0017_yvonne_combo_skill" or "buff_chr_0017_yvonne_combo_skill_finish",
            (ForcedCorrosion, CorrosionConversion.Actor) => true,
            (ForcedCorrosion, "chr_0032_lizhiyan") => skill == actor + "_ultimate_skill",
            (Typhoeus.Burst, "chr_0040_sweetpie") =>
                skill is sweetpie or sweetpie + "_projhit" or sweetpie + "_projhit_2" or sweetpie + "_projhit_3",
            _ => false
        };
        return direct ? Origin.Single(new(actor, Origin.SkillOf(row))) : null;
    }

    internal static bool ConsumesAttachment(string key, string actor, string school, string input) => key switch
    {
        MoltenFlame.Burn => false,
        ForcedFreeze when actor == "chr_0024_deepfin" => input == "cryst",
        ForcedFreeze when actor == "chr_0017_yvonne" => input is "cryst" or "natural",
        Conduct => true,
        _ => input != school || actor == "chr_0017_yvonne" && school == "cryst"
    };

    internal static bool SkillConduction(EvidenceObject row, string? element)
    {
        // The ordinary pulse/cryst template can be normalized to the same status
        // as an explicit skill conversion. Prefer the observed template.
        if (Text(row, "raw_event_key") is "buff_common_pulse_cryst_triggered" or "buff_common_pulse_fire_triggered"
            or "buff_common_pulse_natural_triggered") return false;
        return Text(row, "event_key") == Conduct &&
            (element == "pulse" || Text(row, "source_character_key") == Qingting.Actor);
    }

    internal static bool StatusEffect(string key, string element, string provider = "") => key switch
    {
        LastRiteTalent.Key or LastRiteTalent.Child => provider == LastRiteTalent.Actor && element == "cryst",
        CorrosionConversion.Physical => provider == CorrosionConversion.Actor && element == "physical",
        CorrosionConversion.Spell => provider == CorrosionConversion.Actor && element is "cryst" or "pulse" or "natural" or "fire",
        Typhoeus.ArrowField => element == "natural",
        Fracture => element == "physical",
        Conduct or "buff_common_pulse_cryst_triggered" or "buff_common_pulse_fire_triggered"
            or "buff_common_pulse_natural_triggered" => element is "cryst" or "pulse" or "natural" or "fire",
        "buff_common_natural_fire_triggered" or "buff_common_natural_cryst_triggered"
            or "buff_common_natural_pulse_triggered" or ForcedCorrosion => true,
        _ => false
    };

    // Only the extra coefficient participates. Reject casts without the consumption blackboard.
    internal static (int Layers, double Fraction) Enhancement(EvidenceObject hit, string element, int observed)
    {
        var calc = hit.Get("calc_bb_values") as EvidenceObject;
        var dyn = hit.Get("dynamic_bb_values") as EvidenceObject;
        double Value(string id, string key) => Number(calc?.Get(id) as EvidenceObject, key);
        var actor = Text(hit, "character_key");
        switch (Text(hit, "skill_key"))
        {
            case "chr_0028_wulfa_combo_3_skill" when actor == "chr_0028_wulfa":
                var action = Number(hit, "action_id");
                if (action is not (119 or 234)) return default;
                var normal = action == 119;
                var count = Layers(Number(dyn, normal ? "112" : "226"));
                var extra = Value(normal ? "113" : "227", "atk_scale_once");
                var total = Value(normal ? "114" : "228", "atk_scale_once");
                return extra > 0 && total > extra ? (count, extra / total) : default;
            case "chr_0026_lastrite_combo_skill" when actor == "chr_0026_lastrite" && element == "cryst":
                return ColdConsumption.LastRite(hit, observed);
            case "chr_0017_yvonne_normal_skill_projhit" when actor == "chr_0017_yvonne" && element is "cryst" or "natural":
                return ColdConsumption.Yvonne(hit, element, observed);
            default: return default;
        }
    }
}
