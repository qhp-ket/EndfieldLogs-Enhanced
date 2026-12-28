using System.IO.Compression;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Ingestion;
using EndfieldLogs.Runtime.History;

internal static class MingheResourceSpecs
{
    public static void Run(Action<bool, string> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "_internal/data/runtime-data.zip"))) root = root.Parent;
        if (root is null) throw new FileNotFoundException("缺少源码离线资源包");
        var temporary = Path.Combine(Path.GetTempPath(), "endfield-minghe-" + Guid.NewGuid().ToString("N"));
        const string character = "chr_0037_minghe";
        try
        {
            ZipFile.ExtractToDirectory(Path.Combine(root.FullName, "_internal/data/runtime-data.zip"), temporary);
            ResourceFiles files = new(temporary);
            CharacterResourceCatalog characters = new(files);
            var identity = new SkillResourceCatalog(files).CreateIdentityCatalog();
            DisplayNameCatalog names = new(files, characters, identity);
            SkillProfileCatalog profiles = new(files, characters, identity);
            check(characters.Name(character) == "明河" && TimelineSkills.CharacterName(character) == "明河",
                "The restored runtime bundle and embedded native view both name Minghe");
            foreach (var (suffix, name, category, group) in new[] {
                ("attack1", "曜尘", "普攻", 0), ("normalskill_1", "镇影", "战技", 1),
                ("normalskill_2", "奔霆", "战技", 1), ("combo_skill", "星移", "连携", 3),
                ("ultimate_skill", "裂天", "大招", 2) })
            {
                var key = character + "_" + suffix; var label = TimelineSkills.Label(key);
                check(names.Skill(key) == name && label.Name.StartsWith(name, StringComparison.Ordinal)
                    && label.Category == category && profiles.ForHit(key)?.Group == group,
                    "Restored skill identity and native timeline agree: " + suffix);
            }
            check(names.Skill("skill_3680") == "镇影" && names.Skill("skill_3681") == "奔霆",
                "Existing numeric IDs resolve both normal skill variants");
            var attributes = new CharacterBaseStatCatalog(files).Get(character, 1);
            check(attributes?.Get("atk") is EvidenceReal { Value: 30 }
                && new CharacterBaseStatCatalog(files).Get(character, 90) is not null,
                "The restored bundle includes Minghe's exact level attributes");
            var item = characters.Items.Single(row => row.Get("charId") is EvidenceText { Value: character });
            check(item.Get("potentials") is EvidenceArray { Items.Count: 5 }, "Five potential definitions survive offline restoration");

            const string kay = "chr_0040_sweetpie";
            check(characters.Name(kay) == "小刻" && TimelineSkills.CharacterName(kay) == "小刻",
                "The restored runtime bundle and native timeline both name Kay");
            foreach (var (id, suffix, groupName, category, group) in new[] {
                ("3494", "normal_skill", "很重地打", "战技", 1),
                ("3491", "combo_skill", "很快地砸", "连携", 3),
                ("3498", "ultimate_skill", "超甜蜜复合重锤", "大招", 2) })
            {
                var key = kay + "_" + suffix;
                var label = TimelineSkills.Label(key);
                check(names.Skill("skill_" + id)?.Contains(groupName, StringComparison.Ordinal) == true
                    && label.Name.Contains(groupName, StringComparison.Ordinal) && label.Category == category
                    && profiles.ForHit(key)?.Group == group, "Kay's packet and timeline skill identity agree: " + suffix);
            }
            var normalSkill = new SkillDamageUnits(new(files), new(files)).For("skill_3494");
            check(normalSkill.TryGetValue(40, out var units)
                && units.Any(unit => unit is { Element: "natural", Attribute: "hp" }
                    && unit.Calculation?.Get("sourceProof") is EvidenceObject proof
                    && proof.Get("gameAssemblySha256") is EvidenceText { Value: "92a1dc8de00d43a18b62f4042f5d87df8a069d71ea9a71762c97677451a9e616" }),
                "Kay's natural HP damage uses evidence from the new typed decoder");
            check(names.Enemy("eny_0158_mushbug") == "碾菇虬兽"
                && new DungeonCatalog(files).Resolve("dung_sweetpie_chartrial")?.Name.Contains("小刻", StringComparison.Ordinal) == true,
                "The restored catalog resolves the new enemies and Kay's trial");
            const string atkUp = "buff_chr_0040_sweetpie_combo_skill_atk_up";
            var hint = PacketBuffCatalog.Load(files, new(files)).Hint("4890");
            check(hint?.Get("canonical_buff_id") is EvidenceText { Value: atkUp }
                && hint.Get("character_id") is EvidenceText { Value: kay }
                && hint.Get("confidence") is EvidenceText { Value: "static_attribute_modifier_unobserved" },
                "Kay's combo buff retains its identity, source guard and unobserved classification");
            ResourceFiles installed = new(Path.Combine(root.FullName, "_internal"));
            var energy = EnergyObservations.Rules(installed).Get("skills") as EvidenceObject;
            check(energy?.Get(kay + "_normal_skill") is EvidenceObject spend
                && EvidenceJson.PythonEquals(spend.Get("cost"), new EvidenceInteger(100))
                && (SkillFrameReference.Rules(installed).Get("skills") as EvidenceObject)?.Get(kay + "_normal_skill") is EvidenceObject,
                "Kay's normal skill has a configured cost and a frame reference");

            CheckPortableBomb(check, files);
            EnergyCapacitySpecs.Run(check, installed);
            MiminoSpecs.Run(check, files, installed);
        }
        finally { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); }
    }

    private static void CheckPortableBomb(Action<bool, string> check, ResourceFiles files)
    {
        const string bomb = "buff_common_character_bomb_countdown";
        const string device = "common_character_bomb_add_PortableDevice";
        var semantics = (EvidenceObject)files.ReadRelative("data/local_semantics/skill/details.json")!;
        var skills = (EvidenceObject)semantics.Get("entries");
        var create = (EvidenceObject)skills.Get(device);
        check(create.Get("binaryCreatedBuffIds") is EvidenceArray created
            && created.Items.SequenceEqual([new EvidenceText(bomb)]),
            "Portable devices create the shared countdown buff");

        BuffRootCatalog buffs = new(files);
        check(buffs.Roots.TryGetValue(bomb, out var root) && root.Get("blackboard") is EvidenceArray board
            && board.Items.OfType<EvidenceObject>().Any(field => field.Get("key") is EvidenceText { Value: "from_device" }),
            "The countdown buff preserves the device flag");
        var damage = new SkillDamageUnits(new(files), buffs).For(bomb);
        check(HitDamageClassification.Element(damage, 6, 0) == "physical"
            && damage.TryGetValue(7, out var real) && real.Any(unit => unit is { Element: "real", Attribute: "hp" }),
            "Bomb actions 6 and 7 resolve to the 3.0.18 damage units");
    }
}
