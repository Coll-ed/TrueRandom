using System;
using System.Reflection;
using MegaCrit.Sts2.Core.Random;

namespace TrueRandom;

/// <summary>
///     <see cref="Rng" /> 的播种接管。
///
/// ## 为什么不能直接 new 一个 Rng 换掉
/// <see cref="MegaCrit.Sts2.Core.Runs.RunRngSet" /> 里存的是 <see cref="Rng" /> 实例，仓库里很多调用点
/// 通过属性每次现取（<c>RunState.Rng.Shuffle</c>），但没有任何保证没有别处把实例缓存成字段。
/// 换实例 = 那些缓存点会继续用旧对象，出现「一半新一半旧」的分裂。所以这里**原地改内部状态**：
///   <c>Rng._random</c>（<see cref="MegaRandom" />）→ <c>Reinitialise(ulong)</c>
///   <c>Rng._counter</c> → 0
/// 两个字段都是 private，用反射取一次并缓存 FieldInfo。
/// </summary>
internal static class RngToolkit
{
    private static readonly FieldInfo? RandomField =
        typeof(Rng).GetField("_random", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? CounterField =
        typeof(Rng).GetField("_counter", BindingFlags.Instance | BindingFlags.NonPublic);

    internal static bool WiringOk => RandomField != null && CounterField != null;

    /// <summary>该 Rng 的当前内部状态是否可读（用于自检日志）。</summary>
    internal static bool CanReseed(Rng? rng)
    {
        return rng != null && RandomField?.GetValue(rng) is MegaRandom;
    }

    /// <summary>原地把 <paramref name="rng" /> 重置到 <paramref name="seed" /> 决定的初始状态。</summary>
    internal static bool Reseed(Rng? rng, ulong seed)
    {
        if (rng == null || RandomField == null) return false;
        try
        {
            if (RandomField.GetValue(rng) is not MegaRandom mega) return false;
            mega.Reinitialise(seed);
            CounterField?.SetValue(rng, 0);
            return true;
        }
        catch (Exception ex)
        {
            ModLog.Warn($"[Rng] 重置失败: {ex.Message}", 1);
            return false;
        }
    }

    /// <summary>一次性的真随机数源（不落表）。</summary>
    internal static Rng Chaotic()
    {
        return new Rng(Rng.CreateChaoticSeed());
    }
}
