using System.Windows.Media;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;
using EndfieldLogs.Desktop.Presentation;

namespace EndfieldLogs.Desktop.Verification;

internal static partial class ProductProbe
{
    private static void CheckTimelineBuffs(Action<string, bool> check)
    {
        var report = (EvidenceObject)EvidenceJson.Parse("""
            {
              "battle":{"duration_ms":6000},
              "participants":[{"character_key":"chr_0033_camille","character_name":"卡缪"},{"character_key":"chr_0016_laevat","character_name":"莱万汀"}],
              "loadout":[{"character_key":"chr_0033_camille","slot":1,"weapon_template":"wpn_lance_0007","weapon_name":"灯火使命"},{"character_key":"chr_0016_laevat","slot":0}],
              "casts":[{"character_key":"chr_0016_laevat","skill_key":"chr_0016_laevat_normal_skill","ts_ms_from_start":1000,"end_ms_from_start":2400}],
              "buff_events":[
                {"event_key":"buff_common_affixes_combo_trigger","uid":"1","source_character_key":"chr_0033_camille","source_weapon_template":"wpn_lance_0007","target_character_key":"chr_0016_laevat","target_actor_id":"a","start_ms_from_battle":100,"raw_end_ts_ms":4000,"end_source":"buff_end"},
                {"event_key":"buff_common_affixes_combo_trigger","uid":"2","source_character_key":"chr_0033_camille","target_character_key":"chr_0016_laevat","target_actor_id":"a","start_ms_from_battle":300,"raw_end_ts_ms":4000,"end_source":"buff_end"},
                {"event_key":"buff_common_affixes_combo_trigger","uid":"3","source_character_key":"chr_0016_laevat","target_character_key":"chr_0016_laevat","target_actor_id":"a","start_ms_from_battle":500,"raw_end_ts_ms":4000,"end_source":"buff_end"},
                {"event_key":"buff_common_affixes_combo_trigger","uid":"4","source_character_key":"chr_0033_camille","target_character_key":"chr_0033_camille","target_actor_id":"b","start_ms_from_battle":100,"raw_end_ts_ms":4000,"end_source":"buff_end"},
                {"event_key":"buff_common_affixes_skillimbue","target_actor_id":"a","start_ms_from_battle":1000,"end_ms_from_battle":4500,
                  "origin_observations":[{"actionId":4,"environmentType":"Buff","environmentInstId":"1"}]},
                {"event_key":"buff_common_affixes_combo_trigger","uid":"5","source_character_key":"chr_0033_camille","target_character_key":"chr_0016_laevat","target_actor_id":"a","start_ms_from_battle":5000},
                {"event_key":"buff_common_affixes_skillimbue","target_actor_id":"a","start_ms_from_battle":5000,
                  "origin_observations":[{"actionId":4,"environmentType":"Buff","environmentInstId":"5"}]}
              ],
              "timeline_events":[
                {"lane_type":"buff","event_key":"buff_atk","target_character_key":"chr_0016_laevat","ts_ms_from_start":10,"duration_ms":100,"effects":[{"zone":"atk"}]},
                {"lane_type":"buff","event_key":"buff_dmg","target_character_key":"chr_0016_laevat","ts_ms_from_start":50,"duration_ms":100,"effects":[{"zone":"dmg_inc"}]},
                {"lane_type":"buff","event_key":"buff_common_affixes_combo_trigger::packet/x/1","target_character_key":"chr_0016_laevat","ts_ms_from_start":1200,"duration_ms":1},
                {"lane_type":"buff","event_key":"buff_common_affixes_combo_trigger::packet/x/2","target_character_key":"chr_0016_laevat","ts_ms_from_start":1300,"duration_ms":1},
                {"lane_type":"buff","event_key":"buff_common_affixes_vulnerable_fire","source_character_key":"chr_0033_camille","target_enemy_key":"enemy","ts_ms_from_start":600,"duration_ms":500}
              ]
            }
            """);
        BattleTimeline timeline = new(report);
        const string spender = "chr_0016_laevat";
        var combos = timeline.Marks.Where(mark => mark.Effect?.IsCombo == true).ToArray();
        check("combo_no_mirrored_or_hit_rows", combos.Length == 3 && combos.All(mark => mark.Owner == spender));
        check("combo_white_pending", combos.All(mark => BattleTimeline.BuffFill(mark.Effect!.Kind) == Brushes.White));
        CheckBuffLabels(check);
        var stacked = combos.Single(mark => mark.Start == 100);
        check("combo_same_provider_stacks", stacked.Buff!.States.Count == 2 && stacked.Buff.States[1].Start == 300
            && stacked.Buff.States[1].Stacks == 2 && !stacked.Effect!.Description.Contains("灯火使命"));
        check("combo_shared_spend_and_cast_end", combos.Count(m => m.End == 1000 && m.Effect!.EnhancedUntil == 2400) == 2);
        check("combo_instant_spend_no_guessed_end", combos.Any(m => m.Start == m.End && m.End == 5000 && m.Effect!.EnhancedUntil == null));
        check("timeline_slot_order", timeline.VisibleRows.First().Owner == spender);
        timeline.ToggleBuffs(spender);
        var rows = timeline.VisibleRows.Where(r => r.Lane.StartsWith("buff:")).ToArray();
        check("combo_same_provider_one_lane", rows.Length == 4);
        void Render()
        {
            timeline.Measure(new(900, 900));
            timeline.Arrange(new System.Windows.Rect(timeline.DesiredSize));
            timeline.UpdateLayout();
            new System.Windows.Media.Imaging.RenderTargetBitmap(900, 900, 96, 96, System.Windows.Media.PixelFormats.Pbgra32).Render(timeline);
        }
        Render();
        var merged = timeline.ComboBandHits.Single();
        var center = new System.Windows.Point(merged.Bounds.Left + merged.Bounds.Width / 2, merged.Bounds.Top + merged.Bounds.Height / 2);
        timeline.SelectAt(center, 1);
        check("combo_band_selects_exact_skill", timeline.SelectedMark?.Skill?.RawSkill == "chr_0016_laevat_normal_skill"
            && timeline.HoverText(center).Contains("连击增伤"));
        var order = timeline.MarkAreas.Where(a => a.Mark.Buff != null).OrderBy(a => a.Bounds.Y)
            .Select(a => a.Mark.Buff!.Key.Event).Distinct().ToArray();
        check("combo_then_damage_then_attack", order.SequenceEqual(["buff_common_affixes_combo_trigger", "buff_dmg", "buff_atk"]));
        timeline.SetBuffRowVisible(rows[0].Lane, false);
        Render();
        var single = timeline.ComboBandHits.Single();
        check("combo_band_tracks_visible_rows", single.Bounds.Height + 32 == merged.Bounds.Height && single.Mark == merged.Mark);
        var enemy = timeline.BuffButtons.Single(button => button.Owner == BattleTimeline.EnemyGroup && !button.Options);
        var enemyMenu = timeline.BuffButtons.Single(button => button.Owner == BattleTimeline.EnemyGroup && button.Options);
        var operatorMenu = timeline.BuffButtons.Single(button => button.Owner == spender && button.Options);
        check("enemy_buff_aligned_menu", enemy.Bounds.Right == enemyMenu.Bounds.Left
            && enemyMenu.Bounds.X == operatorMenu.Bounds.X && enemyMenu.Bounds.Right == operatorMenu.Bounds.Right);
        timeline.ClickAt(new(enemy.Bounds.Left + 3, enemy.Bounds.Top + 3), 1);
        check("enemy_buffs_after_players", timeline.VisibleRows.Last().Owner == BattleTimeline.EnemyGroup
            && timeline.VisibleRows.Last().Lane.StartsWith("buff:"));
        check("energy_ticks_every_hundred", BattleTimeline.EnergyTicks(400).SequenceEqual([0, 100, 200, 300, 400]));
    }

