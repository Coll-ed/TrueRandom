using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Rngs;
using MegaCrit.Sts2.Core.Runs;

namespace TrueRandom.Patches;

/// <summary>
///     进入房间时重新播种全部随机流。
///
/// ## 这一层解决什么
///     原版整局的所有随机都从 <c>RunRngSet.Seed</c>（= hash(字符串种子)）派生，
///     所以「这一局会遇到什么」在开局那一刻就定了 —— 这也是为什么读档能精确重放。
///     进房间时把 13 条 run 流 + 每个玩家的 4 条流整体重置成记录表里的种子：
///       · 第一次进这个房间 → 现掷 17 个真随机种子并落表；
///       · 读档再进同一个房间 → 命中记录，同一批种子 → **房间内的随机结果不变**。
///     于是「随机是真随机」与「已发生的结果不能重掷」同时成立。
///
/// ## 为什么触发点选在事件上而不是打补丁
///     <c>RunManager.RoomEntered</c> 是公开事件，覆盖商店/事件/火堆/宝箱/战斗全部房间类型，
///     比逐个补房间类的构造函数稳得多，也不会漏掉 mod 加的房间。
///
/// ## 键里带着房间坐标
///     键 = <c>room:a{幕}-c{列},{行}-f{层}:{流名}</c>。坐标全部来自存档字段，读档后算出来一模一样。
/// </summary>
internal static class RoomRngHook
{
    private static bool _attached;

    internal static void Attach()
    {
        if (_attached) return;
        _attached = true;

        RunManager.Instance.RunStarted += OnRunStarted;
        RunManager.Instance.RoomEntered += OnRoomEntered;
        ModLog.Status($"[TrueRandom] 已挂接 RunManager.RunStarted / RoomEntered。");
    }

    private static void OnRunStarted(RunState state)
    {
        try
        {
            if (state == null) return;
            RunContext.Attach(state);
            MainSeed.Forget();
            Ledger.Begin(RunKeys.RunIdentity(state));
            ModLog.Info($"[Run] 开局 {RunKeys.RunIdentity(state)}", 1);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Run] RunStarted 处理异常: " + ex.Message, 1);
        }
    }

    private static void OnRoomEntered()
    {
        try
        {
            var runState = RunManager.Instance.DebugOnlyGetState();
            if (runState == null) return;

            // 换房是唯一合法的「战斗内计数清零」时机之一（另一个是战斗开始）。
            // 这一步不受开关影响：即便关了房间播种，战斗键也必须跟着房间走。
            RunContext.Attach(runState);
            RunContext.OnRoomEntered(runState);
            Ledger.Begin(RunKeys.RunIdentity(runState));

            var settings = TrSettings.Current;
            if (!settings.Enabled || !settings.LockRoomRandomness) return;

            var roomKey = RunKeys.Room(runState);
            var reseeded = 0;

            foreach (var type in RunRngTypes)
            {
                if (RngToolkit.Reseed(runState.Rng.GetRng(type), Ledger.Seed($"room:{roomKey}:{type}")))
                {
                    reseeded++;
                }
            }

            var players = runState.Players;
            for (var slot = 0; slot < players.Count; slot++)
            {
                var player = players[slot];
                var playerSlot = SafeSlotIndex(runState, player, slot);                foreach (var type in PlayerRngTypes)
                {
                    if (RngToolkit.Reseed(player.PlayerRng.GetRng(type),
                            Ledger.Seed($"room:{roomKey}:p{playerSlot}:{type}")))
                    {
                        reseeded++;
                    }
                }
            }

            ModLog.Info($"[Room] {roomKey} 重新播种 {reseeded} 条随机流", 1);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Room] 播种异常，本房间回落原版: " + ex.Message, 1);
        }
    }

    private static int SafeSlotIndex(RunState runState, Player player, int fallback)
    {
        try
        {
            return runState.GetPlayerSlotIndex(player);
        }
        catch
        {
            return fallback;
        }
    }

    private static readonly RunRngType[] RunRngTypes = (RunRngType[])Enum.GetValues(typeof(RunRngType));

    private static readonly PlayerRngType[] PlayerRngTypes = (PlayerRngType[])Enum.GetValues(typeof(PlayerRngType));
}
