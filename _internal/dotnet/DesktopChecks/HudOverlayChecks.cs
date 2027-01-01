using System.Diagnostics;
using System.IO;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Core.Realtime;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EndfieldLogs.Desktop.Overlays;
using EndfieldLogs.Runtime.Configuration;
using EndfieldLogs.Runtime.Overlays;
using EndfieldLogs.Runtime.Tracing;
using Vortice.Direct2D1;
using Vortice.WIC;

namespace EndfieldLogs.Desktop.Verification;

internal static class HudOverlayChecks
{
    private static void CheckDamageViews(AvatarCache avatars, Action<string, bool> check)
    {
        static EvidenceObject Actor(string name, int damage, int rdmg, int resource = 0) => TraceData.Make(
            ("character_key", name), ("character_name", name), ("total_damage", damage), ("total_rd", rdmg),
            ("rdmg_sources", resource == 0 ? TraceData.Make(("attacker", rdmg), ("support", 0)) :
                TraceData.Make(("attacker", rdmg - resource), ("support", 0), ("resource", resource))),
            ("energy", TraceData.Make(("spent", 100))));
        static EvidenceObject Frame(int transfer, bool axis = false) => TraceData.Make(("type","analysis_summary"),
            ("source", TraceData.Make(("mode", axis ? "history" : "live"))),
            ("snapshot", TraceData.Make(("battle", axis ? TraceData.Make(("axis_seconds", 1)) : TraceData.Make(("total_damage", 120))),
                ("participants", new[] { Actor("甲", 80, 80), Actor("乙", 40, 40) }),
                ("self_participants", new[] { TraceData.Make(("character_key", "甲"), ("character_name", "甲"),
                    ("total_damage", 80), ("total_rd", 90), ("rdmg_sources", TraceData.Make(("attacker", 55), ("support", 35),
                        ("items", TraceData.Make(("support", TraceData.Make(("weapon", 23), ("equipment", 5), ("suit", 6)))))))),
                    Actor("乙", 40, 30) }),
                ("support_participants", new[] { Actor("甲", 80, 75), Actor("乙", 40, 45) }),
                ("combined_participants", new[] { Actor("甲", 80, 55), Actor("乙", 40, 65, 20) }),
                ("resource_participants", new[] { Actor("甲", 80, 80 - transfer), Actor("乙", 40, 40 + transfer, transfer) }))));
        static EvidenceObject Ready(params string[] team) => TraceData.Make(("type", "analysis_summary"),
            ("source", TraceData.Make(("mode", "live"))),
            ("snapshot", LiveReportProjection.Summary(TraceData.Make(
                ("battle", TraceData.Make(("total_damage", 0), ("duration_ms", 0))),
                ("participants", Array.Empty<EvidenceObject>()),
                ("loadout", team.Select((name, index) => TraceData.Make(("character_key", name), ("slot", index + 1))).ToArray())))));
        static string[] Tips(OverlayCanvas canvas)
        {
            canvas.ArrangeSurface(canvas.NaturalSize);
            return canvas.Arranged.Single().Layout.Hits.Select(hit => hit.Text).ToArray();
        }
        var skin = NativeSkins.Builtin("damage");
        var ordinary = new OverlayCanvas(avatars).Apply(new(), skin);
        var experimental = new OverlayCanvas(avatars).Apply(new() { ResourceAttribution = true }, skin);
        OverlayFeed feed = new();
        feed.SetMembers([new(1, "a", "甲"), new(2, "b", "乙"), new(3, "c", "丙"), new(4, "d", "丁")]);
        var waiting = new OverlayCanvas(avatars).Apply(new() { ResourceAttribution = true, SelfAttribution = true, SupportAttribution = true }, skin);
        waiting.Receive(feed.Damage!);
        check("detected_squad_without_summary", Tips(waiting).Count(t => t.Contains("CRIT")) == 4 &&
            Tips(waiting).Any(t => t.Contains("等待战斗数据")));
        var ready = Ready("甲", "乙", "丙", "丁");
        ordinary.Receive(ready); experimental.Receive(ready);
        var initial = Tips(experimental);
        check("experimental_shares_zero_roster_before_first_hit", initial.Count(t => t.Contains("CRIT")) == 4 &&
            initial.Count(t => t == $"rDMG：{0:N2}") == 4 && initial.Skip(1).SequenceEqual(Tips(ordinary).Skip(1)) &&
            !initial.Any(t => t.Contains("等待附着贡献")));
        check("experimental_updates_zero_roster_only", experimental.Receive(Ready("甲", "乙", "丙", "戊")) &&
            Tips(experimental).Any(t => t.StartsWith("戊\n")) && !experimental.Receive(Ready("甲", "乙", "丙", "戊")));
        experimental.Receive(TraceData.Make(("type", "analysis_summary"), ("source", TraceData.Make(("mode", "live"))),
            ("snapshot", TraceData.Make(("battle", TraceData.Make(("total_damage", 80))),
                ("participants", new[] { Actor("甲", 80, 80) })))));
        var pending = Tips(experimental);
        check("experimental_never_borrows_ordinary_damage", pending.Any(t => t.Contains("等待附着贡献")) &&
            !pending.Any(t => t.Contains("CRIT")));
        var frame = Frame(30);
        ordinary.Receive(frame); experimental.Receive(frame);
        var a = Tips(ordinary); var b = Tips(experimental);
        check("two_different_damage_orders", a.First(t => t.Contains("CRIT")).StartsWith("甲") &&
            b.First(t => t.Contains("CRIT")).StartsWith("乙") && a.All(t => !t.Contains("资源区")) && b.Any(t => t.Contains("资源区")));
        check("damage_energy_uses_selected_credit", b.Any(t => t.Contains("rDMG / 净技力消耗") && t.Contains("70")));
        var support = new OverlayCanvas(avatars).Apply(new() { SupportAttribution = true }, skin);
        var combined = new OverlayCanvas(avatars).Apply(new() { SupportAttribution = true, ResourceAttribution = true }, skin);
        support.Receive(frame); combined.Receive(frame);
        var personal = new OverlayCanvas(avatars).Apply(new() { SelfAttribution = true }, skin);
        personal.Receive(frame);
        check("self_overlay_breakdown", Tips(personal).Any(t => t.Contains($"武器 {23:N2}") &&
              t.Contains($"装备 {5:N2}") && t.Contains($"套装 {6:N2}")));
        check("support_only_overlay", Tips(support).First(t => t.Contains("CRIT")).StartsWith("甲") &&
            Tips(support).Any(t => t.Contains("rDMG / 净技力消耗") && t.Contains("75")));
        check("combined_overlay", Tips(combined).First(t => t.Contains("CRIT")).StartsWith("乙") &&
            Tips(combined).Any(t => t.Contains("rDMG / 净技力消耗") && t.Contains("65")));
        var changed = Frame(40);
        var previous = ordinary.LayoutRevision;
        check("ordinary_does_not_repaint_for_weight_changes", !ordinary.Receive(changed) &&
            ordinary.LayoutRevision == previous && experimental.Receive(changed));
        ordinary.Apply(new() { ResourceAttribution = true }, skin);
        check("newest_cached_view_available_on_toggle", Tips(ordinary).SequenceEqual(Tips(experimental)));
        check("experimental_reset_to_zero_roster", experimental.Receive(ready) && Tips(experimental).SequenceEqual(initial));
        check("experimental_no_invented_team", experimental.Receive(Ready()) && !Tips(experimental).Any(t => t.Contains("CRIT")));
        experimental.Receive(Frame(40, axis: true));
        check("axis_stays_ordinary", Tips(experimental).First(t => t.Contains("CRIT")).StartsWith("甲"));
    }

