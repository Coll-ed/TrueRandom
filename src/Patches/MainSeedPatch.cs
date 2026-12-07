using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Runs;

namespace TrueRandom.Patches;

/// <summary>
///     把 <c>RunRngSet.Seed</c> 的读取接管到 <see cref="MainSeed" />。
///
/// ## 为什么打在 getter 上
///     原版所有「从主种子现算」的 Rng 都写成 <c>new Rng(RunState.Rng.Seed, ...)</c> / <c>+ ...</c>
///     （事件、地图、遭遇、怪物 Rng，见 <see cref="MainSeed" /> 的清单）。
///     逐个打补丁既容易漏，也要处理各家不同的参数拼法；
///     而它们**唯一的共同入口就是读这个属性**，所以在这里换一次值，全部派生点一次性生效。
///
/// ## 递归防护
///     身份串里含原始种子值，`MainSeed.Resolve` → `RunKeys` → 读原始种子。
///     <see cref="RunKeys" /> 走的是 backing field，不触发本补丁；
///     这里的 <c>_busy</c> 是第二道保险：万一有别的路径绕回来，直接放行原值而不是栈溢出。
/// </summary>
[HarmonyPatch(typeof(RunRngSet), nameof(RunRngSet.Seed), MethodType.Getter)]
internal static class MainSeedPatch
{
    [ThreadStatic] private static bool _busy;

    [HarmonyPostfix]
    private static void Postfix(ref ulong __result)
    {
        if (_busy) return;

        _busy = true;
        try
        {
            var replaced = MainSeed.Resolve(__result);
            if (replaced.HasValue) __result = replaced.Value;
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Seed] 主种子覆盖失败，本局按原版种子继续: " + ex.Message, 1);
        }
        finally
        {
            _busy = false;
        }
    }
}
