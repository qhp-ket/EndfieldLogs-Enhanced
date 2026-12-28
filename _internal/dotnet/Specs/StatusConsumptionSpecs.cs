using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Resources;
using static EndfieldLogs.Core.Resources.ResourceRules;

internal static partial class ResourceAttributionSpecs
{
    private static void StatusFinisherHits(Action<bool, string> check)
    {
        const string arc = "chr_0007_ikut", wolf = "chr_0006_wolfgd", yvonne = "chr_0017_yvonne";
        const string arcSkill = arc + "_normal_skill", wolfShot = wolf + "_normal_skill_plus_projhit";
        const string ice = "buff_common_energy_shard_attached_cryst", deepfin = "chr_0024_deepfin";
        const string burn = "buff_common_fire_natural_triggered", ult = yvonne + "_ult_attack_end";
        static EvidenceObject Strike(string actor, string skill, int action, int unit = 0) =>
            Hit(skill, actor, $$""" "action_id":{{action}}, "damage_unit_index":{{unit}}, """);
        var pulse = new[] {
            Row(Pulse, Provider, 1, 1, uid: "1", end: 50),
            Row(Conduct, Other, 3, 50, uid: "2", end: 100, bb: """{"count":1,"consumed_layer":1}""")
        };
        var fire = new[] {
            Row(Nature, Provider, 4, 55, uid: "3", end: 75),
            Row(burn, Other, 6, 75, uid: "4", end: 100, bb: """{"consumed_layer":1}""")
        };
        var cold = new[] {
            Row(ice, Provider, 1, 1, uid: "1", end: 50),
            Row(ForcedFreeze, deepfin, 3, 50, uid: "2", end: 52, bb: """{"count":1}"""),
            Row(Frozen, deepfin, 4, 50, uid: "3", end: 100)
        };
        foreach (var (actor, skill, action, src, converter) in new[] {
            (arc, arcSkill, 42, pulse, Other), (wolf, wolfShot, 10, pulse, Other),
            (wolf, wolfShot, 10, fire, Other), (yvonne, ult, 19, cold, deepfin), (yvonne, ult, 26, cold, deepfin) })
        {
            var hit = Strike(actor, skill, action);
            var result = ResourceAllocation.Apply(Ordinary(hit), src);
            check(result.Totals.GetValueOrDefault(Provider) == 25000 && result.Totals[converter] == 25000 &&
                result.Totals[actor] == 50000 && result.Totals["chr_support"] == 28000,
                "Only the consumed status funds the extra attack: " + skill + "/" + action);
            var disabled = ResourceAllocation.Apply(Ordinary(hit), src, weights: new(false, false));
            check(disabled.Totals[Provider] == 50000 && !disabled.Totals.ContainsKey(converter),
                "Disabling the vote retains the original attachment source");
            var book = new ResourceProvenance();
            foreach (var row in src) book.Observe(row);
            check(book.Direct(Strike(actor, skill, action, 1)) == null && book.Direct(hit) != null && book.Direct(hit) == null,
                "Only one HP damage action can spend each ailment");
        }
        foreach (var (actor, skill, action, src) in new[] {
            (arc, arcSkill, 44, pulse), (arc, arcSkill, 48, pulse), (arc, arc + "_combo_skill", 42, pulse),
            (arc, arcSkill, 42, fire), (wolf, wolfShot, 12, fire), (wolf, wolfShot, 10, cold),
            (wolf, arcSkill, 42, pulse), (yvonne, ult, 14, cold), (yvonne, ult, 21, cold) })
            check(ResourceAllocation.Apply(Ordinary(Strike(actor, skill, action)), src).Totals.Count == 2,
                "Base, failed, unlisted and mismatched actions cannot spend an ailment: " + skill + "/" + action);
        var shot = Ordinary(Strike(wolf, wolfShot, 10));
        check(ResourceAllocation.Apply(shot, [.. fire, .. pulse]).Totals.Count == 2,
            "Ambiguous simultaneous ends never award two shares or guess a status");
        check(ResourceAllocation.Apply(shot, [fire[0], Row(burn, Other, 6, 75, end: 105)]).Totals.Count == 2 &&
            ResourceAllocation.Apply(shot, [fire[0], Row(burn, Other, 6, 75, end: 100,
                extra: """ "end_is_observation_boundary":true, """)]).Totals.Count == 2,
            "An active status or report boundary alone cannot confirm a spend");
        foreach (var actor in new[] { QingtingConduction.Pelica, "chr_0035_liino" })
        {
            var direct = ResourceAllocation.Apply(shot, [pulse[0],
                Row(Conduct, actor, 2, 50, uid: "9", end: 100, bb: """{"count":1,"consumed_layer":0}""")]);
            check(direct.Totals.GetValueOrDefault(actor) == 50000 && !direct.Totals.ContainsKey(Provider),
                "A directly supplied status cannot inherit an unrelated ending layer");
        }
        var molten = ResourceAllocation.Apply(shot, [
            Row(Fire, Provider, 1, 10, uid: "1", end: 20), Row(MoltenFlame.Absorb, MoltenFlame.Actor, 2, 20),
            Row(MoltenFlame.Energy, MoltenFlame.Actor, 3, 20, "3"),
            Row(MoltenFlame.Full, MoltenFlame.Actor, 4, 30, "3"),
            Row(MoltenFlame.Burn, MoltenFlame.Actor, 5, 40, uid: "4", end: 100)]);
        check(molten.Totals.GetValueOrDefault(Provider) == 12500 && molten.Totals[wolf] == 87500,
            "A shot inherits the spent molten batch through burn without splitting twice or renormalizing unknowns");
        var invalid = ResourceAllocation.Apply(Ordinary(Strike(yvonne, ult, 19)), [
            Row(Pulse, Provider, 1, 1, uid: "1", end: 50), cold[1], cold[2]]);
        check(invalid.Totals.Count == 2, "Arclight's element cannot power Deepfin's forced freeze");
        var otherTarget = Strike(arc, arcSkill, 42);
        ((Dictionary<string, EvidenceValue>)otherTarget.Fields)["target_actor_id"] = new EvidenceText("9");
        check(ResourceAllocation.Apply(Ordinary(otherTarget), pulse).Totals.Count == 2,
            "A simultaneous action on another enemy cannot use these layers");
        var shatter = ResourceAllocation.Apply(Ordinary(Hit(Shatter)), [.. cold, Row(Shatter, "chr_admin", 6, 100, uid: "77")]);
        check(shatter.Totals[Provider] == 25000 && shatter.Totals[deepfin] == 25000,
            "The same forced freeze can instead be spent by shatter");
    }
}
