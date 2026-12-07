using System;
using System.Collections.Generic;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;

namespace TrueRandom;

/// <summary>
///     抽牌堆重排。
///
/// ## 为什么要重排
///     <c>CardPileCmd.DrawInternal</c> 取的是 <c>drawPile.Cards.First()</c>：抽牌堆顺序 = 抽牌顺序。
///     一次洗牌就决定了整场战斗的牌序，所以「第一轮固定」的同时，「第二三回合」也被同一份顺序定死了。
///     要做出「第一轮固定、后续未知」，唯一的办法是在回合边界把**还没抽的部分**重新排一次。
///
/// ## 为什么这不改变平衡
///     均匀重排一个集合，与一开始就把它排成均匀随机 —— 对「无放回依次抽取」而言分布完全相同。
///     每回合重排 = 每回合从剩余牌里均匀无放回地抽，与原版一次洗牌的整体分布一致。
///     变的只有**相关性**：读档后不可能再沿着同一条牌序复现后续回合。
///
/// ## 为什么不走 <see cref="CardPile.RandomizeOrderInternal" />
///     那个方法会额外触发 <c>Hook.ModifyShuffleOrder(isInitialShuffle: true)</c>，
///     那是「战斗开始洗牌」的钩子（含瓶装类效果）。这里是回合内的补充重排，不该再触发一次。
///     所以直接操作后备 <c>List&lt;CardModel&gt;</c>，只用同一套 Fisher-Yates。
/// </summary>
internal static class DrawPileReshuffler
{
    private static readonly FieldInfo? CardsField =
        typeof(CardPile).GetField("_cards", BindingFlags.Instance | BindingFlags.NonPublic);

    internal static bool WiringOk => CardsField != null;

    /// <summary>按 <paramref name="seed" /> 重排一个牌堆。返回是否真的动过。</summary>
    internal static bool Reshuffle(CardPile pile, ulong seed)
    {
        if (pile == null || CardsField == null) return false;

        List<CardModel>? list;
        try
        {
            list = CardsField.GetValue(pile) as List<CardModel>;
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Reshuffle] 取不到 _cards: " + ex.Message, 1);
            return false;
        }

        if (list == null || list.Count < 2) return false;

        var pinned = TrSettings.Current.KeepPinnedCardsOnTop ? PinnedTracker.For(pile) : null;
        var head = new List<CardModel>(4);
        var tail = new List<CardModel>(list.Count);

        foreach (var card in list)
        {
            if (pinned != null && pinned.Contains(card))
            {
                head.Add(card);
            }
            else
            {
                tail.Add(card);
            }
        }

        var rng = new Rng(seed);
        for (var i = tail.Count - 1; i > 0; i--)
        {
            var j = rng.NextInt(i + 1);
            (tail[i], tail[j]) = (tail[j], tail[i]);
        }

        list.Clear();
        list.AddRange(head);
        list.AddRange(tail);
        return true;
    }

    /// <summary>
    ///     诊断用：把牌堆顶部 <paramref name="count" /> 张牌的 id 拼成一行。
    ///     用来回答「重排到底生效没有」「玩家看到的手牌是不是就是这堆的顶部」——
    ///     光看日志里的种子无法判断，因为重排之后还可能被别的东西覆盖。
    /// </summary>
    internal static string Describe(CardPile pile, int count)
    {
        if (pile == null) return "<null>";
        try
        {
            var names = new List<string>(count);
            foreach (var card in pile.Cards)
            {
                if (names.Count >= count) break;
                names.Add(card?.Id.Entry ?? "?");
            }

            return names.Count == 0 ? "<空>" : string.Join(",", names);
        }
        catch
        {
            return "<?>";
        }
    }
}
