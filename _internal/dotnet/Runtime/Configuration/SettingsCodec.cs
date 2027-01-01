using System.Text.RegularExpressions;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.Overlays;

namespace EndfieldLogs.Runtime.Configuration;

/// <summary>Existing Python/Qt settings schema, including portable references and one-time retired-overlay migration.</summary>
public sealed partial class SettingsCodec(SettingsContext context, SettingsStorage? storage = null)
{
    private readonly SettingsStorage storage = storage ?? new();
    public SettingsContext Context => context;
    private static readonly string[] Columns = ["damage", "damage_rate", "rdamage", "rdamage_rate"];
    private static readonly HashSet<string> WidthKeys = ["skills", "skill_damage", "skill_contributions", "participants", "contributions", "hits", "enemy_stats", "enemy_poise"];
    [GeneratedRegex(@"\A[A-Za-z0-9_-]{43,128}\z")]
    private static partial Regex Token();
    public ApplicationSettings Load(string? path = null)
    {
        path ??= context.DefaultPath;
        if (!File.Exists(path) && !File.Exists(path + ".bak"))
        {
            var legacy = Path.Combine(context.ApplicationRoot, "endfield_pcap.gui.json");
            if (File.Exists(legacy)) path = legacy;
        }
        return Decode(storage.Read(path));
    }
    public void Save(ApplicationSettings settings, string? path = null) => storage.Write(path ?? context.DefaultPath, Encode(settings));

