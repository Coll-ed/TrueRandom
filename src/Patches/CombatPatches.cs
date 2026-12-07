using System;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace TrueRandom.Patches;

/// <summary>
///     战斗开始的那次洗牌 —— 决定第一轮手牌。
///
/// <c>CombatManager.SetUpCombat</c> 里对每个玩家调用
/// <c>player.PopulateCombatState(player.RunState.Rng.Shuffle, state)</c>，
/// 而 <c>PopulateCombatState</c> 内部 <c>DrawPile.RandomizeOrderInternal</c> 用的就是这个 rng。
/// 所以在 SetUpCombat 前缀里把 <c>Shuffle</c> 流原地重置成记录表里的种子，就同时得到两件事：
///   ① 这一场的洗牌是真随机的（第一次进这场战斗时现掷）；
///   ② 读档回来种子命中记录 → 第一轮手牌原样复现，SL 不能重掷。
/// </summary>
[HarmonyPatch(typeof(CombatManager), nameof(CombatManager.SetUpCombat))]
internal static class CombatSetupPatch
{
    private static void Prefix(CombatState state)
    {
        try
        {
            var settings = TrSettings.Current;
            if (!settings.Enabled || state == null) return;

            var runState = state.Players.FirstOrDefault()?.RunState;
            if (runState == null) return;

            RunContext.Attach(runState);
            // 读档不走 RunStarted，这里兜底绑定记录表（同身份重复调用是空操作）。
            Ledger.Begin(RunKeys.RunIdentity(runState));

            var combatKey = RunContext.BeginCombat(runState, EncounterIdOf(state));

            if (!settings.LockCombatShuffle) return;

            var seed = Ledger.Seed($"combat:{combatKey}:shuffle", out var hit);
            if (!RngToolkit.Reseed(runState.Rng.Shuffle, seed))
            {
                ModLog.Warn("[Combat] Shuffle 流重置失败，本场仍走原版确定性牌序。", 1);
                return;
            }

            // 这一行是「缓存到底有没有作用」的直接证据：
            //   命中  = 这一场之前打过，第一轮手牌按记录复现（SL 不能重掷）
            //   新建  = 本局第一次进这场战斗，现掷种子
            ModLog.Info($"[Combat] {combatKey} 洗牌种子 {(hit ? "命中记录" : "新建")} {seed:x16}", 1);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Combat] 洗牌接管异常，本场回落原版: " + ex.Message, 1);
        }
    }

    /// <summary>
    ///     这场遭遇的 id。它是战斗键的一部分 —— 用 encounter 而不是「第几场」，
    ///     因为同一房间可能被连续 <c>SetUpCombat</c> 多次，调用次数不稳定。
    /// </summary>
    private static string EncounterIdOf(CombatState state)
    {
        try
        {
            return state.Encounter?.Id.Entry ?? "unknown";
        }
        catch
        {
            return "unknown";
        }
    }

    /// <summary>
    ///     洗牌之后把牌堆顶 5 张打出来。玩家看到的第一轮手牌就是这 5 张 ——
    ///     两次读档这行如果一致，说明牌序真的锁住了；不一致就是被别处覆盖了。
    /// </summary>
    private static void Postfix(CombatState state)
    {
        try
        {
            if (!TrSettings.Current.Enabled || state == null) return;
            var player = state.Players.FirstOrDefault();
            if (player == null) return;

            ModLog.Info($"[Combat] 建好牌堆顶5: {DrawPileReshuffler.Describe(PileType.Draw.GetPile(player), 5)}", 1);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Combat] 顶牌诊断失败: " + ex.Message, 1);
        }
    }
}

/// <summary>
///     回合开始的抽牌堆重排 —— 让第二回合之后不可预知。
///
/// 前缀跑在 <c>StartTurn</c> 的最前面，早于本回合起手抽牌（起手抽牌在
/// <c>RunAutoPrePlayPhase</c> → <c>CardPileCmd.Draw(fromHandDraw: true)</c> 里）。
/// 第一回合跳过：它的牌序已经由战斗开始的那次洗牌决定，且那份种子已经落了记录。
/// </summary>
[HarmonyPatch(typeof(CombatManager), "StartTurn")]
internal static class TurnStartPatch
{
    /// <summary>
    ///     <c>StartTurn</c> 的形参类型 <c>CombatTurnState</c> 是 internal，签名里写不出来，
    ///     所以按实例字段取。这个字段与方法收到的实参是同一个对象（调用点就是 <c>StartTurn(_turnState)</c>），
    ///     取到的状态与本次回合严格一致，不会出现「读的是下一场战斗」的错位。
    /// </summary>
    private static readonly FieldInfo? TurnStateField =
        typeof(CombatManager).GetField("_turnState", BindingFlags.Instance | BindingFlags.NonPublic);

