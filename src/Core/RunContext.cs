using System;
using MegaCrit.Sts2.Core.Runs;

namespace TrueRandom;

/// <summary>
///     当前这一局的运行时坐标：**稳定键**依赖它们，所以这里的计数必须在读档后重新算出同样的值。
///
/// ## 关键约束：一场战斗之内，键的构成部分一个都不许变
///     战斗键里带着「本房间第几场」。它一旦在战斗中途被重置，后续记录就全部错位 ——
///     表现为「读档回来结果变了」，正好破坏本模组的全部意义。
///     所以重置只发生在两个明确边界上：
///       · 进入房间（<see cref="RunManager.RoomEntered" /> 事件）—— 清空战斗序号；
///       · 战斗开始（<see cref="BeginCombat" />）—— 推进本房间的战斗序号、清零回合计数。
///     绝不在战斗中按 «楼层数/房间坐标是否变化» 做惰性重置：那些字段在战斗前后
///     何时更新不由本模组决定，拿它当哨兵等于把正确性押在别人的调用顺序上。
/// </summary>
internal static class RunContext
{
    private static string _roomKey = string.Empty;
    private static int _playerTurn;

    internal static IRunState? State { get; private set; }

    internal static string CombatKey { get; private set; } = "none";

    internal static bool InCombat => CombatKey != "none";

    internal static int PlayerTurn => _playerTurn;

    internal static void Attach(IRunState rs)
    {
        State = rs;
    }

    internal static IRunState? Resolve()
    {
        if (State != null) return State;
        try
        {
            State = RunManager.Instance.DebugOnlyGetState();
        }
        catch
        {
            State = null;
        }

        return State;
    }

    internal static void Reset()
    {
        State = null;
        _roomKey = string.Empty;
        _playerTurn = 0;
        CombatKey = "none";
    }

    /// <summary>进入房间：清空本房间的战斗序号。</summary>
    /// <remarks>
    ///     **只在「确实换了房间」时重置。** 实测顺序并不总是「先进房再开战」：
    ///     战斗房间的 <c>RoomEntered</c> 事件可能在 <c>SetUpCombat</c> **之后**才到，
    ///     若这里无条件清零，会把刚建立好的战斗键抹成 <c>none</c> ——
    ///     表现为回合重排不触发，而且日志里没有任何异常，只有空记录表。
    ///     所以房间键相同就视为「已经对齐」，不动任何战斗内状态。
    /// </remarks>
    internal static void OnRoomEntered(IRunState rs)
    {
        State = rs;
        var room = RunKeys.Room(rs);
        if (room == _roomKey) return;

        _roomKey = room;
        _playerTurn = 0;
        CombatKey = "none";
    }

    /// <summary>战斗开始：生成战斗键（房间 + encounter），清零回合计数。</summary>
    /// <remarks>
    ///     **不再累加「本房间第几场」**：同一个房间可能连续触发多次 <c>SetUpCombat</c>
    ///     （带模组 encounter 时实测如此），用调用次数当键会让手牌取决于「房间被建了几次」，
    ///     而读档重进与首次进入的次数未必相同 —— 那正是「SL 后第一轮不固定」的根因。
    /// </remarks>
    internal static string BeginCombat(IRunState rs, string encounterId)
    {
        State = rs;
        var room = RunKeys.Room(rs);
        if (room != _roomKey)
        {
            // 换房事件没走到（读档等）时的兜底：只在这一刻对齐一次。
            _roomKey = room;
        }

        _playerTurn = 0;
        CombatKey = RunKeys.Combat(rs, encounterId);
        return CombatKey;
    }

    /// <summary>玩家侧回合开始：序号 +1 并返回。</summary>
    internal static int BeginPlayerTurn(IRunState rs)
    {
        State = rs;
        _playerTurn++;
        return _playerTurn;
    }
}