    public ApplicationSettings Decode(EvidenceObject source)
    {
        var payload = PortableSettingsPaths.Transform(source, context);
        var defaults = ServiceSettings.Default(context);
        var service = SettingsData.Object(payload.Get("service"));
        string ServiceString(string key, string fallback) => SettingsData.String(SettingsData.Get(service, key, fallback));
        string ServicePath(string key, string fallback) => SettingsData.PathValue(service.Get(key), context.WorkingDirectory) ?? fallback;
        var port = SettingsData.Integer(service.Get("ws_port"));
        var token = service.Get("ws_browser_token") is EvidenceText text && Token().IsMatch(text.Value) ? text.Value : defaults.BrowserToken;
        var version = payload.Get("overlays") is EvidenceArray ? SettingsData.Int(payload.Get("overlay_defaults_version"), 0) : 0;
        var hasDefaults = version >= 2;
        var legacyResource = version < 3 && service.Get("resource_attribution") is EvidenceBoolean { Value: true };
        var overlays = new List<OverlaySettings>(); var removed = 0;
        if (payload.Get("overlays") is EvidenceArray entries)
            foreach (var raw in entries.Items.OfType<EvidenceObject>())
            {
                var type = SettingsData.Get(raw, "source_type", "builtin");
                var sourceType = type is EvidenceText t ? t.Value : "";
                var sourceValue = SettingsData.Or(raw.Get("source_value"), sourceType == "builtin" ? "damage" : "").Trim();
                if (sourceType == "builtin") sourceValue = sourceValue.ToLowerInvariant();
                if (sourceType == "builtin" && !NativeSkins.IsBuiltin(sourceValue) || sourceType is not ("builtin" or "file")) { removed++; continue; }
                try
                {
                    var entry = ReadOverlay(raw, sourceType, sourceValue);
                    if (sourceType == "builtin" && sourceValue == "combo_skill" && entry.Name is "连携 CD（图像识别）" or "连携cd监控")
                        entry = entry with { Name = "连携 CD" };
                    if (sourceType == "builtin" && sourceValue == "buff_duration" && entry.Name == "BUFF 倒计时")
                        entry = entry with { Name = "BUFF 监控" };
                    var skin = NativeSkins.For(entry, context);
                    var retired = skin.UidOnly ? "shape" : sourceType == "builtin" && sourceValue == "combo_skill" ? "art_style" : null;
                    if (retired != null && entry.TemplateSettings.Fields.ContainsKey(retired))
                        entry = entry with { TemplateSettings = new(entry.TemplateSettings.Fields.Where(field => field.Key != retired).ToDictionary()) };
                    // These three templates previously ignored overlay_theme and fell back to dark.
                    if (!hasDefaults && sourceType == "builtin" && sourceValue is "ultimate" or "special_resource" or "buff_duration")
                        entry = entry with { Theme = "dark" };
                    else if (!raw.Fields.ContainsKey("overlay_theme")) entry = entry with { Theme = skin.DefaultTheme };
                    overlays.Add(entry with
                    {
                        SelfAttribution = skin.Subscriptions.Contains("analysis_summary") &&
                            raw.Get("self_attribution") is EvidenceBoolean { Value: true },
                        SupportAttribution = skin.Subscriptions.Contains("analysis_summary") &&
                            raw.Get("support_attribution") is EvidenceBoolean { Value: true },
                        ResourceAttribution = skin.Subscriptions.Contains("analysis_summary") &&
                            (raw.Get("resource_attribution") is EvidenceBoolean mode ? mode.Value : legacyResource),
                        Opacity = skin.UidOnly ? 1 : entry.Opacity,
                        HideTitleBar = skin.UidOnly || (raw.Get("hide_title_bar") is EvidenceBoolean title ? title.Value : skin.HideTitleByDefault),
                        Borderless = skin.SupportsBorderless && raw.Get("borderless") is not EvidenceBoolean { Value: false },
                    });
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or FormatException or System.Text.DecoderFallbackException) { removed++; }
            }
        // Seed new and legacy configurations exactly once. Save an explicit empty list after deletion.
        if (!hasDefaults)
        {
            foreach (var entry in DefaultOverlays().Where(item => !item.ResourceAttribution))
            {
                if (overlays.Any(item => item.SourceType == "builtin" &&
                    entry.SourceValue.Equals(item.SourceValue, StringComparison.OrdinalIgnoreCase))) continue;
                var index = entry.SourceValue == "damage" ? 0 : overlays.FindIndex(item => item.SourceValue == "uid_mask");
                overlays.Insert(index < 0 ? overlays.Count : index, entry);
            }
        }
        if (version < 3) AddDamageComparison(overlays);
        var ids = overlays.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        var restore = SettingsData.Strings(payload.Get("overlay_restore_ids")).Where(ids.Contains).Distinct(StringComparer.Ordinal).ToArray();
        if (!payload.Fields.ContainsKey("overlay_restore_ids") && payload.Get("overlays_visible") is EvidenceBoolean { Value: false })
        {
            restore = overlays.Where(entry => !entry.Hidden).Select(entry => entry.Id).ToArray();
            overlays = overlays.Select(entry => entry with { Hidden = true }).ToList();
        }
        return new()
        {
            Service = defaults with
            {
                WebSocketPort = port is not null && port.Value >= 1 && port.Value <= 65535 ? (int)port.Value : defaults.WebSocketPort,
                BrowserToken = token, LogDirectory = ServicePath("log_dir", defaults.LogDirectory),
                LogLevel = ServiceString("log_level", defaults.LogLevel), GameExecutable = ServiceString("game_exe", defaults.GameExecutable),
                TraceFormat = service.Get("trace_format") is EvidenceText { Value: "legacy" or "jsonl" } format ? format.Value : defaults.TraceFormat,
                NpcapDevice = ServiceString("npcap_device", defaults.NpcapDevice), NativeGameDirectory = ServicePath("dll_dir", defaults.NativeGameDirectory),
                DebugEnabled = SettingsData.Truth(service.Get("debug_enabled")), DebugDirectory = ServicePath("debug_dir", defaults.DebugDirectory),
                RsaKeyPath = ServicePath("rsa_key_txt", defaults.RsaKeyPath), NameIndexPath = ServicePath("name_index_path", defaults.NameIndexPath),
                ResourceWeights = new(
                    IncludeReactionTrigger: service.Get("resource_reaction_trigger") is not EvidenceBoolean { Value: false },
                    IncludeSkillConverter: service.Get("resource_skill_converter") is not EvidenceBoolean { Value: false },
                    IncludeMifuKaitian: service.Get("resource_mifu_kaitian") is not EvidenceBoolean { Value: false },
                    AttackerPercent: SettingsData.Int(service.Get("resource_attacker_percent"), defaults.ResourceWeights.AttackerPercent, 0, 100),
                    DirectPercent: SettingsData.Int(service.Get("direct_percent"), defaults.ResourceWeights.DirectPercent, 0, 100)),
                MergeMultiPhaseEnemyBattles = SettingsData.Truth(service.Get("merge_multi_phase_enemy_battles")),
            },
            Overlays = overlays, OverlayMigrationCount = removed, OverlayRestoreIds = restore,
            TimelineSelfAttribution = payload.Get("timeline_self_attribution") is EvidenceBoolean { Value: true },
            TimelineSupportAttribution = payload.Get("timeline_support_attribution") is EvidenceBoolean { Value: true },
            TimelineResourceAttribution = payload.Get("timeline_resource_attribution") is EvidenceBoolean timeline
                ? timeline.Value : legacyResource,
            ThemeMode = Theme(payload.Get("theme_mode")), FontPercent = Font(payload.Get("gui_font_percent")),
            BattleFontPercent = Font(SettingsData.Get(payload, "battle_font_percent", 115)),
            FollowInterfaceFont = (payload.Get("battle_font_follow_interface") as EvidenceBoolean)?.Value,
            ToggleOverlaysHotkey = Hotkey(payload.Get("toggle_overlays_hotkey")), ToggleGuiHotkey = SettingsData.Or(payload.Get("toggle_gui_hotkey"), "Ctrl+Shift+O"),
            ToggleRecordingHotkey = SettingsData.Or(payload.Get("toggle_recording_hotkey"), "Ctrl+I"),
            StartCaptureOnLaunch = SettingsData.IsTrue(payload.Get("start_capture_on_launch")),
            CheckUpdatesOnStart = SettingsData.IsTrue(SettingsData.Get(payload, "check_updates_on_start", true)),
            UpdateMirror = Updates.UpdateDownload.NormalizeMirror(SettingsData.Or(payload.Get("update_mirror"), "")),
            IgnoredUpdateVersion = SettingsData.Or(payload.Get("ignored_update_version"), ""),
            ShowCharacterAvatars = SettingsData.IsTrue(SettingsData.Get(payload, "show_character_avatars", true)),
            CharacterAvatarPercent = Avatar(SettingsData.Get(payload, "character_avatar_percent", 100)),
            StartInputRecordingOnLaunch = SettingsData.IsTrue(payload.Get("start_input_recording_on_launch")),
            HideAllOverlayTitles = payload.Get("hide_all_overlay_titles") is EvidenceBoolean { Value: true },
            LockAllOverlays = payload.Get("lock_all_overlays") is EvidenceBoolean { Value: true },
            ClickThroughAllOverlays = payload.Get("click_through_all_overlays") is EvidenceBoolean { Value: true },
            InputSettings = SettingsData.Object(payload.Get("input_settings")), InputLogBindings = SettingsData.Object(payload.Get("input_log_bindings")), VisionSettings = SettingsData.Object(payload.Get("vision_settings")),
            BattleTableWidths = TableWidths(payload.Get("battle_table_widths")), BattleLaneConfigs = LaneConfigs(payload.Get("battle_lane_configs")),
            ImportedTraceFiles = SettingsData.Strings(payload.Get("imported_trace_files")).Select(path => SettingsData.PathValue(new EvidenceText(path), context.WorkingDirectory))
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            HiddenHistoryRecords = SettingsData.Strings(payload.Get("hidden_history_records")).ToArray(),
        };
    }

