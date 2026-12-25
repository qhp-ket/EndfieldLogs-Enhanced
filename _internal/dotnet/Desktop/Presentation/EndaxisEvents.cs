using System.Windows.Controls;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal static class EndaxisEvents
{
    internal static DataGrid Build(EvidenceObject report)
    {
        var table = Ui.Table();
        Ui.Column(table, "工程帧", "Frame", true, width: 80);
        Ui.Column(table, "事件", "Kind", width: 154);
        Ui.Column(table, "来源", "Source");
        Ui.Column(table, "目标", "Target");
        Ui.Column(table, "变化", "Delta", true, "N2", 86);
        Ui.Column(table, "当前值", "Value", true, "N2", 86);
        Ui.Column(table, "技能", "Skill", width: 200);
        Ui.Column(table, "说明", "Reason", width: 180);
        table.ItemsSource = EvidenceView.Rows(report.Get("axis_resources")).Select(row => new
        {
            Frame = EvidenceView.Number(row.Get("frame")),
            Kind = EvidenceView.Text(row.Get("event")) switch
            {
                "SpChanged" => "共享技力", "UltimateEnergyChanged" => "终结技能量",
                "DamageApplied" => "命中后生命", "ComboWindowOpened" => "连携开启（帧）",
                "ComboWindowConsumed" => "连携消耗", "ComboWindowClosed" => "连携关闭",
                "EnemyLifecycleChanged" => "敌人状态", "TimeDilationStarted" => "时间膨胀开始",
                "TimeDilationEnded" => "时间膨胀结束", "ElementalInflictionApplied" => "元素附着",
                "SkillInputBlockedByPresentation" => "技能输入受阻", var other => other
            },
            Source = TimelineSkills.CharacterName(EvidenceView.Text(row.Get("source"))),
            Target = TimelineSkills.CharacterName(EvidenceView.Text(row.Get("target"))),
            Delta = EvidenceView.Number(row.Get("delta")), Value = EvidenceView.Number(row.Get("value")),
            Skill = EvidenceView.Text(row.Get("skill")) is { Length: > 0 } key ? TimelineSkills.Label(key).Name : "",
            Reason = EvidenceView.Text(row.Get("reason"))
        }).ToArray();
        return table;
    }
}
