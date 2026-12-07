using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;

namespace TrueRandom.Patches;

/// <summary>
///     诊断：把每次「变化」的结果打出来（原卡 → 新卡）。
///
///     为什么需要它：房间播种是否稳定，只能证明「随机流被重置成同一个种子」，
///     证明不了「变化出来的牌一样」。玩家看到的最终结果才作数，所以直接把结果记下来。
///
///     实现细节：<c>CardCmd.TransformToRandom</c> 是 <c>async Task&lt;CardPileAddResult&gt;</c>，
///     Harmony 的 Postfix 拿到的是**尚未完成的 Task**，所以这里接一个续体，
///     等它完成后再取值打日志。
/// </summary>
[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.TransformToRandom))]
internal static class TransformDiagnosticPatch
{
    private static void Postfix(CardModel original, Task<CardPileAddResult> __result)
    {
        if (!TrSettings.Current.Log) return;
        TaskHelper.RunSafely(LogWhenDoneAsync(original, __result));
    }

    private static async Task LogWhenDoneAsync(CardModel original, Task<CardPileAddResult> task)
    {
        try
        {
            var result = await task;
            var from = original?.Id.Entry ?? "?";
            var to = result.cardAdded?.Id.Entry ?? "?";
            ModLog.Info($"[Transform] {from} → {to}", 1);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Transform] 记录失败: " + ex.Message, 1);
        }
    }
}
