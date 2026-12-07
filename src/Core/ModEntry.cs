using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Runs;
using TrueRandom.Patches;

namespace TrueRandom;

[ModInitializer("Initialize")]
public static class ModEntry
{
    internal const string ModId = "TrueRandom";

    internal static Logger Logger { get; } = new Logger(ModId, (LogType)0);

    internal static string ModDirectory { get; private set; } = ".";

    public static void Initialize()
    {
        ModDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
        TrSettings.Load(ModDirectory);
        ModLog.Enabled = TrSettings.Current.Log;
        Ledger.ConfigureRoot(ModDirectory);

        var settings = TrSettings.Current;

        // 下面这行**不受 log 开关影响**：它是「装没装上、开没开」的安装状态，一次启动一行。
        Logger.Info($"Loaded {ModId} v{typeof(ModEntry).Assembly.GetName().Version}: " +
                    $"enabled={settings.Enabled}, mainSeed={settings.RandomizeMainSeed}, " +
                    $"roomRng={settings.LockRoomRandomness}, " +
                    $"combatShuffle={settings.LockCombatShuffle}, turnReshuffle={settings.ReshuffleDrawPileEachTurn}", 1);

        if (!settings.Enabled)
        {
            Logger.Info("enabled=false — 完全走原版确定性种子，本模组不打任何补丁。", 1);
            return;
        }

        RoomRngHook.Attach();

        var harmony = new Harmony(ModId);
        try
        {
            harmony.PatchAll();
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(ModId);
            Logger.Error($"{ModId} 补丁安装失败（已全部回滚，游戏按原版运行）: {ex}", 1);
            return;
        }

        LogSelfCheck(harmony);
    }

    /// <summary>
    ///     补丁自检：Harmony 的 <c>PatchAll()</c> 只挂带 <c>[HarmonyPatch]</c> 的类，缺特性会**静默跳过**。
    ///     写错时运行期一次都不执行、又没有任何报错 —— 所以启动时把「到底挂上没有」写成日志。
    ///     同样的道理，反射取不到的私有成员不会崩，只会让功能悄悄回落原版，这里一并报出来。
    /// </summary>
    private static void LogSelfCheck(Harmony harmony)
    {
        try
        {
            var patched = harmony.GetPatchedMethods().Count();
            Logger.Info($"Patch self-check: {ModId} 挂了 {patched} 个方法。", 1);

            ReportPatched(harmony, typeof(CombatManager), nameof(CombatManager.SetUpCombat), "战斗开始洗牌接管");
            ReportPatched(harmony, typeof(CombatManager), "StartTurn", "回合抽牌堆重排");
            ReportPatched(harmony, typeof(CardPile), nameof(CardPile.MoveToTopInternal), "堆顶牌标记");
            ReportPatched(harmony, typeof(CardPile), nameof(CardPile.AddInternal), "堆顶牌标记");

            // 属性 getter 不能用 AccessTools.Method 按名字找，单独走一次。
            var seedGetter = typeof(RunRngSet).GetProperty(nameof(RunRngSet.Seed))?.GetGetMethod();
            ReportPatchedMethod(harmony, seedGetter, "主种子覆盖（事件/地图/遭遇/怪物 Rng 的总开关）");

            if (RngToolkit.WiringOk)
            {
                Logger.Info("Wiring: Rng._random / _counter 反射成功，播种接管可用。", 1);
            }
            else
            {
                Logger.Error("Wiring: 找不到 Rng._random 或 _counter —— 房间/战斗/回合的播种全部会回落原版。", 1);
            }

            if (DrawPileReshuffler.WiringOk)
            {
                Logger.Info("Wiring: CardPile._cards 反射成功，回合重排可用。", 1);
            }
            else
            {
                Logger.Error("Wiring: 找不到 CardPile._cards —— 回合重排会一直回落到原版牌序。", 1);
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn("Patch self-check 无法执行: " + ex.Message, 1);
        }
    }

    private static void ReportPatched(Harmony harmony, Type owner, string methodName, string what)
    {
        var target = AccessTools.Method(owner, methodName);
        ReportPatchedMethod(harmony, target, $"{owner.Name}.{methodName} —— {what}");
    }

    private static void ReportPatchedMethod(Harmony harmony, MethodInfo? target, string what)
    {
        if (target == null)
        {
            Logger.Error($"Patch self-check: 找不到目标方法 —— {what} 未安装。", 1);
            return;
        }

        var info = Harmony.GetPatchInfo(target);
        if (info != null && info.Owners.Contains(ModId))
        {
            Logger.Info($"Patch self-check: {what} 已由 {ModId} 挂上。", 1);
            return;
        }

        Logger.Error($"Patch self-check: {what} 未被 {ModId} 挂上 —— 会回落到原版。", 1);
    }
}
