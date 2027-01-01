using EndfieldLogs.Runtime.Events;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Runtime.Capture;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Runtime.Tracing;
using EndfieldLogs.Runtime.Vision;

namespace EndfieldLogs.Desktop.Verification;

internal static class BuffLayerChecks
{
    public static void Run(Action<string, bool> check)
    {
        const string sword = "buff_wpn_sword_0012_atk_up", fragile = "buff_common_affixes_vulnerable_physical",
            vulnerable = "buff_wpn_funnel_0016_will_atk", mark = "buff_chr_0037_minghe_thundertrigger";
        var limited = TraceData.Make(("lifeType", "Limited"),
            ("duration", TraceData.Make(("useBlackboardKey", true), ("blackboardKey", "duration"))),
            ("stackingSettings", TraceData.Make(("stackingType", "HighPriorityWithMaxStack"),
                ("maxStackCnt", 1), ("maxStackCntKey", "max_stack"), ("useMaxStackCntKey", true))));
        const string fracture = "buff_physical_do_fracture", conduct = "buff_common_pulse_pulse_conduct_triggered_do",
            trigger = "buff_common_pulse_pulse_conduct_triggered", otherConduct = "buff_common_pulse_fire_triggered",
            corrosion = "buff_common_natural_pulse_triggered";
        var roots = new[] { sword, fragile, vulnerable, mark, "buff_test", fracture, conduct, trigger, otherConduct, corrosion }
            .ToDictionary(x => x, _ => limited);
        var names = new Dictionary<string, string> { [sword] = "热熔切割器 · 攻击提升", ["buff_test"] = "个人效果" };
        var timers = new BuffDurations(roots, names);
        LiveBuffInstances live = new();
        VisionMember[] team = [new(0, "chr_0005_chen", "陈千语"), new(1, "chr_0029_pograni", "骏卫"),
            new(2, "chr_0031_mifu", "弥弗"), new(3, "chr_0037_minghe", "明河")];
        void Apply(BuffChange change) { if (live.Observe(change) is { } current) timers.Observe(current); }
        void Start(int uid, int timestamp, string target, string code = sword, double duration = 20) =>
            Apply(new(timestamp, uid, code, target, team[1].CharacterKey,
                new Dictionary<string, double> { ["duration"] = duration, ["max_stack"] = code == sword ? 2 : code == "buff_wpn_sword_0022_layer" ? 16 : 1 }));
        EvidenceObject Snapshot(int now) => timers.Snapshot(now, team, team[0].CharacterKey);
        static BuffRow[] Rows(EvidenceObject snapshot, string scope = "all", int count = 12) =>
            BuffRows.Select(snapshot, scope, count);

        for (var i = 0; i < 4; i++) Start(1 + i, 1000, team[i].CharacterKey);
        Start(5, 3743, team[0].CharacterKey);
        var split = Snapshot(4000);
        check("buff_layer_personal_vs_party", Rows(split, "team") is [{ Layer: 1, Remaining: 17 }] &&
            Rows(split, "active") is [{ Layer: 1, Remaining: 17 }, { Layer: 2, Remaining: 19.8 }] &&
            Rows(split).First().Target.Split('、').Length == 4);
        for (var i = 1; i < 4; i++) Start(5 + i, 3743, team[i].CharacterKey);
        var both = Snapshot(4000);
        check("buff_layer_eight_instances_two_rows", TraceData.Rows(both.Get("rows")).Count() == 8 &&
            Rows(both, "team") is [{ Layer: 1 }, { Layer: 2 }] && Rows(both, "active", 1) is [{ Layer: 1 }]);
        for (var i = 0; i < 4; i++)
        {
            Start(9 + i, 4407, team[i].CharacterKey);
            Apply(BuffChange.Toggle(4407, 1 + i, false));
        }
        check("buff_layer_replacement_renumbers", Rows(Snapshot(4500), "team") is
            [{ Layer: 1, Remaining: 19.3 }, { Layer: 2, Remaining: 20 }]);
        for (var i = 0; i < 4; i++)
        {
            Apply(new(4600, 1 + i, "", "", "", null));
            Start(5 + i, 5000, team[i].CharacterKey);
            Start(9 + i, 5000, team[i].CharacterKey);
        }
        check("buff_layer_same_expiry_not_merged", Rows(Snapshot(5100), "team") is
            [{ Layer: 1, Remaining: 19.9 }, { Layer: 2, Remaining: 19.9 }]);
        Start(9, 6000, team[0].CharacterKey, duration: 2);
        check("buff_layer_shortest_is_first", Rows(Snapshot(6000), "active") is
            [{ Layer: 1, Remaining: 2 }, { Layer: 2, Remaining: 19 }]);
        check("buff_layer_survivor_moves_to_first", Rows(Snapshot(8000), "active") is [{ Layer: 1, Remaining: 17 }]);

        const string enemy = "eny_0001_test";
        Start(20, 8000, enemy, fragile, 6);
        Start(21, 8000, enemy, vulnerable, 7);
        Start(22, 8000, enemy, mark, 5);
        for (var i = 0; i < 14; i++)
            Apply(new(8000, 30 + i, "buff_test", team[2].CharacterKey, team[2].CharacterKey,
                new Dictionary<string, double> { ["duration"] = 2 + i * .1 }, 100 + i));
        var busy = Snapshot(8000);
        check("buff_enemy_independent_of_party", Rows(busy, "all", 2).All(x => x.Name == "个人效果") &&
            new[] { "team", "active", "none" }.All(scope => Rows(busy, scope, 3) is
                [{ Name: "殷雷" }, { Name: "物理脆弱" }, { Name: "法术易伤" }]));
        check("buff_hide_enemy_before_limit", BuffRows.Select(busy, "active", 1, EnemyBuffFilter.None) is [{ Remaining: 17 }] &&
            BuffRows.Select(busy, "none", 1, EnemyBuffFilter.None).Length == 0);
        var sparse = timers.Snapshot(8000, [team[2] with { Slot = 3 }, team[0] with { Slot = 0 }]);
        check("buff_selected_indices", BuffRows.Select(sparse, "slot", 12, EnemyBuffFilter.None, new([new EvidenceText("1")])) is
            [{ Remaining: 17 }] && BuffRows.Select(sparse, "slot", 1, EnemyBuffFilter.None, new([new EvidenceText("4")])) is
            [{ Name: "个人效果" }] && BuffRows.Select(sparse, "slot", 1, EnemyBuffFilter.None, new([new EvidenceText("3")])).Length == 0);

        live.Clear();
        timers.Clear();
        Start(100, 1000, enemy, fracture, 30);
        Start(101, 12500, enemy, conduct, 18);
        Start(102, 12500, enemy, trigger, 2);
        var initial = Snapshot(13000);
        check("buff_conduct_status_only", TraceData.Rows(initial.Get("rows")).Count() == 3 &&
            Rows(initial) is [{ Name: "导电", Remaining: 17.5 }, { Name: "碎甲", Remaining: 18 }]);
        Start(103, 24000, enemy, corrosion, 12);
        for (var i = 0; i < 8; i++) Start(110 + i, 24000 + i * 500, team[i % 4].CharacterKey, "buff_test", 15);
        var expiring = Snapshot(28500);
        foreach (var scope in new[] { "all", "team", "active" })
            check("buff_debuff_expiry_" + scope, Rows(expiring, scope, 5) is
                [{ Name: "导电", Remaining: 2 }, { Name: "碎甲", Remaining: 2.5 }, { Name: "腐蚀" }, ..]);
        check("buff_debuff_limit", Rows(expiring, "all", 1) is [{ Name: "导电" }]);
        Apply(new(28600, 101, "", "", "", null));
        Start(120, 28600, enemy, otherConduct, 12);
        check("buff_consumed_frees_slot", Rows(Snapshot(28600), "all", 1) is [{ Name: "碎甲" }]);
        check("buff_conduct_replaced", Rows(Snapshot(29000), "team").Where(row => row.Target == "敌方").ToArray() is
            [{ Name: "碎甲" }, { Name: "腐蚀" }, { Name: "导电", Remaining: 11.6 }]);
        Attachments(check, team);
        EnemyFilters(check, team, limited);
        const string layer = "buff_wpn_sword_0022_layer", full = "buff_wpn_sword_0022_final";
        for (int i = 0; i < 7; i++) Start(150 + i, 29000, team[1].CharacterKey, layer);
        Start(150, 29000, team[1].CharacterKey, layer);
        var stacking = Snapshot(29000);
        check("wolf_pinned_outside_limit", Rows(stacking, "none", 1) is [{ Stacks: 7, Counting: true }, { Name: "碎甲" }] &&
            BuffRows.Select(stacking, "none", 1, EnemyBuffFilter.None, wolfBlood: false).Length == 0);
        Apply(new(29100, 150, "", "", "", null));
        Start(165, 29100, team[2].CharacterKey, layer);
        check("wolf_per_wielder", Rows(Snapshot(29100), "none").Where(x => x.Counting).Select(x => x.Stacks).Order().SequenceEqual([1, 6]));
        Start(160, 30000, team[1].CharacterKey, full);
        for (int i = 1; i < 7; i++) Apply(new(30000, 150 + i, "", "", "", null));
        check("wolf_full_timer", Rows(Snapshot(31500)).Single(x => x.DisplayName == "狼之绯-狼血·满层") is { Remaining: 18.5 });
        Apply(new(32000, 160, "", "", "", null));
        check("wolf_end_early", Rows(Snapshot(32000)).Count(x => x.Capacity > 0) == 1);
        Start(166, 32000, team[1].CharacterKey, full);
        check("wolf_full_expiry", Rows(Snapshot(52000)) is [{ Counting: true, Stacks: 1 }]);
        timers.Clear();
        check("wolf_reset", Rows(Snapshot(53000)).Length == 0);

        // Two weapon holders, one counting layers and one already at full stacks.
        VisionMember[] wielders = [new(1, "chr_0005_chen", "陈千语", BattleId: "21"),
            new(2, "chr_0028_wulfa", "洛茜", BattleId: "22")];
        Apply(new(54000, 201, layer, wielders[0].CharacterKey, wielders[0].CharacterKey,
            new Dictionary<string, double> { ["max_stack"] = 16 }, 21));
        Apply(new(54000, 202, full, wielders[1].CharacterKey, wielders[1].CharacterKey,
            new Dictionary<string, double> { ["duration"] = 20 }, 22));
        var pinned = Rows(timers.Snapshot(55000, wielders, wielders[1].CharacterKey), "active");
        check("wolf_identity_by_wielder", pinned.Length == 2 &&
            pinned.Single(row => row.Source == "陈千语") is { DisplayName: "狼之绯-狼血", Stacks: 1 } &&
            pinned.Single(row => row.Source == "洛茜") is { DisplayName: "狼之绯-狼血·满层", Remaining: 19 });
    }

