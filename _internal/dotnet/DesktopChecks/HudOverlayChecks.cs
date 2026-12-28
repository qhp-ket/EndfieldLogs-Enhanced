using System.Diagnostics;
using System.IO;
using EndfieldLogs.Core.Compatibility;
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
        const int w = 220, h = 32;
        using var surface = wic.CreateBitmap(w, h, Vortice.WIC.PixelFormat.Format32bppPBGRA, BitmapCreateCacheOption.CacheOnLoad);
        var target = device.Shapes.CreateWicBitmapRenderTarget(surface, new RenderTargetProperties(RenderTargetType.Software,
            new(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, RenderTargetUsage.None, FeatureLevel.Default));
        using var renderer = new OverlayGraphics(target, device, 1);
        var skin = NativeSkins.Builtin("uid_mask");
        var entry = SettingsCodec.NewBuiltin("uid_mask");
        foreach (var theme in new[] { "dark", "light", "transparent", "endfield" })
        foreach (var shape in new[] { "rectangle", "rounded" })
        {
            var mask = new OverlayCanvas(avatars).Apply(NativeSkins.WithValue(entry with { Theme = theme },
                skin, "shape", new EvidenceText(shape)), skin);
            mask.ArrangeSurface(new(w, h));
            renderer.Render(mask, w, h, 1);
            var pixels = OverlayImageProbe.Pixels(surface, w, h);
            check("mask_" + theme + "_" + shape, !mask.ShowClose && pixels[3] == (shape == "rounded" ? 0 : 255) &&
                BitConverter.ToUInt32(pixels, 4 * (w * (h / 2) + w / 2)) == 0xff000000u);
        }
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
            var summary = new OverlayCanvas(avatars).Apply(damage, damageSkin);
            var height = summary.NaturalSize.Height;
            summary.Apply(damage with { HideTitleBar = true }, damageSkin);
            summary.ArrangeSurface(summary.NaturalSize);
            Check("titleless_damage_exposes_totals_on_column_hover", !summary.ShowClose &&
                summary.NaturalSize.Height < height && summary.Arranged.Single().Layout.Hits
                    .Any(hit => hit.Area.Top == 0 && hit.Area.Height > 0 && hit.Text.Contains("总伤害") && hit.Text.Contains("DPS")));
            var buffSkin = NativeSkins.Builtin("buff_duration");
            var filtered = new OverlayCanvas(avatars);
            var item = TraceData.Make(("type", "buff_duration_snapshot"), ("snapshot", TraceData.Make(
                ("rows", Array.Empty<object>()), ("team_rows", new[] { TraceData.Make(("name", "队伍效果"), ("duration", 5), ("remaining", 3)) }),
                ("active_rows", new[] { TraceData.Make(("name", "主控效果"), ("duration", 10), ("remaining", 4)) }))));
            foreach (var (scope, expected) in new[] { ("team", "队伍效果"), ("active", "主控效果") })
            {
                filtered.Apply(new OverlaySettings { SourceValue = "buff_duration", TemplateSettings = TraceData.Make(("scope", scope)) }, buffSkin);
                filtered.Receive(item); filtered.ArrangeSurface(filtered.NaturalSize);
                Check(scope + "_selects_cached_buff_rows", filtered.Arranged.Single().Layout.Hits.Single().Text.Contains(expected));
            }
            foreach (var module in new[] { "damage", "ultimate", "special_resource", "buff_duration", "combo_skill" })
            foreach (var theme in new[] { "dark", "light", "transparent", "endfield" })
            foreach (var art in module == "combo_skill" ? new[] { "classic", "contrast", "game" } : [""])
            foreach (var style in module == "combo_skill" ? new[] { "circles", "bars" } : [""])
            {
                var key = string.Join("-", new[] { module, theme, art, style }.Where(s => s.Length > 0));
                var dpi = theme is "dark" or "endfield" ? 1.75 : 1;
                var entry = SettingsCodec.NewBuiltin(module) with
                {
                    HideTitleBar = false, Theme = theme, FontScale = theme == "light" ? 1.5 : 1,
                    TemplateSettings = TraceData.Make(("display_style", style), ("art_style", art), ("theme", theme), ("max_rows", 4)),
                };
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
                    Check(key + "_expiry_order", hit[0].Text.Contains("物理脆弱") && hit[^1].Text.Contains("长名称"));
                if (module == "combo_skill")
                    Check(key + "_estimated_not_ready", hit[2].Text.Contains("≈就绪") && !hit[2].Text.Contains("\nCD 就绪\n"));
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
                var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
                PngBitmapEncoder encoder = new(); encoder.Frames.Add(BitmapFrame.Create(image));
                using var file = File.Create(Path.ChangeExtension(output, key + ".png")); encoder.Save(file);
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
                if (art == "" || art == "classic" && style == "circles")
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
                        canvas.Arranged.Single().Layout.Hits[0].Text.Contains("殷雷") &&
                        !pixels.AsSpan().SequenceEqual(OverlayImageProbe.Pixels(surface, w, h)));
                    canvas.SetConnected(false); canvas.SetConnected(true);
                    Check(key + "_reconnect_no_motion", !canvas.Animating);
                    continue;
                }
                canvas.Receive(HudSamples.Example(module, false, 2));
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
