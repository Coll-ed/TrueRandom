using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace TrueRandom.Patches;

/// <summary>
///     记录「被明确放到抽牌堆顶」的牌。
///
/// 回合重排只该打乱没人指定过位置的部分：把牌放到堆顶的效果，意义就是「下一张抽到它」，
/// 整堆乱排会把这份意义抹掉。这里在两个入口上打标记，重排时把它们留在顶部。
///
/// 为什么是这两个入口：
///   · <see cref="CardPile.MoveToTopInternal" /> —— 「把某张牌移到堆顶」的标准通道；
///   · <see cref="CardPile.AddInternal" /> 且 <c>index == 0</c> —— 新牌插到堆顶的通道
///     （<c>CardPileCmd.Add(..., CardPilePosition.Top)</c> 最终走这里）。
/// 本模组自己的重排直接操作后备列表，不经过 AddInternal，所以不会自我标记。
/// </summary>
[HarmonyPatch(typeof(CardPile), nameof(CardPile.MoveToTopInternal))]
internal static class PinOnMoveToTopPatch
{
    private static void Postfix(CardPile __instance, CardModel card)
    {
        try
        {
            if (!TrSettings.Current.KeepPinnedCardsOnTop) return;
            if (__instance == null || card == null) return;
            if (__instance.Type != PileType.Draw) return;
            PinnedTracker.Mark(__instance, card);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Pin] MoveToTop 标记失败: " + ex.Message, 1);
        }
    }
}

/// <summary><see cref="PinOnMoveToTopPatch" /> 的另一半：新牌插到堆顶。</summary>
[HarmonyPatch(typeof(CardPile), nameof(CardPile.AddInternal))]
internal static class PinOnAddTopPatch
{
    private static void Postfix(CardPile __instance, CardModel card, int index)
    {
        try
        {
            if (!TrSettings.Current.KeepPinnedCardsOnTop) return;
            if (index != 0) return;
            if (__instance == null || card == null) return;
            if (__instance.Type != PileType.Draw) return;
            PinnedTracker.Mark(__instance, card);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Pin] AddTop 标记失败: " + ex.Message, 1);
        }
    }
}
