using EndfieldLogs.Runtime.Events;
using EndfieldLogs.Core.Catalog;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Models;
using EndfieldLogs.Protocol;
using EndfieldLogs.Runtime.Capture;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Runtime.Sessions;
using EndfieldLogs.Runtime.Tracing;
using EndfieldLogs.Runtime.Vision;
using Google.Protobuf;

internal static class HudSpecs
{
    private static EvidenceObject Object(string json) => (EvidenceObject)EvidenceJson.Parse(json);
    internal static void Run(Action<bool, string> check)
    {
        Rules(check);
        PacketPresence(check);
        PartyGeometry(check);
        Readings(check);
        Subscriptions(check);
        Durations(check);
        LogicalBuffTime(check);
        SharedAttachments(check);
        PauseAndCasts(check);
    }

    private static void Rules(Action<bool, string> check)
    {
        check(UltimateRules.Operators.Count() >= 38 && UltimateRules.Operators.All(rule => rule.Cost(0) > 0 &&
            rule.Cost(5) <= rule.Cost(0) && rule.Name.Length > 0), "Each supported operator has a positive, rank-aware ultimate cost");
        var fire = UltimateRules.Find("chr_0016_laevat")!;
        var pulse = UltimateRules.Find("chr_0004_pelica")!;
        check(fire.Cost(3) == 300 && fire.Cost(4) == 255 && pulse.Cost(1) == 80 && pulse.Cost(2) == 68 &&
            UltimateRules.Find("chr_0030_zhuangfy")!.Cost(0) == 240 && UltimateRules.Find("chr_0030_zhuangfy")!.Cost(4) == 204, "Use final skill patches, then apply potential breakpoints once");
        check(fire.Cost(null) is null && pulse.Cost(null) is null && UltimateRules.Find("chr_9999_unknown") == null,
            "Unknown potential with alternative costs and unsupported characters retain percent-only display");
        var manual = VisionConfiguration.Normalize(Object("""
            {"manual_squad":[{"slot":0,"character_key":"chr_0016_laevat","potential":0},
             {"slot":0,"character_key":"chr_0030_zhuangfy"},{"slot":2,"character_key":"missing"},
             {"slot":3,"character_key":"chr_0004_pelica","potential":8}]}
            """));
        var members = VisionConfiguration.Normalize(manual.ToEvidence()).ManualMembers;
        check(members.Count == 2 && members[0].Slot == 0 && members[0].Potential == 0 && members[1].Slot == 3 &&
            members[1].Potential is null, "Manual slot order, zero potential, invalid duplicate and missing characters survive normalization");
        check(VisionConfiguration.Normalize().ToEvidence().Get("manual_squad") is EvidenceNull,
            "Old calibration files need no empty squad field");
    }

    private static void PacketPresence(Action<bool, string> check)
    {
        List<BattleLogEvent> events = [];
        GameSessionBusiness session = new("visual", events.Add);
        List<(bool Block, double? Value)> bag = [], entity = [];
        session.BagCharge = (_, _, present, charge) => bag.Add((present, charge));
        session.EntityCharge = (_, _, present, charge, _) => entity.Add((present, charge));
        void Process(string name, string json)
        {
            var message = JsonParser.Default.Parse(json, ProtocolCatalog.Messages[name]);
            session.Process(new(name.StartsWith("CS_") ? "cs" : "sc", name, 1, new(), message, message.ToByteArray()), 1000);
        }
        Process("SC_SYNC_CHAR_BAG_INFO", """
            {"char_info":[{"objid":"101","templateid":"chr_0004_pelica"},
              {"objid":"102","templateid":"chr_0016_laevat","battle_info":{"ultimatesp":0}},
              {"objid":"103","templateid":"chr_0030_zhuangfy","battle_info":{"ultimatesp":75.5}}]}
            """);
        check(bag.SequenceEqual([(false, null), (true, null), (true, 75.5)]),
            "A real bag message distinguishes absent battle_info, default scalar and positive absolute charge");
        events.Clear();
        Process("CS_BATTLE_OP", """
            {"client_data":{"op_list":[
               {"op_type":"BattleOpEntityValueModify","entity_value_modify_data":{"entity_inst_id":"17"}},
               {"op_type":"BattleOpEntityValueModify","entity_value_modify_data":{"entity_inst_id":"17","value":{"hp":59}}},
               {"op_type":"BattleOpEntityValueModify","entity_value_modify_data":{"entity_inst_id":"17","value":{"ultimatesp":75.5}}}]}}
            """);
        var values = events.Where(e => e.EventType == "BattleOpEntityValueModify").ToArray();
        check(entity.SequenceEqual(bag), "Missing and zero-default scalar values never reach the gauge as real observations");
        check(values.Length == 3 && values[0].Payload["hp"] is 0d && values[1].Payload["ultimatesp"] is 0d &&
            values[1].Payload["hp"] is 59d && values[2].Payload["ultimatesp"] is 75.5d,
            "The separate observer leaves the original session and trace fields unchanged");
        var hud = new CaptureHud(new ResourceFiles(Path.GetTempPath()));
        Process("SC_SELF_SCENE_INFO", """
            {"detail":{"char_list":[{"common_info":{"id":"101","templateid":"chr_0004_pelica"},
              "battle_info":{"battle_inst_id":"11"},"attrs":[{"attr_type":44,"basic_value":1,"value":1.136}]},
              {"common_info":{"id":"102","templateid":"chr_0016_laevat"},"battle_info":{"battle_inst_id":"12"}}]}}
            """);
        hud.Observe(events.Last(e => e.EventType == "SC_SELF_SCENE_INFO"));
        hud.Request(HudModules.Ultimate);
        VisionMember member = new(0, "chr_0004_pelica", "佩丽卡", Potential: 0, BattleId: "11");
        var original = hud.Read([member]);
        var charge = new ChargeTrack();
        EvidenceObject Read(VisionMember actor, HudCalibration snapshot) =>
            charge.Read(0, actor, new(.5, false, "Pulse"), 10, 10, snapshot);
        var slot = Read(member, original);
        check(TraceData.Float(slot.Get("charge_efficiency")) is > 1.135 and < 1.137 &&
              TraceData.Float(slot.Get("maximum")) == 80 && TraceData.Float(slot.Get("progress")) == .5,
            "The final charge efficiency comes from attribute 44, separately from charge and cost");
        Process("SC_SYNC_ATTR", """{"obj_id":"101","attr_list":[{"attr_type":44,"value":1.5}]}""");
        hud.Observe(events[^1]);
        Process("SC_SYNC_ATTR", """{"obj_id":"101","attr_list":[{"attr_type":2,"value":80}]}""");
        hud.Observe(events[^1]);
        var latest = hud.Read([member]);
        check(TraceData.Float(Read(member, latest).Get("charge_efficiency")) == 1.5 &&
              TraceData.Float(Read(member, original).Get("charge_efficiency")) is < 1.137 &&
              Read(member with { BattleId = "12" }, latest).Get("charge_efficiency") is EvidenceNull &&
              Read(member with { BattleId = null }, latest).Get("charge_efficiency") is EvidenceNull,
            "Efficiency updates are entity-bound and neither overwrite older frames nor fill missing samples");
        hud.Reset();
        check(Read(member, hud.Read([member])).Get("charge_efficiency") is EvidenceNull,
            "A new capture cannot inherit the previous team's efficiency");
        hud.Request(HudModules.Combo);
        Process("SC_GAME_TIME_FREEZE_START_RSP", """{"in_time_freeze":true}""");
        hud.Observe(events[^1]);
        check(hud.Read([]).Paused, "The decoded server response pauses visual recognition");
        Process("SC_GAME_TIME_FREEZE_END_RSP", "{}");
        hud.Observe(events[^1]);
        check(!hud.Read([]).Paused, "A default-valued false response releases the pause even without a scalar on the wire");
    }