    private static void EnemyFilters(Action<string, bool> check, VisionMember[] team, EvidenceObject limited)
    {
        const string enemy = "eny_0001_test", guard = "buff_physical_no_guard", burn = "buff_common_fire_cryst_triggered",
            freeze = "buff_common_cryst_pulse_triggered", conduct = "buff_common_pulse_fire_triggered",
            mark = "buff_chr_0037_minghe_thundertrigger", other = "buff_common_affixes_vulnerable_physical";
        var codes = new[] { guard, burn, freeze, conduct, mark, other };
        string[] actions = ["buff_physical_airborne", "buff_physical_do_crushed", "buff_physical_knockdown"];
        var timers = new BuffDurations(codes.Concat(actions).ToDictionary(code => code, _ => limited),
            actions.ToDictionary(code => code, code => code));
        for (int i = 0; i < actions.Length; ++i)
            timers.Observe(new(1000, 100 + i, actions[i], enemy, team[1].CharacterKey,
                new Dictionary<string, double> { ["duration"] = 3 }));
        for (int i = 0; i < codes.Length; ++i)
            timers.Observe(new(1000, i + 1, codes[i], enemy, codes[i] == other ? enemy : team[3].CharacterKey,
                new Dictionary<string, double> { ["duration"] = 2 + i }));
        var snapshot = timers.Snapshot(1200, team);
        var skin = NativeSkins.Builtin("buff_duration");
        var entry = SettingsCodec.NewBuiltin("buff_duration");
        EnemyBuffFilter Filter() => EnemyBuffFilter.From(NativeSkins.ResolveModules(entry, skin).Single().Settings);
        void Set(string key, params string[] values) => entry = NativeSkins.WithValue(entry, skin, key, TraceData.Value(values));
        var defaults = Filter();
        BuffRow[] Rows(EnemyBuffFilter filter, int count = 12) => BuffRows.Select(snapshot, "none", count, filter);
        check("enemy_default_before_row_limit", Rows(defaults, 1) is [{ Name: "导电" }] &&
            Rows(defaults) is [{ Name: "导电" }, { Name: "殷雷" }]);
        check("enemy_default_anomalies", defaults.Includes("buff_physical_do_fracture", true) &&
            defaults.Includes("buff_common_natural_natural_corrupt_do", true));
        check("enemy_no_action_timers", Rows(EnemyBuffFilter.All).Length == codes.Length);
        Set("enemy_groups", "attachments");
        check("enemy_attachment_children", Rows(Filter()) is [{ Name: "破防" }] &&
            new[] { "fire", "cryst", "pulse", "natural" }.All(x => Filter().Includes("buff_common_energy_shard_attached_" + x, false)));
        Set("enemy_attachments", "fire");
        check("enemy_attachment_subset", Rows(Filter()).Length == 0);
        Set("enemy_groups", "abnormalities");
        Set("enemy_abnormalities", "burning", "frozen");
        check("enemy_anomaly_subset", Rows(Filter()) is [{ Name: "燃烧" }, { Name: "冻结" }]);
        Set("enemy_groups", "modifiers");
        check("enemy_only_party_modifiers", Rows(Filter()) is [{ Name: "殷雷", Source: "明河" }]);
        Set("enemy_modifiers", "other");
        check("enemy_source_subset", Rows(Filter()) is [{ Name: "物理脆弱", Source: "敌方" }]);
        Set("enemy_modifiers");
        check("enemy_empty_children", !Filter().Any && Rows(Filter()).Length == 0);
        Set("enemy_groups");
        check("enemy_groups_off_per_window", !Filter().Any && Rows(Filter()).Length == 0 && Rows(defaults).Length == 2);
    }