    public EvidenceObject Encode(ApplicationSettings settings)
    {
        var service = settings.Service;
        var servicePayload = SettingsData.Make(("ws_port", service.WebSocketPort), ("ws_browser_token", service.BrowserToken), ("log_dir", service.LogDirectory),
            ("log_level", service.LogLevel), ("game_exe", service.GameExecutable), ("npcap_device", service.NpcapDevice), ("dll_dir", service.NativeGameDirectory),
            ("debug_enabled", service.DebugEnabled), ("debug_dir", service.DebugDirectory), ("rsa_key_txt", service.RsaKeyPath), ("name_index_path", service.NameIndexPath),
            ("merge_multi_phase_enemy_battles", service.MergeMultiPhaseEnemyBattles));
        var fields = (IDictionary<string, EvidenceValue>)servicePayload.Fields;
        if (!service.ResourceWeights.IncludeReactionTrigger) fields["resource_reaction_trigger"] = new EvidenceBoolean(false);
        if (!service.ResourceWeights.IncludeSkillConverter) fields["resource_skill_converter"] = new EvidenceBoolean(false);
        if (!service.ResourceWeights.IncludeMifuKaitian) fields["resource_mifu_kaitian"] = new EvidenceBoolean(false);
        if (service.ResourceWeights.DirectPercent != 50)
            fields["direct_percent"] = new EvidenceInteger(service.ResourceWeights.DirectPercent);
        fields["resource_attacker_percent"] = new EvidenceInteger(service.ResourceWeights.AttackerPercent);
        fields["trace_format"] = new EvidenceText(service.TraceFormat);
        var payload = SettingsData.Make(
            ("service", servicePayload),
            ("overlay_defaults_version", 3), ("overlays", settings.Overlays.Select(EncodeOverlay).ToArray()), ("overlay_restore_ids", settings.OverlayRestoreIds),
            ("theme_mode", Theme(new EvidenceText(settings.ThemeMode))), ("gui_font_percent", Font(SettingsData.Value(settings.FontPercent))),
            ("battle_font_percent", Font(SettingsData.Value(settings.BattleFontPercent))),
            ("start_capture_on_launch", settings.StartCaptureOnLaunch), ("check_updates_on_start", settings.CheckUpdatesOnStart), ("ignored_update_version", settings.IgnoredUpdateVersion),
            ("update_mirror", Updates.UpdateDownload.NormalizeMirror(settings.UpdateMirror)),
            ("show_character_avatars", settings.ShowCharacterAvatars), ("character_avatar_percent", Avatar(SettingsData.Value(settings.CharacterAvatarPercent))),
            ("start_input_recording_on_launch", settings.StartInputRecordingOnLaunch), ("input_settings", settings.InputSettings), ("input_log_bindings", settings.InputLogBindings), ("vision_settings", settings.VisionSettings),
            ("battle_table_widths", TableWidths(settings.BattleTableWidths)), ("battle_lane_configs", LaneConfigs(settings.BattleLaneConfigs)),
            ("toggle_overlays_hotkey", Hotkey(new EvidenceText(settings.ToggleOverlaysHotkey))), ("toggle_gui_hotkey", settings.ToggleGuiHotkey),
            ("toggle_recording_hotkey", settings.ToggleRecordingHotkey),
            ("imported_trace_files", settings.ImportedTraceFiles), ("hidden_history_records", settings.HiddenHistoryRecords));
        var options = (IDictionary<string, EvidenceValue>)payload.Fields;
        if (settings.FollowInterfaceFont is bool follow) options["battle_font_follow_interface"] = new EvidenceBoolean(follow);
        if (settings.TimelineSelfAttribution) options["timeline_self_attribution"] = new EvidenceBoolean(true);
        if (settings.TimelineSupportAttribution) options["timeline_support_attribution"] = new EvidenceBoolean(true);
        if (settings.TimelineResourceAttribution) options["timeline_resource_attribution"] = new EvidenceBoolean(true);
        if (settings.HideAllOverlayTitles) options["hide_all_overlay_titles"] = new EvidenceBoolean(true);
        if (settings.LockAllOverlays) options["lock_all_overlays"] = new EvidenceBoolean(true);
        if (settings.ClickThroughAllOverlays) options["click_through_all_overlays"] = new EvidenceBoolean(true);
        return PortableSettingsPaths.Transform(payload, context, saving: true);
    }