    private static void PartyGeometry(Action<bool, string> check)
    {
        // Synthetic markers exercise the shift rule, without embedding screenshots in the repository.
        const int width = 1920, height = 1080;
        byte[] pixels = new byte[width * height * 4];
        var view = new HudSpace(new(pixels, width, height, width * 4), new(0, 0, width, height), .5);
        void Dot(double x, double y)
        {
            var offset = ((int)(y / 2) * width + (int)(x / 2)) * 4;
            pixels.AsSpan(offset, 3).Fill(230);
        }
        for (int slot = 0; slot < 2; ++slot)
        {
            var (x, y) = SquadPanel.Portrait(HudLayout.Keyboard, slot);
            Dot(x - 94, y + 14); Dot(x + 94, y + 14);
        }
        void Button(int slot)
        {
            var (x, y) = view.Button(HudLayout.Keyboard, slot);
            foreach (var (dx, dy) in PolarSamples.Directions) Dot(x + 69 * dx, y + 69 * dy);
        }
        check(SquadMarks.KeyboardOffset(view, 1) == 0, "Masked portraits alone cannot shift the skill row");
        Button(2); Button(3);
        check(SquadMarks.KeyboardOffset(view, 1) == 2 && SquadMarks.KeyboardOffset(view, null) == 0,
            "A short keyboard party has left-aligned names and right-aligned skills");
        Button(0);
        check(SquadMarks.KeyboardOffset(view, 1) == 0, "Contradictory action buttons reject a short party hypothesis");

        var (cx, cy) = view.Dial(HudLayout.Keyboard, 0);
        void DrawRing(int solid)
        {
            int i = 0;
            foreach (var (dx, dy) in PolarSamples.Directions)
            {
                Dot(cx + dx * 34, cy + dy * 34);
                double x = cx + dx * 21, y = cy + dy * 21;
                Dot(x, y);
                if (i++ < solid) pixels[((int)(y / 2) * width + (int)(x / 2)) * 4] = 12;
            }
        }
        DrawRing(86);
        check(UltimateDial.Read(view, HudLayout.Keyboard, 0) is { Fraction: > .85 and < .96 },
            "Background glare on the transparent tip of a coloured ring does not complete it");
        DrawRing(96);
        check(UltimateDial.Read(view, HudLayout.Keyboard, 0) is { Fraction: 1 },
            "A continuous filled ring remains valid before the ready icon appears");

        foreach (var color in new uint[] { 0xff303030, 0xffffffff, 0xffff3030, 0xff40ecbd, 0xff54dbff })
        {
            System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels.AsSpan()).Fill(color);
            List<CounterValue> blocked = [];
            foreach (int? position in new int?[] { null, 1 })
            {
                var icons = new ResourceIcons(view, position);
                foreach (var key in new[] { "chr_0016_laevat", "chr_0034_typhoea", "chr_0030_zhuangfy", "chr_0036_jsspsi", "chr_0040_sweetpie" })
                    icons.Read(key, true, blocked);
            }
            check(blocked.Count == 14 && blocked.All(item => item.Value is null),
                $"A uniform HUD color {color:X8} is neither an empty nor a full resource badge");
        }