    private static void CheckBuffMotion(Action<string, bool> check)
    {
        static BuffRow Effect(string name, double seconds) => new(name, "甲", "乙", name, seconds, 12);
        var start = Stopwatch.GetTimestamp();
        BuffRow[] first = [Effect("A", 2), Effect("B", 4)];
        BuffRow[] moving = [Effect("B", 3.9), Effect("C", 5), Effect("A", 9)];
        BuffRow.Arrange(first, moving, start);
        check("buff_move_up_enter_down", moving[0].Slide.Offset(start) > 0 &&
            moving[1].Slide.Offset(start) > 0 && moving[2].Slide.Offset(start) < 0);
        var mid = start + Stopwatch.Frequency / 10;
        var tick = moving.Select(row => row with { Remaining = row.Remaining - .1, Slide = default }).ToArray();
        BuffRow.Arrange(moving, tick, mid);
        check("buff_ticks_do_not_restart_movement", tick.Zip(moving).All(pair => pair.First.Slide == pair.Second.Slide) &&
            tick.All(row => Math.Abs(row.Slide.Offset(mid)) < Math.Abs(row.Slide.Distance) &&
                row.Slide.Offset(start + Stopwatch.Frequency / 5) == 0));
        BuffRow[] refreshed = [Effect("A", 3), Effect("B", 3.9)];
        BuffRow.Arrange(first, refreshed, start);
        check("buff_extend_only_on_refresh", refreshed[0].Slide.Offset(start) < 0 && refreshed[1].Slide.Offset(start) == 0);
        BuffRow[] remaining = [Effect("B", 1.6)];
        BuffRow.Arrange(refreshed, remaining, start + Stopwatch.Frequency * 3);
        check("buff_slide_up_after_expiry", remaining[0].Slide.Distance > 0);
    }