    public static EvidenceObject EncodeOverlay(OverlaySettings entry)
    {
        var result = SettingsData.Make(("id", entry.Id), ("name", entry.Name), ("source_type", entry.SourceType), ("source_value", entry.SourceValue),
            ("enabled", entry.Enabled), ("hidden", entry.Hidden), ("hide_title_bar", entry.HideTitleBar), ("borderless", entry.Borderless),
            ("resource_attribution", entry.ResourceAttribution),
            ("locked", entry.Locked), ("click_through", entry.ClickThrough), ("opacity", entry.Opacity), ("scale", entry.Scale),
            ("font_scale", entry.FontScale), ("template_settings", entry.TemplateSettings), ("bar_mode", entry.BarMode), ("visible_columns", entry.VisibleColumns), ("overlay_theme", entry.Theme),
            ("geometry", entry.Geometry is { } geometry ? SettingsData.Make(("x", geometry.X), ("y", geometry.Y), ("width", geometry.Width), ("height", geometry.Height)) : null));
        if (entry.SelfAttribution) ((Dictionary<string, EvidenceValue>)result.Fields)["self_attribution"] = new EvidenceBoolean(true);
        if (entry.SupportAttribution) ((Dictionary<string, EvidenceValue>)result.Fields)["support_attribution"] = new EvidenceBoolean(true);
        return result;
    }