    private static void Attachments(Action<string, bool> check, VisionMember[] team)
    {
        const string guard = "buff_physical_no_guard", pulse = "buff_common_energy_shard_attached_pulse";
        var root = TraceData.Make(("lifeType", "Limited"),
            ("duration", TraceData.Make(("useBlackboardKey", true), ("blackboardKey", "duration"))),
            ("stackingSettings", TraceData.Make(("stackingType", "EnhanceAndRefresh"), ("maxStackCnt", 4))));
        var codes = new[] { guard, pulse, "buff_common_energy_shard_attached_cryst",
            "buff_common_energy_shard_attached_fire", "buff_common_energy_shard_attached_natural" };
        var timers = new BuffDurations(codes.ToDictionary(x => x, _ => root), new Dictionary<string, string>());
        LiveBuffInstances live = new();
        void Apply(BuffChange value) { if (live.Observe(value) is { } current) timers.Observe(current); }
        void Add(long time, long id, int target, string code, int source = 0) =>
            Apply(new(time, id, code, "eny_0001_test", team[source].CharacterKey, id == uint.MaxValue
                ? new Dictionary<string, double>() : new Dictionary<string, double> { ["duration"] = 20 }, target));
        BuffRow[] Rows(int now, string scope = "all") =>
            BuffRows.Select(timers.Snapshot(now, team, team[0].CharacterKey), scope, 5);
        for (var i = 0; i < codes.Length; i++) Add(1000, i + 1, i + 10, codes[i]);
        check("buff_attachment_types", Rows(2000).Select(x => x.DisplayName).ToHashSet().SetEquals(
            ["破防·共1层", "电磁附着·共1层", "寒冷附着·共1层", "灼热附着·共1层", "自然附着·共1层"]));
        Add(2000, uint.MaxValue, 10, guard, 1);
        Add(3000, uint.MaxValue, 10, guard, 1);
        Add(4000, uint.MaxValue, 10, guard, 1);
        Add(8000, uint.MaxValue, 10, guard, 3);
        Add(9000, uint.MaxValue, 11, pulse, 2);
        Add(10000, uint.MaxValue, 10, pulse);
        foreach (var scope in new[] { "all", "team", "active" })
            check("buff_shared_expiry_" + scope, Rows(22000, scope) is
                [{ DisplayName: "破防·共4层", Remaining: 6, Source: "明河" }, { DisplayName: "电磁附着·共2层", Remaining: 7 }]);
        Apply(new(23000, 1, "", "", "", null));
        Add(24000, uint.MaxValue, 10, guard, 2);
        Add(24000, uint.MaxValue, 12, codes[2]);
        check("buff_no_spurious_layer_after_expiry_or_spend", Rows(24500) is [{ DisplayName: "电磁附着·共2层" }]);
        Add(25000, 20, 10, guard);
        check("buff_new_shared_instance", Rows(29000) is [{ DisplayName: "破防·共1层", Remaining: 16 }]);
    }
}