    private static void CheckBuffLabels(Action<string, bool> check)
    {
        var report = (EvidenceObject)EvidenceJson.Parse("""
            {"timeline_events":[
                {"lane_type":"buff","event_key":"buff_chr_0016_laevat_ignore_fire_resist","source_character_key":"chr_0016_laevat","source_character_name":"莱万汀","source_skill_key":"chr_0016_laevat_combo_skill","duration_ms":20000,"effects":[{"zone":"res","element":"fire"}]},
                {"lane_type":"buff","event_key":"buff_chr_0030_zhuangfy_potential5","source_character_key":"chr_0030_zhuangfy","source_character_name":"庄方宜","duration_ms":500,"effects":[{"zone":"res","element":"pulse"}]},
                {"lane_type":"buff","event_key":"buff_res","duration_ms":500,"effects":[{"zone":"res","element":"fire"}]},
                {"lane_type":"buff","event_key":"buff_physical_do_fracture","duration_ms":500,"effects":[{"zone":"vuln_taken"}]},
                {"lane_type":"buff","event_key":"buff_common_pulse_pulse_conduct_triggered_do","duration_ms":500},
                {"lane_type":"buff","event_key":"buff_taken","event_name":"受伤增加","duration_ms":500},
                {"lane_type":"buff","event_key":"buff_poise","duration_ms":500,"effects":[{"zone":"prod_vuln_taken","element":"physical"}]},
                {"lane_type":"buff","event_key":"buff_fragile","duration_ms":500,"effects":[{"zone":"fragile","element":"fire"}]},
                {"lane_type":"buff","event_key":"buff_attack","event_name":"全队攻击力提升","duration_ms":500},
                {"lane_type":"buff","event_key":"buff_arts","event_name":"源石技艺强度提升","duration_ms":500},
                {"lane_type":"buff","event_key":"buff_damage","event_name":"寒冷伤害提升","duration_ms":500},
                {"lane_type":"buff","event_key":"buff_amp","duration_ms":500,"effects":[{"zone":"amp","element":"pulse"}]},
                {"lane_type":"buff","event_key":"buff_multiple","duration_ms":500,"effects":[{"zone":"arts_strength"},{"zone":"prod_dmg_inc"}]}
            ]}
            """);
        var buffs = TimelineBuffs.Build(report, null).ToDictionary(b => b.Label);
        check("laevat_talent_not_triggering_cast", buffs["莱万汀 · 灼热抗性无视"].Description == "莱万汀 · 天赋 · 灼心 · 灼热抗性无视");
        check("resistance_ignore_distinct_from_shred", buffs["庄方宜 · 电磁抗性无视"].Description == "庄方宜 · 潜能 · 风云之变 · 电磁抗性无视"
            && buffs["灼热减抗"].Kind == TimelineBuffKind.Resistance);
        var yellow = BattleTimeline.BuffFill(TimelineBuffKind.Vulnerability);
        check("buff_vulnerability_yellow", yellow is SolidColorBrush { Color: { R: > 220, G: > 190, B: < 130 } }
            && new[] { "碎甲", "导电", "易伤", "物理易伤" }.All(name => BattleTimeline.BuffFill(buffs[name].Kind) == yellow)
            && BattleTimeline.BuffFill(buffs["灼热脆弱"].Kind) != yellow);
        check("buff_canonical_labels", buffs["全队加攻"].Kind == TimelineBuffKind.Attack &&
            buffs["寒冷增伤"].Kind == TimelineBuffKind.Damage && buffs["电磁增幅"].Kind == TimelineBuffKind.Amplification &&
            buffs["源石技艺增加"].Kind == TimelineBuffKind.ArtsStrength &&
            buffs["增伤 / 源石技艺增加"].Kind == TimelineBuffKind.Damage);
    }
}