    private static void CheckMask(OverlayGraphicsDevice device, IWICImagingFactory wic, AvatarCache avatars,
        Action<string, bool> check)
    {
        // Both logical edges leave a fractional physical pixel at 175% scaling.
        const int w = 389, h = 60;
        using var surface = wic.CreateBitmap(w, h, Vortice.WIC.PixelFormat.Format32bppPBGRA, BitmapCreateCacheOption.CacheOnLoad);
        var target = device.Shapes.CreateWicBitmapRenderTarget(surface, new RenderTargetProperties(RenderTargetType.Software,
            new(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, RenderTargetUsage.None, FeatureLevel.Default));
        using var renderer = new OverlayGraphics(target, device, 1);
        var skin = NativeSkins.Builtin("uid_mask");
        var entry = SettingsCodec.NewBuiltin("uid_mask");
        foreach (var theme in new[] { "dark", "light", "transparent", "endfield" })
        foreach (var (shape, dpi) in new[] { ("rectangle", 1d), ("rounded", 1.75d) })
        {
            var mask = new OverlayCanvas(avatars).Apply(entry with { Theme = theme, Opacity = .25,
                HideTitleBar = false, TemplateSettings = TraceData.Make(("shape", shape)) }, skin);
            mask.ShowClose = true;
            mask.SetDpi(dpi);
            mask.ArrangeSurface(new(Math.Floor(w / dpi), Math.Floor(h / dpi)));
            renderer.Render(mask, w, h, dpi);
            var pixels = OverlayImageProbe.Pixels(surface, w, h);
            check("mask_" + theme + "_" + shape, !mask.ShowClose && mask.WindowOpacity == 1 &&
                Enumerable.Range(0, w * h).All(i => BitConverter.ToUInt32(pixels, 4 * i) == 0xff000000u));
        }

        var composite = NativeSkins.Parse(EvidenceJson.Parse("""
            {"schema_version":2,"modules":[{"type":"uid_mask"},{"type":"combo_skill"}],
             "layout":{"direction":"vertical"},"theme":{"radius":0,"background":"#ffffff"}}
            """));
        var combined = new OverlayCanvas(avatars);
        foreach (var opacity in new[] { .8, .25 })
        {
            combined.Apply(new OverlaySettings { Opacity = opacity }, composite);
            combined.ArrangeSurface(new(w, h));
            renderer.Render(combined, w, h, 1);
            var pixels = OverlayImageProbe.Pixels(surface, w, h);
            var alpha = pixels[4 * (w * (h / 2) + w - 4) + 3];
            check($"mask_composite_alpha_{opacity * 100:0}", combined.WindowOpacity == 1 &&
                BitConverter.ToUInt32(pixels, 4 * (w + 1)) == 0xff000000u && Math.Abs(alpha - 255 * opacity) <= 1);
        }
        combined.Apply(new(), composite with
        {
            Modules = composite.Modules.Reverse().ToArray(), Layout = TraceData.Make(("direction", "horizontal"))
        });
        combined.ArrangeSurface(combined.NaturalSize);
        check("mask_composite_close_hit_area", !combined.ShowClose);
    }

    internal static void SaveBuffFrame(EvidenceObject snapshot, string path)
    {
        const double dpi = 1.75;
        var skin = NativeSkins.Builtin("buff_duration");
        var entry = SettingsCodec.NewBuiltin("buff_duration") with { Theme = "dark" };
        var canvas = new OverlayCanvas(new AvatarCache(ProductApplication.ResolveRoot())).Apply(entry, skin);
        canvas.SetDpi(dpi);
        canvas.Receive(TraceData.Make(("type", "buff_duration_snapshot"), ("snapshot", snapshot)));
        canvas.ArrangeSurface(canvas.NaturalSize);
        using var device = new OverlayGraphicsDevice();
        using IWICImagingFactory wic = new();
        var w = (int)Math.Ceiling(canvas.ActualWidth * dpi);
        var h = (int)Math.Ceiling(canvas.ActualHeight * dpi);
        using var surface = wic.CreateBitmap((uint)w, (uint)h, Vortice.WIC.PixelFormat.Format32bppPBGRA, BitmapCreateCacheOption.CacheOnLoad);
        var target = device.Shapes.CreateWicBitmapRenderTarget(surface, new RenderTargetProperties(RenderTargetType.Software,
            new(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, RenderTargetUsage.None, FeatureLevel.Default));
        using var renderer = new OverlayGraphics(target, device, dpi);
        renderer.Render(canvas, w, h, dpi);
        SaveFrame(path, OverlayImageProbe.Pixels(surface, w, h), w, h);
    }

    private static void SaveFrame(string path, byte[] pixels, int w, int h)
    {
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        PngBitmapEncoder encoder = new(); encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(path); encoder.Save(file);
    }

    internal static int Run(string output)
    {
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var passed = new List<string>();
        void Check(string name, bool condition)
        {
            if (!condition) throw new InvalidOperationException(name);
            passed.Add(name);
        }
        try
        {
            CheckBuffMotion(Check);
            BuffLayerChecks.Run(Check);
            ReadyPulses pulses = new();
            var start = Stopwatch.GetTimestamp();
            pulses.Observe(0, "a", true, start);
            Check("initial_full_is_silent", !pulses.Active(start));
            pulses.Observe(0, "a", false, start, canRearm: false);
            pulses.Observe(0, "a", true, start);
            Check("near_full_dip_cannot_rearm", !pulses.Active(start));
            pulses.Observe(0, "a", false, start);
            pulses.Observe(0, "a", true, start);
            pulses.Observe(0, "a", true, start + Stopwatch.Frequency / 4);
            Check("one_pulse_then_idle", pulses.Active(start + Stopwatch.Frequency / 3) && !pulses.Active(start + Stopwatch.Frequency * 2 / 5));
            pulses.Observe(0, "a", false, start);
            pulses.Observe(0, "a", null, start);
            pulses.Observe(0, "a", true, start);
            Check("unreadable_does_not_arm", !pulses.Active(start));
            pulses.Observe(0, "a", false, start);
            pulses.Observe(0, "b", true, start);
            Check("replacement_operator_does_not_flash", !pulses.Active(start));
            using var device = new OverlayGraphicsDevice();
            using IWICImagingFactory wic = new();
            var avatars = new AvatarCache(ProductApplication.ResolveRoot());
            CheckMask(device, wic, avatars, Check);
            var combo = new ComboOverlay();
            combo.Configure(TraceData.Make(("display_style", "circles")), TraceData.Make());
            void Combo(double progress, bool full, bool held = false)
            {
                var slot = TraceData.Make(("slot", 0), ("character_key", "a"), ("status", full ? "ready" : "cooldown"),
                    ("progress", progress), ("held", held));
                combo.Receive(TraceData.Make(("type", "combo_snapshot"), ("snapshot", TraceData.Make(("slots", new[] { slot })))));
            }
            Combo(1, true); Combo(.958, false);
            Check("near_full_dimming_keeps_ready_card", combo.Measure(1).Hits[0].Text.Contains("CD 就绪"));
            Combo(1, true, true); Combo(1, true);
            Check("covered_full_does_not_replay", !combo.Animating && combo.Measure(1).Hits[0].Text.Contains("CD 就绪"));
            Combo(.15, false); Combo(1, true);
            Check("new_cooldown_can_flash_again", combo.Animating);
            var damage = new OverlaySettings();
            var damageSkin = NativeSkins.Builtin("damage");
            CheckDamageViews(avatars, Check);
            OverlayLayoutChecks.Run(avatars, Check, Path.ChangeExtension(output, "default-layout.png"));
            var summary = new OverlayCanvas(avatars).Apply(damage, damageSkin);
            var height = summary.NaturalSize.Height;
            summary.Apply(damage with { HideTitleBar = true }, damageSkin);
            summary.ArrangeSurface(summary.NaturalSize);
            Check("titleless_damage_exposes_totals_on_column_hover", !summary.ShowClose &&
                summary.NaturalSize.Height < height && summary.Arranged.Single().Layout.Hits
                    .Any(hit => hit.Area.Top == 0 && hit.Area.Height > 0 && hit.Text.Contains("总伤害") && hit.Text.Contains("DPS")));
            var buffSkin = NativeSkins.Builtin("buff_duration");
            var filtered = new OverlayCanvas(avatars);
            EvidenceObject Timer(string name, string key, int seconds) => TraceData.Make(("name", name), ("target_key", key),
                ("target", key), ("code", name), ("duration", 10), ("remaining", seconds));
            var item = TraceData.Make(("type", "buff_duration_snapshot"), ("snapshot", TraceData.Make(
                ("party", new[] { "甲", "乙" }), ("controlled", "乙"),
                ("rows", new[] { Timer("队伍效果", "甲", 5), Timer("队伍效果", "乙", 5), Timer("主控效果", "乙", 4) }))));
            foreach (var (scope, expected) in new[] { ("team", "队伍效果"), ("active", "主控效果") })
            {
                filtered.Apply(new OverlaySettings { SourceValue = "buff_duration", TemplateSettings = TraceData.Make(("scope", scope)) }, buffSkin);
                filtered.Receive(item); filtered.ArrangeSurface(filtered.NaturalSize);
                Check(scope + "_selects_cached_buff_rows", filtered.Arranged.Single().Layout.Hits.First().Text.Contains(expected));
            }
            var pinnedOnly = SettingsCodec.NewBuiltin("buff_duration") with
            {
                HideTitleBar = true, TemplateSettings = TraceData.Make(("scope", "none"), ("show_enemies", "off")),
            };
            filtered.Apply(pinnedOnly, buffSkin);
            filtered.Receive(HudSamples.Example("buff_duration"));
            filtered.ArrangeSurface(filtered.NaturalSize);
            Check("wolf_only_visible", filtered.Arranged.Single().Layout is { SuppressSurface: false, Hits.Count: 1 });
            filtered.Receive(TraceData.Make(("type", "buff_duration_snapshot"), ("snapshot",
                TraceData.Make(("rows", Array.Empty<object>()), ("status", "暂无计时效果")))));
            Check("wolf_only_empty_no_surface", filtered.Arranged.Single().Layout is { SuppressSurface: true, Hits.Count: 0 });
            filtered.Receive(HudSamples.Example("buff_duration"));
            Check("wolf_only_returns", !filtered.Arranged.Single().Layout.SuppressSurface);
            foreach (var module in new[] { "damage", "ultimate", "special_resource", "buff_duration", "combo_skill" })
            foreach (var theme in new[] { "dark", "light", "transparent", "endfield" })
            foreach (var style in module == "combo_skill" ? new[] { "circles", "bars" } : [""])
            {
                var key = string.Join("-", new[] { module, theme, style }.Where(s => s.Length > 0));
                var dpi = theme is "dark" or "endfield" ? 1.75 : 1;
                var entry = SettingsCodec.NewBuiltin(module) with
                {
                    HideTitleBar = false, Theme = theme, FontScale = theme == "light" ? 1.5 : 1,
                    TemplateSettings = TraceData.Make(("display_style", style), ("theme", theme), ("max_rows", 5)),
                };
                if (module == "buff_duration")
                    entry = NativeSkins.WithValue(entry, buffSkin, "enemy_groups",
                        TraceData.Value(new[] { "attachments", "abnormalities", "modifiers" }));
                var canvas = new OverlayCanvas(avatars).Apply(entry, NativeSkins.Builtin(module));
                canvas.SetDpi(dpi);
                var full = module == "damage" ? HudSamples.Damage() : HudSamples.Example(module);
                Check(key + "_initial_and_unchanged", canvas.Receive(full) && !canvas.Animating && !canvas.Receive(full));
                canvas.ArrangeSurface(canvas.NaturalSize);
                var hit = canvas.Arranged.Single().Layout.Hits;
                Check(key + "_details", hit.Count >= 4 && hit.All(row => !string.IsNullOrEmpty(row.Text)));
                if (module == "damage")
                {
                    Check(key + "_energy_tips", hit.Count(row => row.Text.Contains("净消耗")) == 3);
                    var skin = NativeSkins.Builtin(module);
                    var palette = new OverlayPalette(NativeSkins.ResolveModules(entry, skin).Single().Settings, skin.Theme);
                    var name = hit.First(row => row.Text.Contains("CRIT ")).Area;
                    Check(key + "_full_crit_and_heading", name.Width >= OverlayDrawing.Measure("角色 · rDMG 条", palette, dpi).Width &&
                        name.Width - 56 >= OverlayDrawing.Measure("CRIT 100.0%", palette, dpi, palette.Industrial ? 10 : 13).Width);
                }
                if (module == "buff_duration")
                {
                    Check(key + "_wolf_pinned", hit.Count == 6 && hit[0].Text.Contains("狼之绯-狼血") &&
                        hit[0].Text.Contains("12 / 16 层") && !hit[0].Text.Contains("剩余"));
                    var countdown = hit.Skip(1).ToArray();
                    Check(key + "_expiry_order", countdown[0].Text.Contains("物理脆弱") && countdown[^1].Text.Contains("长名称"));
                    Check(key + "_shared_timer", countdown[1].Text.Contains("电磁附着·共4层") && countdown[1].Text.Contains("最近施加 明河"));
                    Check(key + "_layers", countdown.Length == 5 && countdown[2].Text.Contains("热熔切割器 · 攻击提升·第1层") &&
                        countdown[3].Text.Contains("热熔切割器 · 攻击提升·第2层") && countdown[^1].Text.Contains("长名称·第1层") &&
                        !countdown[0].Text.Contains("·第"));
                }
                if (module == "combo_skill")
                {
                    Check(key + "_estimated_not_ready", hit[2].Text.Contains("≈就绪") && !hit[2].Text.Contains("\nCD 就绪\n"));
                    Check(key + "_seconds_only", hit[1].Text.Contains("\n≈2.37s\n") && hit.Take(4).All(row => !row.Text.Contains('%')));
                }
                if (module == "ultimate")
                    Check(key + "_separate_numbers", hit[0].Text.Contains("300/300") && hit[1].Text.Contains("143/200") &&
                        hit[2].Text.Contains("≈162/240") && hit[3].Text.Contains("≈48%"));
                if (module == "ultimate")
                    Check(key + "_charge_efficiency", hit[0].Text.Contains("充能效率 100%") &&
                        hit[1].Text.Contains("113.6%") && hit[2].Text.Contains("203.4%") && hit[3].Text.Contains("充能效率 未知"));
                var w = (int)Math.Ceiling(canvas.ActualWidth * dpi);
                var h = (int)Math.Ceiling(canvas.ActualHeight * dpi);
                using var surface = wic.CreateBitmap((uint)w, (uint)h, Vortice.WIC.PixelFormat.Format32bppPBGRA, BitmapCreateCacheOption.CacheOnLoad);
                var target = device.Shapes.CreateWicBitmapRenderTarget(surface, new RenderTargetProperties(RenderTargetType.Software,
                    new(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, RenderTargetUsage.None, FeatureLevel.Default));
                using var renderer = new OverlayGraphics(target, device, dpi);
                renderer.Render(canvas, w, h, dpi);
                var pixels = OverlayImageProbe.Pixels(surface, w, h);
                Check(key + "_visible_transparency", pixels.Any(value => value != 0) && (theme != "transparent" || pixels[3] == 0));
                if (module == "buff_duration")
                {
                    var area = hit[0].Area;
                    var origin = canvas.Arranged.Single().Area;
                    int y = (int)((origin.Y + area.Bottom - 10 * entry.FontScale) * dpi);
                    int litCells = 0;
                    bool previousLit = false;
                    for (int x = (int)((origin.X + area.Left) * dpi); x < (origin.X + area.Right) * dpi; x++)
                    {
                        int i = 4 * (y * w + x);
                        bool lit = pixels[i + 2] > 180 && pixels[i + 1] < 100 && pixels[i] < 140;
                        if (lit && !previousLit) litCells++;
                        previousLit = lit;
                    }
                    Check(key + "_wolf_lit_cells", litCells == 12);
                }
                if (style == "bars")
                {
                    // A horizontal scan through the ready rail must have no tick marks or breaks.
                    var cell = hit[0].Area;
                    var origin = canvas.Arranged.Single().Area;
                    int y = (int)((origin.Y + cell.Top + cell.Height / 2 + 7) * dpi);
                    int x = (int)((origin.X + cell.Left + cell.Width * .3) * dpi);
                    uint Pixel(int at) => BitConverter.ToUInt32(pixels, (y * w + at) * 4);
                    var fill = Pixel(x);
                    Check(key + "_continuous_fill", fill >> 24 != 0 &&
                        Enumerable.Range(x, (int)(cell.Width * dpi * .6)).All(at => Pixel(at) == fill));
                }
                SaveFrame(Path.ChangeExtension(output, key + ".png"), pixels, w, h);
                if (module == "damage")
                {
                    Check(key + "_live_footer", hit[0].Text.Contains("实时日志") && hit.All(x => x.Action == OverlayAction.None));
                    var historical = TraceData.Make(("type", "analysis_summary"), ("snapshot", full.Get("snapshot")),
                        ("source", TraceData.Make(("mode", "history"), ("label", "历史战斗"))));
                    canvas.Receive(historical);
                    var actions = canvas.Arranged.Single().Layout.Hits;
                    var button = actions.Single(x => x.Action == OverlayAction.ReturnLive).Area;
                    Check(key + "_historical_footer", actions[0].Text.Contains("历史记录") && button.Left > actions[0].Area.Right &&
                        canvas.ActionAt(new(button.Left + 4, button.Top + 4)) == OverlayAction.ReturnLive);
                    renderer.Render(canvas, w, h, dpi);
                    var historyFrame = OverlayImageProbe.Pixels(surface, w, h);
                    PngBitmapEncoder historyPng = new();
                    historyPng.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, historyFrame, w * 4)));
                    using var historyFile = File.Create(Path.ChangeExtension(output, key + "-history.png"));
                    historyPng.Save(historyFile);
                    canvas.ArrangeSurface(new(canvas.NaturalSize.Width * 1.5, canvas.NaturalSize.Height * 1.5));
                    var actionPoint = new System.Windows.Point((button.Left + 4) * 1.5, (button.Top + 4) * 1.5);
                    Check(key + "_scaled_live_action", canvas.ActionAt(actionPoint) == OverlayAction.ReturnLive);
                    canvas.Receive(full);
                    Check(key + "_return_live_clears_action", canvas.ActionAt(actionPoint) == OverlayAction.None);
                    canvas.ArrangeSurface(canvas.NaturalSize);
                }
                var alternate = new OverlayCanvas(avatars).Apply(entry with { Borderless = !entry.Borderless }, NativeSkins.Builtin(module));
                alternate.SetDpi(dpi);
                alternate.Receive(full);
                alternate.ArrangeSurface(alternate.NaturalSize);
                renderer.Render(alternate, w, h, dpi);
                var other = OverlayImageProbe.Pixels(surface, w, h);
                int edge = (h / 2) * w * 4;
                Check(key + "_frame_only", alternate.NaturalSize == canvas.NaturalSize && (module == "damage"
                    ? pixels.AsSpan().SequenceEqual(other)
                    : entry.Borderless && !pixels.AsSpan(edge, 12).SequenceEqual(other.AsSpan(edge, 12)) &&
                        pixels.AsSpan(edge + 24, (w - 12) * 4).SequenceEqual(other.AsSpan(edge + 24, (w - 12) * 4)) &&
                        (theme != "transparent" || pixels[edge + 3] == 0 && other[edge + 3] != 0)));
                var compact = new OverlayCanvas(avatars).Apply(entry with { HideTitleBar = true }, NativeSkins.Builtin(module));
                compact.SetDpi(dpi);
                compact.Receive(full);
                compact.ArrangeSurface(compact.NaturalSize);
                Check(key + "_hidden_title", !compact.ShowClose && compact.ActualHeight < canvas.ActualHeight &&
                    compact.Arranged.Single().Layout.Hits[0].Area.Top < hit[0].Area.Top);
                renderer.Render(compact, w, h, dpi);
                var titleless = OverlayImageProbe.Pixels(surface, w, h);
                Check(key + "_titleless_content", titleless.Any(value => value != 0));
                {
                    var preview = BitmapSource.Create((int)Math.Ceiling(compact.ActualWidth * dpi), (int)Math.Ceiling(compact.ActualHeight * dpi),
                        96, 96, PixelFormats.Pbgra32, null, titleless, w * 4);
                    PngBitmapEncoder png = new(); png.Frames.Add(BitmapFrame.Create(preview));
                    using var previewFile = File.Create(Path.ChangeExtension(output, key + "-compact.png"));
                    png.Save(previewFile);
                }
                if (module == "damage") continue;
                if (module == "buff_duration")
                {
                    canvas.Receive(HudSamples.Example(module, false, 2));
                    Check(key + "_refresh_animation", canvas.Animating == System.Windows.SystemParameters.ClientAreaAnimation);
                    renderer.Render(canvas, w, h, dpi);
                    canvas.ResetAnimation();
                    renderer.Render(canvas, w, h, dpi);
                    Check(key + "_settled_after_update", !canvas.Animating &&
                        canvas.Arranged.Single().Layout.Hits[0].Text.Contains("狼之绯-狼血·满层") &&
                        canvas.Arranged.Single().Layout.Hits[0].Text.Contains("18.3s") &&
                        canvas.Arranged.Single().Layout.Hits[1].Text.Contains("殷雷") &&
                        !pixels.AsSpan().SequenceEqual(OverlayImageProbe.Pixels(surface, w, h)));
                    var heightWithWolf = canvas.NaturalSize.Height;
                    var fullLayout = canvas.Arranged.Single().Layout;
                    var ordinary = (EvidenceObject)full.Get("snapshot");
                    canvas.Receive(TraceData.Make(("type", "buff_duration_snapshot"), ("snapshot",
                        TraceData.Make(("controlled", ordinary.Get("controlled")), ("rows", ordinary.Get("rows"))))));
                    canvas.ArrangeSurface(canvas.NaturalSize);
                    var withoutWolf = canvas.Arranged.Single().Layout;
                    Check(key + "_no_wolf_gap", withoutWolf.Hits.Count == 5 &&
                        withoutWolf.Hits[0].Area.Top == fullLayout.Hits[0].Area.Top &&
                        withoutWolf.Hits[0].Text.Contains("物理脆弱") &&
                        Math.Abs(heightWithWolf - canvas.NaturalSize.Height - fullLayout.Hits[0].Area.Height) < .01);
                    canvas.SetConnected(false); canvas.SetConnected(true);
                    Check(key + "_reconnect_no_motion", !canvas.Animating);
                    continue;
                }
                canvas.Receive(HudSamples.Example(module, false, 2));
                if (module == "combo_skill")
                    Check(key + "_no_estimate", canvas.Arranged.Single().Layout.Hits[0].Text.Contains("\n冷却中\n"));
                canvas.Receive(HudSamples.Example(module, true, 3));
                Check(key + "_confirmed_pulse", canvas.Animating);
                renderer.Render(canvas, w, h, dpi);
                var flash = OverlayImageProbe.Pixels(surface, w, h);
                Check(key + "_visible_pulse", !pixels.AsSpan().SequenceEqual(flash));
                if (module == "combo_skill")
                {
                    var cell = hit[0].Area;
                    bool Changed(double x, double y)
                    {
                        int offset = 4 * ((int)(y * dpi) * w + (int)(x * dpi));
                        return !pixels.AsSpan(offset, 4).SequenceEqual(flash.AsSpan(offset, 4));
                    }
                    Check(key + "_flash_fills_card", Changed(cell.Left + 9, cell.Bottom - 9) &&
                        Changed(cell.Right - 9, cell.Top + 9) && !Changed(hit[1].Area.Right - 9, hit[1].Area.Top + 9));
                }
                canvas.SetConnected(false); canvas.SetConnected(true);
                Check(key + "_reconnect_no_pulse", !canvas.Animating);
                canvas.Receive(HudSamples.Example(module, false, 4));
                var afterReset = HudSamples.Example(module, true, 5);
                var fields = afterReset.Fields.ToDictionary();
                fields["epoch"] = new EvidenceInteger(2);
                canvas.Receive(new EvidenceObject(fields));
                Check(key + "_target_switch_no_pulse", !canvas.Animating);
            }
            File.WriteAllText(output, JsonSerializer.Serialize(new { passed = true, checks = passed }));
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(output, JsonSerializer.Serialize(new { passed = false, checks = passed, error = e.ToString() }));
            Console.Error.WriteLine(e); return 1;
        }
    }
}
