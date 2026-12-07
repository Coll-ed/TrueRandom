namespace TrueRandom;

/// <summary>
///     本模组所有日志的唯一出口 —— 默认关，按 <see cref="TrSettings.Log" /> 决定要不要说话。
///     Error 始终输出（真故障，量极小），Info / Warn 只在 log=true 时输出（防污染玩家日志）。
/// </summary>
internal static class ModLog
{
    /// <summary>是否输出诊断日志（Info / Warn）。Error 不受它影响。</summary>
    internal static bool Enabled { get; set; }

    internal static void Info(string text, int skipFrames = 1)
    {
        if (!Enabled) return;
        ModEntry.Logger.Info(text, skipFrames + 1);
    }

    internal static void Warn(string text, int skipFrames = 1)
    {
        if (!Enabled) return;
        ModEntry.Logger.Warn(text, skipFrames + 1);
    }

    internal static void Error(string text, int skipFrames = 1)
    {
        ModEntry.Logger.Error(text, skipFrames + 1);
    }

    /// <summary>不受 <c>log</c> 开关影响的安装状态行（一次启动只有几行）。</summary>
    internal static void Status(string text)
    {
        ModEntry.Logger.Info(text, 1);
    }
}