        VisionSlotTracker tracker = new();
        tracker.Feed(new(true, 1, Ready: true) { FixedRail = true }, 2, 1);
        var dim = tracker.Feed(new(true, .96, Partial: true), 2.1, 2);
        check(dim.Get("held") is EvidenceBoolean { Value: false } &&
            tracker.Feed(new(true, .92, Partial: true), 3.2, 3).Get("status") is EvidenceText { Value: "ready" } &&
            tracker.Feed(new(true, .95, Partial: true), 3.3, 4).Get("status") is EvidenceText { Value: "ready" } &&
            tracker.Feed(new(true, .06, Partial: true), 3.4, 5).Get("status") is EvidenceText { Value: "ready" } &&
            tracker.Feed(new(true, 1, Ready: true), 3.5, 6).Get("status") is EvidenceText { Value: "ready" },
            "A dimmed rail and one spurious empty frame cannot re-arm the ready flash");
        tracker.Feed(new(true, .02, Consumed: true), 4, 7);
        check(tracker.Feed(new(true, .06, Partial: true), 4.1, 8).Get("status") is EvidenceText { Value: "cooldown" },
            "Two low readings confirm a new cooldown cycle");
        foreach (var rate in new[] { 5, 20, 30 })
        {
            var quantized = new VisionSlotTracker();
            for (int i = 0; i <= rate * 2; ++i)
            {
                var now = i / (double)rate;
                var amount = Math.Floor(now * 82 / 10) / 82;
                quantized.Feed(new(true, amount, Partial: true) { FixedRail = true }, now, i);
            }
            check(TraceData.Float(quantized.Payload(2).Get("estimated_remaining_ms")) is > 7500 and < 8500,
                $"A ten-second recharge has eight seconds left after two seconds at {rate} FPS");
            var remaining = quantized.Payload(2).Get("estimated_remaining_ms");
            quantized.PanelMissing(3);
            check(quantized.Payload(60).Get("status") is EvidenceText { Value: "cooldown" } &&
                EvidenceJson.PythonEquals(remaining, quantized.Payload(60).Get("estimated_remaining_ms")),
                "A hidden HUD cannot turn an estimated cooldown into a new ready notification");
        }
    }

    private sealed class ManualTime(long start) : TimeProvider
    {
        public long Milliseconds = start;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Milliseconds);
    }

    private static void PauseAndCasts(Action<bool, string> check)
    {
        HudClock clock = new();
        clock.SetPaused(true, 4000); clock.SetPaused(true, 4200);
        check(clock.Time(3000) == 3000 && clock.Time(54000) == 4000, "Freeze holds all countdowns at one logical time");
        clock.SetPaused(false, 54000); clock.SetPaused(false, 54001);
        clock.SetPaused(true, 3000);
        check(!clock.Paused && clock.Time(55000) == 5000, "Only elapsed unpaused time counts after duplicate or reordered responses");
        clock.SetPaused(true, 58000); clock.SetPaused(false, 63000);
        check(clock.Time(64000) == 9000, "Accumulated freeze intervals do not age subsequent buffs");

        var now = new ManualTime(250);
        CaptureHud observer = new(new ResourceFiles(Path.GetTempPath()), now);
        observer.Request(HudModules.Combo);
        observer.Observe(new("s", 100, "SC_GAME_TIME_FREEZE_START_RSP", new Dictionary<string, object?> { ["in_time_freeze"] = true }));
        check(observer.Read([]).Paused, "Pause reaches vision when only combo is subscribed");
        observer.Observe(new("s", 200, "SC_GAME_TIME_FREEZE_END_RSP", new Dictionary<string, object?> { ["in_time_freeze"] = false }));
        check(!observer.Read([]).Paused, "Freeze end resumes vision");
        observer.Request(HudModules.Ultimate);
        VisionMember actor = new(0, "chr_0004_pelica", "佩丽卡", Potential: 0, BattleId: "42");
        observer.Read([actor]);
        observer.SkillStarted(42, actor.CharacterKey + "_ultimate_skill_laser");
        observer.SkillStarted(44, actor.CharacterKey + "_ultimate_skill");
        check(observer.Read([actor]).Casts == null, "Unrelated owners and follow-up skills do not discharge a gauge");
        observer.SkillStarted(42, actor.CharacterKey + "_ultimate_skill");
        var calibration = observer.Read([actor]);
        check(calibration.Casts?.ContainsKey("42") == true, "Only the bound operator's base ultimate starts a discharge");
        var gauge = new ChargeTrack();
        DialReading full = new(1, true, "Pulse");
        gauge.Read(0, actor, full, 1, 1, HudCalibration.Empty);
        gauge.Read(0, actor, full, 1.05, 1.05, HudCalibration.Empty);
        check(gauge.Read(0, actor, null, 20, 20, HudCalibration.Empty).Get("ready") is EvidenceBoolean { Value: true } &&
            gauge.Read(0, actor, full, 21, 21, calibration).Get("progress") is EvidenceReal { Value: 0 } &&
            gauge.Read(0, actor, full, 21.1, 21.1, calibration).Get("progress") is EvidenceReal { Value: 0 } &&
            gauge.Read(0, actor, new(.08, false, "Pulse"), 21.2, 21.2, calibration).Get("progress") is EvidenceReal { Value: .08 },
            "Cut-in artwork cannot recharge a cast or reset the next cycle twice");
        observer.Observe(new("s", 300, "SC_GAME_TIME_FREEZE_START_RSP", new Dictionary<string, object?> { ["in_time_freeze"] = true }));
        now.Milliseconds = 60_300;
        observer.Observe(new("s", 60_300, "SC_GAME_TIME_FREEZE_END_RSP", new Dictionary<string, object?> { ["in_time_freeze"] = false }));
        check(observer.Read([actor]).Casts?.ContainsKey("42") == true,
            "A pause between casting and the next frame cannot consume the discharge notification");
        now.Milliseconds += 3001;
        check(observer.Read([actor]).Casts == null, "Cast events expire after three unpaused seconds");
        observer.SkillStarted(42, actor.CharacterKey + "_ultimate_skill");
        observer.Observe(new("s", now.Milliseconds, "SC_GAME_TIME_FREEZE_START_RSP", new Dictionary<string, object?> { ["in_time_freeze"] = true }));
        observer.Reset();
        check(!observer.Read([actor]).Paused && observer.Read([actor]).Casts == null,
            "A fresh session inherits neither frozen time nor cast evidence");
    }

    private static void Readings(Action<bool, string> check)
    {
        VisionMember actor = new(0, "chr_0004_pelica", "佩丽卡", Potential: 0, BattleId: "42");
        ChargeTrack charge = new();
        DialReading half = new(.5, false, "Pulse"), full = new(1, true, "Pulse");
        HudCalibration Sample(double t, double value) => new(new Dictionary<string, ChargeSample> { ["42"] = new(value, t) }, false, "");
        var observed = charge.Read(0, actor, half, 10, 9.9, Sample(9.95, 41));
        check(observed.Get("observed") is EvidenceReal { Value: 41 } && observed.Get("quality") is EvidenceText { Value: "observed" },
            "Only a fresh absolute observation from this entity consistent with the current arc calibrates its value");
        foreach (var sample in new[] { Sample(9.89, 41), Sample(10, 0), Sample(10, 77), Sample(10.2, 41), Sample(10, 41) with { CostChanged = true } })
            check(charge.Read(0, actor, half, 10.1, 9.9, sample).Get("observed") is EvidenceNull,
                "Reject earlier, missing, conflicting, future or stage-dependent charge values");
        ChargeTrack calibrated = new();
        var partial = calibrated.Read(0, actor, full, 10, 9.9, Sample(9.95, 77));
        var topped = calibrated.Read(0, actor, full with { Fraction = .96, Ready = false }, 10.1, 10, Sample(10.05, 80));
        check(partial.Get("ready") is EvidenceBoolean { Value: false } && partial.Get("observed") is EvidenceReal { Value: 77 } &&
              topped.Get("ready") is EvidenceBoolean { Value: true } && topped.Get("progress") is EvidenceReal { Value: 1 },
            "A fresh matching charge measurement resolves a near-full arc and the alternate icon consistently");
        ChargeTrack menu = new();
        menu.Read(0, actor, half, 10, 10, HudCalibration.Empty);
        check(menu.Read(0, actor, null, 25, 0, HudCalibration.Empty, panelMissing: true).Get("progress") is EvidenceReal { Value: .5 },
            "An entirely obscured panel preserves its charge evidence beyond the per-slot expiry");
        check(charge.Read(0, actor, null, 10.3, 0, HudCalibration.Empty).Get("quality") is EvidenceText { Value: "held" } &&
            charge.Read(0, actor, null, 14, 0, HudCalibration.Empty).Get("quality") is EvidenceText { Value: "unknown" },
            "An obstacle holds and then expires a reading without silently emptying the gauge");
        check(charge.Read(0, actor, full with { Ready = false }, 15, 15, HudCalibration.Empty).Get("ready") is EvidenceBoolean { Value: false } &&
            charge.Read(0, actor, full with { Ready = false }, 15.05, 15, HudCalibration.Empty).Get("ready") is EvidenceBoolean { Value: true } &&
            charge.Read(0, actor, full with { Ready = false, Fraction = .97 }, 15.1, 15, HudCalibration.Empty).Get("ready") is EvidenceBoolean { Value: true } &&
            charge.Read(0, actor, null, 15.2, 15, HudCalibration.Empty).Get("ready") is EvidenceBoolean { Value: true },
            "Two full arcs confirm ready even without the alternate icon, and a dim or missing frame keeps it latched");
        charge.Read(0, actor, new(0, false, ""), 15.25, 15, HudCalibration.Empty);
        check(charge.Read(0, actor, new(0, false, ""), 15.3, 15, HudCalibration.Empty).Get("progress") is EvidenceReal { Value: 0 },
            "A confirmed cast returns the bar to an observed empty arc");
        ResourceTrack counter = new();
        CounterValue stacks = new("stacks", "伤害层数", 137, null);
        check(counter.Read(actor, stacks, 0).Get("value") is EvidenceNull &&
            counter.Read(actor, stacks, .1).Get("value") is EvidenceReal { Value: 137 } &&
            counter.Read(actor, stacks with { Value = null }, .2).Get("quality") is EvidenceText { Value: "held" } &&
            counter.Read(actor, stacks with { Value = null }, 9).Get("value") is EvidenceNull,
            "Multi-digit evidence requires confirmation, has no gameplay cap and expires safely");
        var timer = new ResourceTrack();
        check(timer.Timer(actor, "skill", "战技记录", .34, 20, 1).Get("value") is EvidenceReal { Value: 6.8 } &&
            timer.Timer(actor, "skill", "战技记录", null, 20, 1.2).Get("quality") is EvidenceText { Value: "held" } &&
            timer.Timer(actor, "skill", "战技记录", 0, 20, 1.3).Get("value") is EvidenceReal { Value: 0 },
            "Arc-based timers, obstruction and observed deactivation are different states");
    }

    private static void Subscriptions(Action<bool, string> check)
    {
        SettingsCodec codec = new(new(Path.GetTempPath()));
        var original = codec.Decode(Object("{}"));
        var templates = new[] { ("ultimate", HudStreams.Ultimate), ("buff_duration", HudStreams.Buffs), ("special_resource", HudStreams.Resources) };
        var entries = templates.Select(pair => new OverlaySettings { SourceValue = pair.Item1, Name = pair.Item1 }).ToArray();
        var config = codec.Decode(codec.Encode(original with
        {
            Overlays = [.. original.Overlays, .. entries], LockAllOverlays = true, ClickThroughAllOverlays = true,
            HideAllOverlayTitles = true,
        }));
        check(original.Overlays.Select(e => e.SourceValue).SequenceEqual(
                ["damage", "damage", "combo_skill", "ultimate", "special_resource", "buff_duration", "uid_mask"]) &&
            original.Overlays.All(e => e.Opacity == (e.SourceValue == "uid_mask" ? 1 : .8)) && original.Overlays.Where(e => e.Enabled)
                .Select(e => e.SourceValue).SequenceEqual(["damage", "damage", "uid_mask"]),
            "Seven ordered defaults use 80% opacity except for the solid UID mask and enable only damage and masking");
        foreach (var entry in original.Overlays.Where(e => e.SourceValue != "uid_mask"))
        {
            var theme = entry.SourceValue == "damage" ? "endfield" : "transparent";
            var added = SettingsCodec.NewBuiltin(entry.SourceValue);
            var skin = NativeSkins.Builtin(entry.SourceValue);
            check(entry.Theme == theme && added.Theme == theme && added.Opacity == .8 &&
                NativeSkins.ResolveModules(entry, skin).Single().Settings.Get("theme") is EvidenceText effective && effective.Value == theme,
                "Only damage defaults to the Endfield theme in initial, added and rendered instances");
        }
        check(original.Overlays.Where(e => e.Borderless).Select(e => e.SourceValue)
                .SequenceEqual(["combo_skill", "ultimate", "special_resource", "buff_duration"]),
            "Only information overlays are borderless by default");
        check(original.Overlays.All(e => e.HideTitleBar == (e.SourceValue != "damage")) &&
              SettingsCodec.NewBuiltin("combo_skill").HideTitleBar && !SettingsCodec.NewBuiltin("damage").HideTitleBar,
            "Only damage has a title by default, including later additions");
        var renamed = codec.Decode(Object("""
            {"overlay_defaults_version":2,"overlays":[
                {"source_value":"combo_skill","name":"连携 CD（图像识别）"},
                {"source_value":"combo_skill","name":"我的连携（图像识别）"}]}
            """));
        check(original.Overlays[2].Name == "连携 CD" && SettingsCodec.NewBuiltin("combo_skill").Name == "连携 CD" &&
            renamed.Overlays.Select(e => e.Name).SequenceEqual(["连携 CD", "我的连携（图像识别）"]),
            "Only the original built-in combo title is shortened on upgrade");
        check(!original.ClickThroughAllOverlays && !original.LockAllOverlays && !original.HideAllOverlayTitles &&
            config.LockAllOverlays && config.ClickThroughAllOverlays && config.HideAllOverlayTitles &&
            config.Overlays.Count == 10 && config.Overlays.All(e => !e.Locked && !e.ClickThrough) &&
            config.Overlays.Select(e => e.HideTitleBar).SequenceEqual(original.Overlays.Concat(entries).Select(e => e.HideTitleBar)),
            "Global overrides do not rewrite local settings or merge instances");
        var legacy = codec.Decode(Object("""
            {"overlays":[{"id":"saved","source_value":"damage","locked":true,"overlay_theme":"endfield"},
                {"id":"existing","source_value":"ultimate","hidden":true,"overlay_theme":"light"},
                {"id":"other","source_value":"combo_skill","enabled":true,"template_settings":{"theme":"dark","display_style":"bars","art_style":"classic"}}]}
            """));
        check(legacy.Overlays.Count == 7 && legacy.Overlays[0].Theme == "endfield" &&
            legacy.Overlays[0].Locked && !legacy.Overlays[0].HideTitleBar && legacy.Overlays[2] is { Id: "existing", Hidden: true, Theme: "dark", HideTitleBar: true, Borderless: true } &&
            legacy.Overlays[3] is { Id: "other", Enabled: true, Borderless: true } &&
            legacy.Overlays[3].TemplateSettings.Get("theme") is EvidenceText { Value: "dark" } &&
            legacy.Overlays[3].TemplateSettings.Get("display_style") is EvidenceText { Value: "bars" } &&
            legacy.Overlays[3].TemplateSettings.Get("art_style") is EvidenceNull,
            "Existing operator choices survive the one-time addition, including old implicit dark gauges");
        var buff = legacy.Overlays.Single(x => x.SourceValue == "buff_duration");
        var buffSkin = NativeSkins.Builtin("buff_duration");
        check(NativeSkins.ResolveModules(SettingsCodec.NewBuiltin("buff_duration"), buffSkin).Single().Settings.Get("scope")
            is EvidenceText { Value: "active" }, "A new BUFF timer shows effects on the controlled operator by default");
        var titles = codec.Decode(codec.Encode(legacy with { Overlays = [
            buff with { Name = "BUFF 倒计时" }, buff with { Id = "custom", Name = "我的 BUFF 倒计时" }] }));
        check(titles.Overlays.Select(x => x.Name).SequenceEqual(["BUFF 监控", "我的 BUFF 倒计时"]),
            "Only rename the previous built-in BUFF title");
        var scoped = NativeSkins.WithValue(buff, buffSkin, "scope", new EvidenceText("all"));
        var saved = codec.Decode(codec.Encode(legacy with { Overlays = [scoped with { HideTitleBar = true, Borderless = false }, buff with { Id = "copy", HideTitleBar = false }] }));
        check(saved.Overlays.Count == 2 && !saved.Overlays[0].Borderless && saved.Overlays[1].Borderless,
            "Frame preference survives reload independently for each instance");
        check(saved.Overlays.Count == 2 && saved.Overlays[0].HideTitleBar &&
            NativeSkins.Values(saved.Overlays[0], buffSkin).Get("scope") is EvidenceText { Value: "all" } &&
            NativeSkins.Values(saved.Overlays[1], buffSkin).Get("scope") is EvidenceText { Value: "active" } &&
            !saved.Overlays[1].HideTitleBar && saved.Overlays[1].TemplateSettings.Get("scope") is EvidenceNull &&
            codec.Decode(codec.Encode(saved with { Overlays = [] })).Overlays.Count == 0,
            "Each window remembers its scope and title setting independently and manual deletion is respected");
        OverlayFeed feed = new();
        foreach (var (module, topic) in templates)
        {
            var skin = NativeSkins.Builtin(module);
            check(skin.Subscriptions.SequenceEqual([topic]) && config.Overlays.Any(e => e.SourceValue == module),
                $"The {module} builtin only requests its own message and survives migration");
            HudMailbox mailbox = new();
            var row = Object(topic == HudStreams.Ultimate ? """{"slots":[]}""" : """{"rows":[]}""");
            mailbox.Post(topic, row);
            var old = mailbox.Drain().Single();
            var next = Object(topic == HudStreams.Ultimate ? """{"slots":[{"slot":1}]}""" : """{"rows":[{"slot":1}]}""");
            check(!mailbox.Post(topic, row) && mailbox.Post(topic, next) && mailbox.Post(topic, row),
                "Only changed snapshots request a notification");
            var current = mailbox.Drain().Single();
            check(feed.Receive(current) && !feed.Receive(old) && !feed.Receive(current) && mailbox.Drain().Length == 0,
                "The latest snapshot wins and out-of-order replies cannot revive old state");
            mailbox.Post(topic, next);
            mailbox.Reset();
            check(mailbox.Drain().Length == 0 && mailbox.Post(topic, row) &&
                mailbox.Drain().Single().Get("epoch") is EvidenceInteger epoch && epoch.Value == 1,
                "A new context discards unsent state and republishes even an unchanged first reading");
        }
        feed.ShowHistory(Object("{}"), "测试战斗");
        check(feed.Hud.Count() == 3, "History does not discard unrelated live HUD signals");
        feed.Forget(HudStreams.Resources);
        check(feed.Hud.Count() == 2 && feed.Historical, "Disabling one subscription preserves all others");
    }

    private static void LogicalBuffTime(Action<bool, string> check)
    {
        const string fracture = "buff_physical_do_fracture";
        var root = Object("""{"lifeType":"Limited","duration":{"useBlackboardKey":true,"blackboardKey":"duration"}}""");
        var wall = new ManualTime(1000);
        var hud = new CaptureHud(() => new(new Dictionary<string, EvidenceObject> { [fracture] = root },
            new Dictionary<string, string>()), wall);
        void Observe(string type, string field, object value) =>
            hud.Observe(new("s", wall.Milliseconds, type, new Dictionary<string, object?> { [field] = value }));
        double? Left() => TraceData.Float(TraceData.Rows(hud.Timers()!.Get("rows"))
            .SingleOrDefault()?.Get("remaining") ?? EvidenceNull.Value);
        Observe("GAME_CLOCK_TICK", "tick_ms", 50_200);
        // Start notifications can be batched behind a later operation from the same packet.
        var start = new BuffChange(1000, 71, fracture, "eny_0001_test", "chr_0029_pograni",
            new Dictionary<string, double> { ["duration"] = 30 }, ClientTick: 50_000);
        hud.Buff(start);
        hud.Request(HudModules.Buffs);
        check(SpinWait.SpinUntil(() => Left() == 29.8, 3000), "A buffered buff retains its own logical start tick");
        wall.Milliseconds += 40_000;
        Observe("BattleOpUpdateAtbInfo", "client_tick_tms", 77_250L);
        check(Left() == 2.75, "Slow motion does not expire a thirty-second fracture after forty real seconds");
        Observe("CS_PING", "logical_ts", "77900");
        Observe("GAME_CLOCK_TICK", "tick_ms", 77_800);
        wall.Milliseconds += 500;
        check(Left() == 2.1, "Heartbeat advances sparse samples and older operation ticks never rewind the display");
        Observe("SC_GAME_TIME_FREEZE_START_RSP", "in_time_freeze", true);
        wall.Milliseconds += 30_000;
        Observe("CS_PING", "logical_ts", "77900");
        Observe("SC_GAME_TIME_FREEZE_END_RSP", "in_time_freeze", false);
        Observe("GAME_CLOCK_TICK", "tick_ms", 79_800);
        check(Left() == .2, "The observed game clock already excludes pauses");
        Observe("GAME_CLOCK_TICK", "tick_ms", 80_000);
        check(Left() == null, "The countdown ends at the confirmed game-time boundary");
        hud.Reset();
        hud.Buff(start with { Timestamp = wall.Milliseconds, ClientTick = 100 });
        Observe("GAME_CLOCK_TICK", "tick_ms", 2100);
        check(Left() == 28, "A new session may restart the client clock at a much lower value");
        hud.Buff(new(wall.Milliseconds, 71, "", "", "", null, ClientTick: 2100));
        check(Left() == null, "An observed early end overrides the remaining game duration");
    }

    private static void SharedAttachments(Action<bool, string> check)
    {
        const string guard = "buff_physical_no_guard";
        var root = Object("""
            {"lifeType":"Limited","duration":{"useBlackboardKey":true,"blackboardKey":"duration"},
             "stackingSettings":{"stackingType":"EnhanceAndRefresh","maxStackCnt":4}}
            """);
        var hud = new CaptureHud(() => new(new Dictionary<string, EvidenceObject> { [guard] = root },
            new Dictionary<string, string>()), new ManualTime(1000));
        hud.Request(HudModules.Buffs);
        check(SpinWait.SpinUntil(() => hud.Timers()?.Get("party") is EvidenceArray, 3000), "Attachment catalog ready");
        EvidenceObject[] Rows() => TraceData.Rows(hud.Timers()!.Get("rows")).ToArray();
        void Apply(long uid, int target, long tick) => hud.Buff(new(1000, uid, guard, "eny_0001_test", "chr_0005_chen",
            uid == uint.MaxValue ? new Dictionary<string, double>() : new Dictionary<string, double> { ["duration"] = 20 },
            target, ClientTick: tick));
        Apply(70, 10, 1000);
        Apply(71, 20, 1000);
        Apply(uint.MaxValue, 10, 2000);
        Apply(uint.MaxValue, 20, 3000);
        var shared = Rows();
        check(shared.Length == 2 && shared.All(row => TraceData.Int(row.Get("layer_count")) == 2)
            && shared.Select(row => TraceData.Float(row.Get("remaining"))).Order().SequenceEqual([19d, 20d]),
            "Same-poll refreshes for two enemies retain both UIDs and separate shared durations");
        Apply(uint.MaxValue, 10, 4000);
        hud.Buff(new(1000, 70, "", "", "", null, ClientTick: 4000));
        check(Rows() is [var one] && TraceData.Float(one.Get("remaining")) == 19,
            "Consumption supersedes a refresh queued for the same UID");
        hud.Request(HudModules.None);
        Apply(uint.MaxValue, 20, 5000);
        hud.Request(HudModules.Buffs);
        check(SpinWait.SpinUntil(() => Rows() is [var row] && TraceData.Int(row.Get("layer_count")) == 3 &&
            TraceData.Float(row.Get("remaining")) == 20, 3000), "Reopening recovers the current layer count and refreshed clock");
    }

    private static void CheckLiveTimers(Action<bool, string> check, Func<BuffDurations> load,
        BuffChange effect, VisionMember[] duo)
    {
        var clock = new ManualTime(1500);
        var hud = new CaptureHud(load, clock);
        hud.Read([duo[0] with { BattleId = "101" }, duo[1] with { BattleId = "202" }]);
        void Observe(string name, string key, object value) =>
            hud.Observe(new("s", clock.Milliseconds, name, new Dictionary<string, object?> { [key] = value }));
        Observe("BattleOpUpdateAtbInfo", "owner_id", "101");
        hud.Buff(effect);
        hud.Buff(BuffChange.Toggle(1100, effect.Instance, true));
        check(hud.Timers() == null, "No countdown snapshots are projected without a subscriber");
        hud.Request(HudModules.Buffs);
        check(SpinWait.SpinUntil(() => hud.Timers()?.Get("party") is EvidenceArray, 3000),
            "A late subscriber receives already-active effects after loading the catalog");
        var before = hud.Timers()!;
        static double? Left(EvidenceObject state) =>
            TraceData.Float(TraceData.Rows(state.Get("rows")).SingleOrDefault(x =>
                TraceData.Text(x.Get("target_key")) == TraceData.Text(state.Get("controlled")))?.Get("remaining") ?? EvidenceNull.Value);
        check(Left(before) == 9.5 && TraceData.Rows(before.Get("rows")).Count() == 1,
            "A personal countdown follows the controlled actor in the absence of vision");
        hud.Buff(BuffChange.Toggle(1500, effect.Instance, false));
        check(Left(hud.Timers()!) == null, "Suppression takes effect before the lifetime ends");
        hud.Buff(BuffChange.Toggle(1500, effect.Instance, true));
        before = hud.Timers()!;
        check(Left(before) == 9.5, "A switch does not start a new lifetime");
        Observe("SC_GAME_TIME_FREEZE_START_RSP", "in_time_freeze", true);
        clock.Milliseconds += 60_000;
        hud.Buff(effect with { Instance = 2, Timestamp = clock.Milliseconds, Target = duo[1].CharacterKey });
        check(ReferenceEquals(hud.Timers("202"), before), "Pause holds the whole result even across a menu or buff change");
        Observe("SC_GAME_TIME_FREEZE_END_RSP", "in_time_freeze", false);
        check(Left(hud.Timers()!) == 9.5 && Left(hud.Timers("202")!) == 10 && Left(hud.Timers()!) == 10,
            "Unpaused timers retain their lifetime and a confirmed visual switch survives temporary occlusion");
        clock.Milliseconds += 9600;
        Observe("BattleOpUpdateAtbInfo", "owner_id", 101);
        var switched = hud.Timers()!;
        check(Left(switched) == null && TraceData.Rows(switched.Get("rows")).Count() == 1,
            "A later control event cannot revive an expired effect");
        hud.Request(HudModules.None);
        hud.Request(HudModules.Buffs);
        check(SpinWait.SpinUntil(() => hud.Timers("202") is { } state && Left(state) == .4, 3000),
            "Closing and reopening the last window neither loses nor restarts a live countdown");
        clock.Milliseconds += 400;
        check(!TraceData.Rows(hud.Timers()!.Get("rows")).Any(), "A deferred effect runs for exactly its unpaused duration");
    }

    private static void Durations(Action<bool, string> check)
    {
        var roots = new Dictionary<string, EvidenceObject>
        {
            ["buff_test_a"] = Object("""{"lifeType":"Limited","duration":{"useBlackboardKey":false,"value":10}}"""),
            ["buff_test_b"] = Object("""{"lifeType":"Limited","duration":{"useBlackboardKey":true,"blackboardKey":"t"}}"""),
            ["buff_test_c"] = Object("""{"lifeType":"Infinite","duration":{"useBlackboardKey":false,"value":5}}"""),
        };
        var names = new Dictionary<string, string> { ["buff_test_a"] = "攻击提升", ["buff_test_b"] = "集中", ["buff_test_c"] = "常驻" };
        BuffDurations timers = new(roots, names);
        BuffChange first = new(1000, 1, "buff_test_a", "chr_0016_laevat", "chr_0004_pelica", new Dictionary<string, double>());
        timers.Observe(first);
        timers.Observe(first with { Template = "buff_test_b", Instance = 2 });
        timers.Observe(first with { Template = "buff_test_c", Instance = 3 });
        timers.Observe(first with { Template = "buff_test_b", Instance = 4, Values = new Dictionary<string, double> { ["t"] = 3 } });
        var rows = TraceData.Rows(timers.Snapshot(1500).Get("rows")).OrderBy(x => TraceData.Float(x.Get("remaining"))).ToArray();
        check(rows.Length == 2 && rows[0].Get("name") is EvidenceText { Value: "集中" } &&
            rows[0].Get("remaining") is EvidenceReal { Value: 2.5 } &&
            rows[1].Get("source") is EvidenceText { Value: "佩丽卡" } && rows[1].Get("target") is EvidenceText { Value: "莱万汀" },
            "Finite timers retain their duration, source and individual target");
        timers.Observe(first with { Instance = 5, Target = "chr_0037_minghe" });
        VisionMember[] duo = [new(0, first.Target, "莱万汀"), new(1, "chr_0037_minghe", "明河")];
        CheckLiveTimers(check, () => new(roots, names), first, duo);
        var both = timers.Snapshot(1550, duo, duo[1].CharacterKey);
        var party = TraceData.Rows(both.Get("rows")).ToArray();
        check(party.Length == 3 && party.Count(x => TraceData.Text(x.Get("name")) == "攻击提升") == 2 &&
            TraceData.Text(both.Get("controlled")) == duo[1].CharacterKey && TraceData.Items(both.Get("party")).Count() == 2,
            "The backend retains all recipients and reports the party and the controlled actor separately");
        check(EvidenceJson.PythonEquals(both.Get("rows"), timers.Snapshot(1550, duo, first.Target).Get("rows")) &&
            timers.Snapshot(1550, duo).Get("controlled") is EvidenceNull,
            "A control switch never filters the raw timer snapshot or guesses the leader");
        timers.Observe(first with { Timestamp = 1560, Instance = 5, Values = null });
        check(TraceData.Rows(timers.Snapshot(1570).Get("rows")).All(x => TraceData.Text(x.Get("target")) == "莱万汀"),
            "An early end for a single party member leaves the other target intact");
        timers.Observe(first with { Timestamp = 1600, Values = null });
        timers.Observe(first with { Timestamp = 900, Instance = 4, Values = null });
        check(TraceData.Rows(timers.Snapshot(1700).Get("rows")).Count() == 1 &&
            !TraceData.Rows(timers.Snapshot(4000).Get("rows")).Any(),
            "Observed ends remove only the matching instance and stale ends cannot remove newer ones");
        timers.Clear();
        for (var instance = 1; instance <= 512; instance++) timers.Observe(first with { Instance = instance });
        timers.Observe(first with { Template = "buff_test_b", Instance = 513, Values = new Dictionary<string, double> { ["t"] = 2 } });
        timers.Observe(first with { Instance = 514, Timestamp = 1200 });
        var crowded = TraceData.Rows(timers.Snapshot(1500, duo, duo[1].CharacterKey).Get("rows")).ToArray();
        check(crowded.Length == 514 && crowded.Count(x => TraceData.Text(x.Get("name")) == "集中") == 1,
            "No display limit or transfer queue limit truncates the underlying timers");
        var local = Directory.CreateTempSubdirectory("EndfieldLogs-timed-buffs-");
        try
        {
            var directory = local.CreateSubdirectory("data/local_tables/equip/items");
            File.WriteAllText(Path.Combine(directory.FullName, "suit_atb01.json"),
                """{"suitID":"suit_atb01","passiveSkillId":"passive_equipsuit_combosuit_01","name":"拓荒"}""");
            var (_, gear) = TimedBuffNames.Load(new ResourceFiles(local.FullName));
            const string code = "buff_equipsuit_combosuit_01_adddamage";
            check(TimedBuffNames.Equipment(code, gear) == "拓荒" && TimedBuffNames.Known(code) == "全队增伤" &&
                TimedBuffNames.Equipment("buff_equipsuit_combosuit_012", gear) is null,
                "Timed equipment effects follow the exact passive id even when the suit id is different");
        }
        finally { local.Delete(true); }
        CaptureHud observer = new(new ResourceFiles(Path.GetTempPath()));
        observer.Bag("chr_0004_pelica", 0, false, null);
        observer.Buff(first with { Template = "buff_cc_chr_ult_sp_cost_increase_instance" });
        observer.Buff(BuffChange.Toggle(1100, first.Instance, true));
        observer.Request(HudModules.Ultimate);
        VisionMember[] squad = [new(1, "chr_0004_pelica", "佩丽卡")];
        check(observer.Read(squad).CostChanged && squad[0].Potential == 0 && observer.Timers() is null,
            "Opening a gauge mid-stage preserves earlier cost changes and a known zero potential");
        observer.Reset();
        check(!observer.Read(squad).CostChanged, "Capture reset invalidates expired stage modifiers");
    }
}