    private static OverlaySettings ReadOverlay(EvidenceObject row, string sourceType, string value)
    {
        var name = SettingsData.Or(row.Get("name"), "").Trim();
        if (name.Length == 0) name = value switch { "damage" => "伤害统计", "combo_skill" => "连携 CD", "ultimate" => "终结技充能", "special_resource" => "特殊资源", "buff_duration" => "BUFF 监控", "uid_mask" => "UID遮挡", _ => "悬浮窗" };
        return new()
        {
            Id = SettingsData.Or(row.Get("id"), Guid.NewGuid().ToString()), Name = name, SourceType = sourceType, SourceValue = value,
            Enabled = SettingsData.Truth(SettingsData.Get(row, "enabled", true)), Hidden = SettingsData.Truth(row.Get("hidden")),
            Locked = SettingsData.Truth(row.Get("locked")), ClickThrough = SettingsData.Truth(row.Get("click_through")),
            Opacity = Math.Clamp(SettingsData.Number(row.Get("opacity"), OverlaySettings.DefaultOpacity), .1, 1),
            Scale = Math.Clamp(SettingsData.Number(row.Get("scale"), 1), .5, 3),
            FontScale = Math.Clamp(SettingsData.Number(SettingsData.Get(row, "font_scale", row.Get("scale")), 1), .5, 3),
            TemplateSettings = SettingsData.Object(row.Get("template_settings")), BarMode = row.Get("bar_mode") is EvidenceText { Value: "dps" } ? "dps" : "rdps",
            VisibleColumns = row.Get("visible_columns") is EvidenceArray columns ? Columns.Where(key => columns.Items.Any(item => item is EvidenceText text && text.Value == key)).ToArray() : Columns.ToArray(),
            Theme = row.Get("overlay_theme") is EvidenceText theme && theme.Value is "dark" or "transparent" or "endfield" ? theme.Value : "light",
            Geometry = row.Get("geometry") is EvidenceObject geometry ? new(SettingsData.Int(geometry.Get("x"), 0), SettingsData.Int(geometry.Get("y"), 0),
                Math.Max(1, SettingsData.Int(geometry.Get("width"), 980)), Math.Max(1, SettingsData.Int(geometry.Get("height"), 492))) : null,
        };
    }
    private static string Theme(EvidenceValue value) => SettingsData.Or(value, "system").Trim().ToLowerInvariant() is var mode && mode is "light" or "dark" or "system" ? mode : "system";
    private static int Font(EvidenceValue value) => SettingsData.Int(value, 115, 80, 180, allowBoolean: true);
    private static int Avatar(EvidenceValue value) => value is EvidenceInteger ? SettingsData.Int(value, 100, 50, 300) : 100;
    private static string Hotkey(EvidenceValue value) => SettingsData.Or(value, "Ctrl+O").Trim() is { Length: > 0 } text ? text : "Ctrl+O";
    public static OverlaySettings NewBuiltin(string type, string? name = null, bool enabled = true)
    {
        var skin = NativeSkins.Builtin(type);
        return NewInstance(skin) with { SourceValue = type, Name = name ?? skin.Name, Enabled = enabled };
    }

