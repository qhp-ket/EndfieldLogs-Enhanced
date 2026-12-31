namespace EndfieldLogs.Desktop.Presentation;

internal static class AttributionHints
{
    internal const string Resource = "将消耗附着等资源带来的部分收益分给资源提供者。";
    internal const string Direct = "让伤害者保留一部分由增益带来的贡献。";
    internal const string Self = "将自身增益计入拐力区。自拐较高时，伤害者的总贡献可能显著提升。";
    private const string Guide = "\n详见「设置 → 实验性选项」。";

    internal static string Timeline(string rule) => rule + "\n下次打开战斗时间轴时生效。" + Guide;
    internal static string Overlay(string rule) => rule + "\n仅影响该浮窗。Endaxis 模拟使用普通算法。" + Guide;
}
