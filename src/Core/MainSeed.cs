using System;
using MegaCrit.Sts2.Core.Random;

namespace TrueRandom;

/// <summary>
///     主种子覆盖 —— 「同一个种子重开一局还是一模一样」的根治点。
///
/// ## 问题在哪（有源码依据，不是猜）
///     原版把**整局的主种子**当成所有派生的根：
///     <code>
///     // EventModel.BeginEvent:241  —— 所有事件（含先古赐福）
///     Rng = new Rng(RunState.Rng.Seed + slot + hash(Id.Entry));
///     // StandardActMap:117        —— 每一幕的地图布局
///     new Rng(runState.Rng.Seed, $"act_{i}_map")
///     // EncounterModel:265        —— 遭遇
///     new Rng(RunState.Rng.Seed + TotalFloor + hash(Id.Entry))
///     // CombatState:514           —— 每只怪物的 Rng
///     monster.Rng = new Rng(RunState.Rng.Seed + ...)
///     </code>
///     而 <c>RunRngSet.Seed</c> 只有一个来源：<c>Seed = GetDeterministicHashCode(StringSeed)</c>。
///     所以**同一个字符串种子 → 同一个 Seed → 上面全部一模一样**。
///     进房间重播种（<see cref="Patches.RoomRngHook" />）只覆盖了 <c>_rngs</c> 里那几条流，
///     碰不到这些「从主种子现算」的 Rng —— 这就是「同种连开依然一致」的真正原因。
///
/// ## 怎么治
///     只**覆盖读取**，不动 backing field：
///     <c>RunRngSet.Seed</c> 的 getter 被补丁成「先问本类要一个本局专用的种子」。
///     于是上表所有派生点一次性全部跟着变，不必逐个打补丁。
///
/// ## 为什么不会破坏存档
///     存档里存的是 <c>SerializableRunRngSet.Seed</c>，那是**字符串** <see cref="RunRngSet.StringSeed" />；
///     <c>LoadFromSerializable</c> 也只比较字符串。backing field 仍然是 hash(字符串种子)。
///     所以覆盖 getter 不会让任何持久化数据前后不一致。
///
/// ## 为什么读档后结果不变
///     覆盖值按「本局身份」（种子 + 哈希 + 开局时间，见 <see cref="RunKeys.RunIdentity" />）落进记录表：
///     读档 → 身份不变 → 取回同一个值 → 派生出来的 Rng 全部一致；
///     重开 → 身份里的开局时间变了 → 换一条记录 → 真正另一局。
/// </summary>
internal static class MainSeed
{
    private const string Key = "run:mainSeed";

    private static string? _identity;
    private static ulong _value;

    /// <summary>换局时清空缓存（由 <see cref="Patches.RoomRngHook" /> 在 RunStarted 调用）。</summary>
    internal static void Forget()
    {
        _identity = null;
        _value = 0UL;
    }

    /// <summary>当前生效的覆盖值（诊断日志用）。</summary>
    internal static ulong? Current => _identity == null ? null : _value;

    /// <summary>
    ///     返回本局该用的主种子；<c>null</c> 表示不接管（回落原版值）。
    ///     任何一步拿不到可靠身份都返回 null —— 宁可按原版跑，也不要写进一条永远命不中的记录。
    /// </summary>
    internal static ulong? Resolve(ulong raw)
    {
        var settings = TrSettings.Current;
        if (!settings.Enabled || !settings.RandomizeMainSeed) return null;

        var identity = RunKeys.TryRunIdentity();
        if (identity == null) return null;

        if (_identity == identity) return _value;

        // 新的一局（或第一次进入这一局）：绑定记录表并取本局专用的主种子。
        Ledger.Begin(identity);
        var chosen = Ledger.Seed(Key, out var hit);

        _identity = identity;
        _value = chosen;

        ModLog.Info(hit
                ? $"[Seed] 主种子 命中记录 {chosen:x16}（原版会是 {raw:x16}）"
                : $"[Seed] 主种子 新建 {chosen:x16}（原版会是 {raw:x16}）",
            1);

        return chosen;
    }

    /// <summary>诊断用：给一个不落表的真随机数（不受设置影响）。</summary>
    internal static ulong Chaotic()
    {
        return Rng.CreateChaoticSeed();
    }
}
