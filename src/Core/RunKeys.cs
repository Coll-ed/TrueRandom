using System;
using System.Reflection;
using MegaCrit.Sts2.Core.Runs;

namespace TrueRandom;

/// <summary>
///     决策点的稳定坐标。
///
///     读档前后必须算出完全一样的字符串，否则记录命不中 —— 那样就退化成「每次都重掷」，
///     玩家会发现已经看过的结果变了（这正是要避免的）。
///     所以这里**只用存档里已经存在的字段**：CurrentActIndex / CurrentMapCoord / TotalFloor。
///     参数类型取 <see cref="IRunState" />：<c>Player.RunState</c> 暴露的就是这个接口。
/// </summary>
internal static class RunKeys
{
    /// <summary>
    ///     这一局的稳定身份：种子字符串 + 种子哈希 + **开局时间**。
    ///
    ///     为什么必须带开始时间：只按种子命名的话，用同一个种子重开一局会复用上一次的记录，
    ///     于是先古赐福、事件、变化全都跟上一局一模一样 —— 那不是「真随机」，是「同一个存档」。
    ///     <c>RunManager._startTime</c> 由存档里的 <c>StartTime</c> 恢复，
    ///     所以**读档不变、重开必变**，正好是需要的判别字段。
    /// </summary>
    internal static string RunIdentity(IRunState rs)
    {
        try
        {
            var seed = rs.Rng.StringSeed ?? string.Empty;
            return $"{seed}-{RawSeed(rs):x16}-{StartTime()}";
        }
        catch
        {
            return "unknown";
        }
    }

    /// <summary>
    ///     同一件事，但**算不出来时返回 null 而不是兜底串**。
    ///     <see cref="MainSeed" /> 用它判断「现在能不能给这一局定一个主种子覆盖值」：
    ///     拿不到真身份就绝不能生成记录，否则会在错误的文件里留下一条永远命不中的种子。
    /// </summary>
    internal static string? TryRunIdentity()
    {
        try
        {
            var rm = RunManager.Instance;
            if (rm == null) return null;

            var rs = rm.DebugOnlyGetState();
            if (rs == null) return null;

            // 开局时间还没写进 RunManager（=0）时，身份会和之后算出来的不一样，不能拿来落表。
            var start = StartTime();
            if (start <= 0) return null;

            var seed = rs.Rng.StringSeed ?? string.Empty;
            return $"{seed}-{RawSeed(rs):x16}-{start}";
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    ///     读取 <c>RunRngSet.Seed</c> 的**原始**值（绕过本模组挂在该属性上的补丁）。
    ///
    ///     必须绕过：身份串里含这个值，而覆盖逻辑本身又在读身份 ——
    ///     直接读属性会「补丁 → 取身份 → 再读属性」递归下去。
    ///     这里直接读自动属性背后的字段，既不触发补丁，也不受覆盖值影响。
    /// </summary>
    private static ulong RawSeed(IRunState rs)
    {
        try
        {
            var set = rs.Rng;
            if (set == null) return 0UL;
            if (SeedField != null && SeedField.GetValue(set) is ulong raw) return raw;
            return set.Seed;
        }
        catch
        {
            return 0UL;
        }
    }

    private static readonly FieldInfo? StartTimeField =
        typeof(RunManager).GetField("_startTime", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? SeedField =
        typeof(RunRngSet).GetField("<Seed>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

    private static long StartTime()
    {
        try
        {
            return StartTimeField?.GetValue(RunManager.Instance) is long value ? value : 0L;
        }
        catch
        {
            return 0L;
        }
    }

    /// <summary>当前房间的稳定坐标：a{幕}-c{列},{行}-f{层}。</summary>
    internal static string Room(IRunState rs)
    {
        try
        {
            var act = rs.CurrentActIndex;
            var floor = rs.TotalFloor;
            var coord = rs.CurrentMapCoord;
            var spot = coord.HasValue ? $"c{coord.Value.col},{coord.Value.row}" : "c-";
            return $"a{act}-{spot}-f{floor}";
        }
        catch
        {
            return "a-?";
        }
    }

    /// <summary>
    ///     战斗的稳定坐标：房间坐标 + **encounter id**。
    ///
    ///     ## 为什么不是「本房间第几场」的计数器
    ///     实测（带模组 encounter 时）同一个房间会连续触发两次 <c>SetUpCombat</c>：
    ///     日志里先 `Creating NCombatRoom ... encounter=X` → 洗牌(n1) → 又一次 → 洗牌(n2)。
    ///     用调用次数当键的话，手牌就取决于「这次房间被建了几次」——
    ///     而读档重进与首次进入的次数可能不同，键一错，第一轮手牌就变了。
    ///     改用 encounter id：同一房间同一场遭遇永远同一把键，
    ///     重复 SetUpCombat 拿到的也是同一个种子，洗出来自然是同一副牌。
    /// </summary>
    internal static string Combat(IRunState rs, string encounterId)
    {
        return $"{Room(rs)}-{encounterId}";
    }
}