    private static void Prefix(CombatManager __instance)
    {
        try
        {
            var settings = TrSettings.Current;
            if (!settings.Enabled || !settings.ReshuffleDrawPileEachTurn) return;

            var state = CurrentState(__instance);
            if (state == null) return;
            if (state.CurrentSide != CombatSide.Player) return;

            var runState = state.Players.FirstOrDefault()?.RunState;
            if (runState == null) return;

            // 战斗键没建立（例如 SetUpCombat 没走到）就不重排：宁可维持原顺序，
            // 也不能拿一个共用的 "none" 键去撞别的战斗的记录。
            if (!RunContext.InCombat) return;

            // **落表**：回合重排的种子必须记下来。
            //
            // 理由不是「随机不随机」，而是**时间线一致性**：
            // 第二回合若有抽牌效果（过牌），它同样从这副牌堆里取牌。
            // 顺序一变，本该第三回合才拿到的攻击牌就可能被提前抽走，整场战斗走向全变。
            // 所以同一回合号必须对应同一副顺序 —— 读档后原样复现。
            //
            // 键用**游戏自己的回合号**（PlayerCombatState.TurnNumber），而不是本模组的计数器：
            // 重载时游戏可能重放若干回合，计数器会错位，回合号不会。
            var turnNo = TurnNumberOf(state) ?? RunContext.BeginPlayerTurn(runState);
            if (turnNo <= 1) return;

            if (!RunContext.InCombat) return;

            // **分支作废**：SL 回去换了动作 = 开了一条新路线。
            // 局面指纹（抽牌堆顺序 / 手牌 / 弃牌 / 生命）与上一次同一回合不同，就说明
            // 玩家在更早的回合偏离了旧路线 —— 这条新路线之后那些「已经掷过」的记录必须丢掉，
            // 否则后面几回合的牌序和意图还是旧路线的，等于把两条路线缝在一起。
            if (state.Players.FirstOrDefault() is { } local)
            {
                var sig = TurnSignature(local);
                if (Ledger.SignatureChanged(RunContext.CombatKey, turnNo, sig))
                {
                    var dropped = Ledger.ForgetTurnsFrom(RunContext.CombatKey, turnNo);
                    Ledger.SetSignature(RunContext.CombatKey, turnNo, sig);
                    ModLog.Info($"[Branch] 第 {turnNo} 回合局面与上次不同 → 新路线，丢弃 {dropped} 条后续记录", 1);
                }
            }

            var baseSeed = Ledger.Seed($"{RunContext.CombatKey}:turn{turnNo}:shuffle", out var turnHit);

            var reshuffled = 0;
            var slot = 0;
            foreach (var player in state.Players)
            {
                var pile = PileType.Draw.GetPile(player);
                if (DrawPileReshuffler.Reshuffle(pile, baseSeed + (ulong)slot)) reshuffled++;
                slot++;
            }

            if (reshuffled > 0)
            {
                var probe = state.Players.FirstOrDefault();
                var top = probe == null ? "?" : DrawPileReshuffler.Describe(PileType.Draw.GetPile(probe), 5);
                ModLog.Info($"[Turn] 第 {turnNo} 回合重排 {reshuffled} 个抽牌堆" +
                            $"（{(turnHit ? "命中记录" : "新建")} {baseSeed:x16}）顶5: {top}", 1);
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Turn] 抽牌堆重排异常，本回合维持原顺序: " + ex.Message, 1);
        }
    }

    /// <summary>
    ///     局面指纹：抽牌堆顺序 + 手牌 + 弃牌堆 + 消耗堆 + 当前生命。
    ///     在**重排之前**取 —— 反映的是上一回合打完之后的残留局面，
    ///     正好用来判断「玩家是不是换了动作、开出新路线」。
    /// </summary>
    private static string TurnSignature(Player player)
    {
        var sb = new StringBuilder(256);
        try
        {
            AppendPile(sb, "D", PileType.Draw.GetPile(player));
            AppendPile(sb, "H", PileType.Hand.GetPile(player));
            AppendPile(sb, "X", PileType.Discard.GetPile(player));
            AppendPile(sb, "E", PileType.Exhaust.GetPile(player));

            var creature = player.Creature;
            if (creature != null) sb.Append("hp").Append(creature.CurrentHp).Append('/').Append(creature.MaxHp);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Branch] 局面指纹失败: " + ex.Message, 1);
        }

        return sb.ToString();
    }

    private static void AppendPile(StringBuilder sb, string tag, CardPile? pile)
    {
        sb.Append(tag).Append('|');
        if (pile == null)
        {
            sb.Append(';');
            return;
        }

        foreach (var card in pile.Cards) sb.Append(card?.Id.Entry ?? "?").Append(',');
        sb.Append(';');
    }

    private static CombatState? CurrentState(CombatManager manager)
    {
        try
        {
            if (TurnStateField?.GetValue(manager) is not object turnState) return null;
            return turnState.GetType().GetProperty("State")?.GetValue(turnState) as CombatState;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    ///     当前回合号，取自游戏自己的 <c>PlayerCombatState.TurnNumber</c>。
    ///
    ///     不能用本模组自己的计数器：读档时游戏可能重放若干回合、也可能直接恢复到某一回合，
    ///     计数器会与实际回合错位，键就跟着错，记录全部命不中。
    /// </summary>
    private static int? TurnNumberOf(CombatState state)
    {
        try
        {
            var player = state.Players.FirstOrDefault();
            return player?.PlayerCombatState?.TurnNumber;
        }
        catch
        {
            return null;
        }
    }
}
