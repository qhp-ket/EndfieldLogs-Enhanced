using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using EndfieldLogs.Core.Compatibility;
using EndfieldLogs.Runtime.History;

namespace EndfieldLogs.Desktop.Presentation;

internal sealed partial class BattleTimeline
{
    internal const string EnemyGroup = "@enemy";
    private readonly Dictionary<string, List<Track>> buffTracks = [];
    private readonly HashSet<string> openedBuffs = [];
    private readonly HashSet<string> hiddenBuffRows = [];
    private readonly List<(Rect Bounds, string Owner, bool Options)> buffButtons = [];

    internal IReadOnlyList<(Rect Bounds, string Owner, bool Options)> BuffButtons => buffButtons;

    private void IndexBuffs()
    {
        var effects = marks.Where(mark => mark.Buff != null).ToArray();
        var enemies = effects.Where(mark => mark.Owner == EnemyGroup).Select(mark => mark.Buff!.Key.TargetActor).Distinct().ToList();
        int index = 0;
        foreach (var group in effects.GroupBy(mark => (mark.Owner, Key: mark.Effect!.IsCombo
                ? mark.Buff!.Key with { SourceActor = "", TargetActor = "" } : mark.Buff!.Key))
            .OrderBy(group => group.First().Effect!.Kind)
            .ThenBy(group => group.Key.Key.Event, StringComparer.Ordinal)
            .ThenBy(group => ownerOrder.GetValueOrDefault(group.Key.Key.SourceCharacter, int.MaxValue)))
        {
            var (owner, key) = group.Key;
            if (!buffTracks.TryGetValue(owner, out var rows)) buffTracks.Add(owner, rows = []);
            var label = group.First().Name;
            if (owner == EnemyGroup)
            {
                var target = EvidenceView.Text(group.First().Evidence[0].Get("target_character_name"));
                if (target.Length == 0 || target.Contains('_')) target = "敌方";
                var suffix = enemies.Count > 1 ? $" {enemies.IndexOf(key.TargetActor) + 1}" : "";
                label = $"{target}{suffix} · {label}";
            }
            rows.Add(new(owner, $"buff:{index++}", label, true, group.Select(mark => (mark, 0)).ToArray(), 1));
        }
    }

    private void AddBuffs(List<Track> tracks, string owner)
    {
        if (openedBuffs.Contains(owner) && buffTracks.TryGetValue(owner, out var rows))
            tracks.AddRange(rows.Where(row => !hiddenBuffRows.Contains(row.Id)));
    }

    private void RefreshRows()
    {
        trackCache = null;
        inputLayout = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    internal void ToggleBuffs(string owner)
    {
        if (!openedBuffs.Add(owner)) openedBuffs.Remove(owner);
        RefreshRows();
    }

    internal void SetBuffRowVisible(string id, bool visible)
    {
        if (visible) hiddenBuffRows.Remove(id);
        else hiddenBuffRows.Add(id);
        RefreshRows();
    }

    private bool ClickBuffButton(Point point)
    {
        var button = buffButtons.FirstOrDefault(b => b.Bounds.Contains(point));
        if (button.Owner == null) return false;
        if (!button.Options) { ToggleBuffs(button.Owner); return true; }
        var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint,
            FontSize = 14 * fontScale, Foreground = Ink, Background = CanvasBackground };
        var all = new MenuItem { Header = "全部显示" };
        menu.Items.Add(all);
        menu.Items.Add(new Separator());
        var rows = buffTracks[button.Owner];
        foreach (var row in rows)
        {
            var item = new MenuItem { Header = row.Name, IsCheckable = true, IsChecked = !hiddenBuffRows.Contains(row.Id),
                StaysOpenOnClick = true, ToolTip = Explanation(row) };
            item.Click += (_, _) =>
            {
                openedBuffs.Add(button.Owner);
                SetBuffRowVisible(row.Id, item.IsChecked);
            };
            menu.Items.Add(item);
        }
        all.Click += (_, _) =>
        {
            foreach (var row in rows) hiddenBuffRows.Remove(row.Id);
            openedBuffs.Add(button.Owner);
            RefreshRows();
        };
        menu.IsOpen = true;
        return true;
    }

    private string MarkHint(TimelineMark mark, double stamp)
    {
        if (mark.Effect is not { IsCombo: true } combo)
            return BattleDetails.Description(mark, frames, compact: true)
                + (mark.Buff is { } buff ? "\n当前位置：" + BuffDisplay.StateText(buff.States, stamp) : "");
        var lines = new List<string> { combo.Description + " → " + names.GetValueOrDefault(mark.Owner, "施放者") };
        foreach (var layer in combo.Episode.States)
            lines.Add($"{BattleDetails.Time(layer.Start, frames)}  获得第 {layer.Stacks} 层");
        lines.Add($"{BattleDetails.Time(mark.End, frames)}  全部消耗");
        if (combo.EnhancedUntil is { } end)
            lines.Add($"本次技能增伤  {combo.EnhancedSkill}  {BattleDetails.Time(mark.End, frames)}–{BattleDetails.Time(end, frames)}");
        return string.Join("\n", lines);
    }

    private static string Explanation(Track track) => track.Explanation ??=
        string.Join("\n", track.Placements.Select(p => p.Mark.Effect!.Description).Distinct());
}
