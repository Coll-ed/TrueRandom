using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace TrueRandom;

/// <summary>
///     记住「被明确放到抽牌堆顶的牌」。
///
///     每回合重排抽牌堆只该打乱**没人指定过位置**的部分：例如「把弃牌堆的一张牌放到抽牌堆顶」
///     这类效果，其全部意义就是下一张抽到它。整堆乱排会把这个意义抹掉。
///     所以在 <see cref="CardPile.MoveToTopInternal" /> 与 <c>AddInternal(index: 0)</c> 上做记录，
///     重排时把这些牌留在顶部。
///
///     用 <see cref="ConditionalWeakTable{TKey,TValue}" />：牌堆实例每场战斗重建，
///     不持有强引用就不会在长局里堆积。
/// </summary>
internal static class PinnedTracker
{
    private static readonly ConditionalWeakTable<CardPile, HashSet<CardModel>> Table = new();

    internal static void Mark(CardPile pile, CardModel card)
    {
        if (pile == null || card == null) return;
        try
        {
            Table.GetOrCreateValue(pile).Add(card);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Pinned] 记录失败: " + ex.Message, 1);
        }
    }

    internal static HashSet<CardModel>? For(CardPile pile)
    {
        if (pile == null) return null;
        return Table.TryGetValue(pile, out var set) && set.Count != 0 ? set : null;
    }

    internal static void Clear(CardPile pile)
    {
        if (pile == null) return;
        if (Table.TryGetValue(pile, out var set)) set.Clear();
    }
}