    public static OverlaySettings NewCustom(NativeSkin skin) => NewInstance(skin) with
    {
        SourceType = "file", SourceValue = skin.Path ?? throw new ArgumentException("自定义皮肤缺少文件路径")
    };

    private static OverlaySettings NewInstance(NativeSkin skin) => new()
    {
        Name = skin.Name, Theme = skin.DefaultTheme, Opacity = skin.UidOnly ? 1 : OverlaySettings.DefaultOpacity,
        HideTitleBar = skin.HideTitleByDefault, Borderless = skin.SupportsBorderless
    };
    private const string ExperimentalDamage = "伤害统计-实验性算法";

    private static void AddDamageComparison(List<OverlaySettings> entries)
    {
        static bool Damage(OverlaySettings entry) => entry.SourceType == "builtin" && entry.SourceValue == "damage";
        var index = entries.FindIndex(Damage);
        if (index < 0) return; // Respect a previously deleted damage overlay.
        var original = entries[index];
        if (entries.Any(item => Damage(item) && item.ResourceAttribution != original.ResourceAttribution)) return;
        if (original is { ResourceAttribution: true, Name: "伤害统计" })
            entries[index] = original with { Name = ExperimentalDamage };
        var counterpart = NewBuiltin("damage", original.ResourceAttribution ? "伤害统计" : ExperimentalDamage) with
        {
            ResourceAttribution = !original.ResourceAttribution, Enabled = original.Enabled, Hidden = original.Hidden
        };
        entries.Insert(original.ResourceAttribution ? index : index + 1, counterpart);
    }

    public static IReadOnlyList<OverlaySettings> DefaultOverlays() =>
    [
        NewBuiltin("damage", "伤害统计"),
        NewBuiltin("damage", ExperimentalDamage) with { ResourceAttribution = true },
        NewBuiltin("combo_skill", enabled: false),
        NewBuiltin("ultimate", enabled: false),
        NewBuiltin("special_resource", enabled: false),
        NewBuiltin("buff_duration", enabled: false),
        NewBuiltin("uid_mask"),
    ];

    private static EvidenceObject TableWidths(EvidenceValue value)
    {
        Dictionary<string, EvidenceValue> result = new(StringComparer.Ordinal);
        if (value is EvidenceObject map)
            foreach (var (key, widths) in map.Fields)
                if (WidthKeys.Contains(key) && widths is EvidenceArray array)
                    result[key] = SettingsData.Value(array.Items.Take(12).Select(width => (int)Math.Clamp(Math.Truncate(SettingsData.Number(width, 100)), 40, 2000)).ToArray());
        return new(result);
    }
    public static EvidenceObject LaneConfigs(EvidenceValue value)
    {
        Dictionary<string, EvidenceValue> result = new(StringComparer.Ordinal);
        if (value is not EvidenceObject owners) return new(result);
        foreach (var (owner, raw) in owners.Fields.Take(500))
        {
            if (owner.Length == 0 || SettingsData.Length(owner) > 160 || raw is not EvidenceArray rows) continue;
            List<EvidenceValue> lanes = []; HashSet<string> ids = [], assigned = [];
            for (var index = 0; index < Math.Min(32, rows.Items.Count); index++)
            {
                if (rows.Items[index] is not EvidenceObject row || row.Get("skills") is not EvidenceArray skills) continue;
                var key = SettingsData.Slice(SettingsData.Or(row.Get("id"), "track-" + index), 80);
                if (!ids.Add(key)) continue;
                var selected = skills.Items.Take(256).OfType<EvidenceText>().Select(item => item.Value)
                    .Where(item => item.Length > 0 && SettingsData.Length(item) <= 1024 && assigned.Add(item)).ToArray();
                lanes.Add(SettingsData.Make(("id", key), ("name", SettingsData.Slice(SettingsData.Or(row.Get("name"), "轨道 " + (index + 1)), 60)), ("skills", selected)));
            }
            if (lanes.Count > 0 || rows.Items.Count == 0) result[owner] = new EvidenceArray(lanes);
        }
        return new(result);
    }
}
