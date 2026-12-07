using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TrueRandom;

/// <summary>
///     结果记录表 —— 整个模组的核心。
///
/// ## 一句话
///     「随机只发生一次；出了结果就记下来；读档回来读的是记录，不是重新掷。」
///
/// ## 为什么必须有它
///     原版把 <c>Rng</c> 的 <c>counter</c> 与 <c>MegaRandom</c> 状态整份写进存档（<c>SerializableRng</c>），
///     所以读档后随机序列精确复原 —— 这是 SL 能重放的根。把随机源换成真随机只能做到
///     「读档后结果不一样」，而那恰好是玩家想要的：SL 重掷。
///     要反过来（**已发生的不许变、没发生的才真随机**），就必须有一份「已经掷过的结果」的留痕，
///     而且它必须活得比存档久 —— 存档回退到掷之前，记录不能跟着退。
///
/// ## 键为什么这样写
///     键是「决策点」的稳定坐标，读档前后必须算得一模一样：
///       room   : a{幕}-c{列},{行}-f{层}:{流名}        进入房间时播种
///       combat : a{幕}-c{列},{行}-f{层}-n{本房间第几场}:shuffle   战斗开始那次洗牌
///       turn   : {combat}:turn{回合}:shuffle          第二回合起每回合的重排
///       intent : {combat}:turn{回合}:{怪物#序}:{本回合第几次}
///     坐标全部来自存档里已有的字段（CurrentMapCoord / CurrentActIndex / TotalFloor），
///     所以读档后重新算出来的键不变，记录才命得中。
///
/// ## 落盘
///     <c>&lt;mods&gt;\TrueRandom\ledger\&lt;种子&gt;.json</c>，内容 <c>{ "&lt;key&gt;": "&lt;值&gt;" }</c>。
///     每产生一条新记录就原子写一次（临时文件 + 覆盖移动）。一局几百条，开销可忽略。
///     换局（种子变了）自动换文件；旧文件保留最近若干份，避免无限堆积。
/// </summary>
internal static class Ledger
{
    private static readonly object Gate = new();

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private static Dictionary<string, string> _entries = new(StringComparer.Ordinal);
    private static string? _path;
    private static string? _identity;
    private static string _root = string.Empty;

    private const int MaxKeptFiles = 20;

    internal static bool Ready => _path != null;

    internal static int Count
    {
        get
        {
            lock (Gate) return _entries.Count;
        }
    }

    /// <summary>记录表所在的根目录（&lt;mods&gt;\TrueRandom\ledger）。</summary>
    internal static void ConfigureRoot(string modDirectory)
    {
        _root = Path.Combine(modDirectory, "ledger");
        try
        {
            Directory.CreateDirectory(_root);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Ledger] 无法创建记录目录: " + ex.Message, 1);
            _root = string.Empty;
        }
    }

    /// <summary>
    ///     绑定到一局。同一 <paramref name="identity" /> 重复调用是空操作（读档后会多次走到这里）。
    ///     身份变了 = 新的一局 → 换文件。
    /// </summary>
    internal static void Begin(string identity)
    {
        if (string.IsNullOrEmpty(_root)) return;

        lock (Gate)
        {
            if (_identity == identity && _path != null) return;

            var path = Path.Combine(_root, Sanitize(identity) + ".json");
            _entries = LoadFile(path);
            _path = path;
            _identity = identity;
            ModLog.Info($"[Ledger] {identity} → {Path.GetFileName(path)}（既有 {_entries.Count} 条记录）", 1);
        }

        PruneOldFiles();
    }

    internal static void Reset()
    {
        lock (Gate)
        {
            _entries = new Dictionary<string, string>(StringComparer.Ordinal);
            _path = null;
            _identity = null;
        }
    }

    /// <summary>取已有记录；没有则返回 null。**不会**产生新记录。</summary>
    internal static string? TryGet(string key)
    {
        lock (Gate) return _entries.TryGetValue(key, out var v) ? v : null;
    }

    /// <summary>写入 / 覆盖一条记录，并立即落盘。</summary>
    internal static void Set(string key, string value)
    {
        lock (Gate)
        {
            _entries[key] = value;
            FlushLocked();
        }
    }

    /// <summary>
    ///     取一个种子：有记录用记录，没有就现掷一个真随机种子并记下来。
    ///     同一决策点在读档前后拿到的一定是同一个种子。
    ///     <paramref name="hit" /> 回报这次是「命中记录」还是「新建」——日志与排障要看这个区别。
    /// </summary>
    internal static ulong Seed(string key, out bool hit)
    {
        lock (Gate)
        {
            if (_entries.TryGetValue(key, out var text) &&
                ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
            {
                hit = true;
                return parsed;
            }

            var fresh = MegaCrit.Sts2.Core.Random.Rng.CreateChaoticSeed();
            _entries[key] = fresh.ToString("x16", CultureInfo.InvariantCulture);
            FlushLocked();
            hit = false;
            return fresh;
        }
    }

    /// <summary>取一个种子（不关心是否命中）。</summary>
    internal static ulong Seed(string key)
    {
        return Seed(key, out _);
    }

    /// <summary>诊断用：列出某个前缀下的键（只读）。</summary>
    internal static IReadOnlyList<string> KeysWithPrefix(string prefix)
    {
        lock (Gate)
        {
            return _entries.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        }
    }

    /// <summary>
    ///     局面指纹：<c>{战斗键}:turn{N}:sig</c>。
    ///     与上一次同一回合的指纹不同，说明玩家在更早的回合走了一条新路线（SL 后换了动作），
    ///     后续那些「已经掷过」的记录就不该再套用。
    ///     返回 true 时表里已换成新指纹。
    /// </summary>
    internal static bool SignatureChanged(string combatKey, int turnNo, string signature)
    {
        var key = combatKey + ":turn" + turnNo.ToString(CultureInfo.InvariantCulture) + ":sig";
        lock (Gate)
        {
            if (_entries.TryGetValue(key, out var old))
            {
                if (old == signature) return false;
                _entries[key] = signature;
                FlushLocked();
                return true;
            }

            _entries[key] = signature;
            FlushLocked();
            return false;
        }
    }

    /// <summary>把本回合的指纹补回表里（<see cref="ForgetTurnsFrom" /> 会把它一起删掉）。</summary>
    internal static void SetSignature(string combatKey, int turnNo, string signature)
    {
        Set(combatKey + ":turn" + turnNo.ToString(CultureInfo.InvariantCulture) + ":sig", signature);
    }

    /// <summary>
    ///     丢弃某场战斗里**回合号 &gt;= fromTurn** 的全部记录（含指纹）。
    ///     玩家 SL 回去做了一个新动作 = 开了一条新路线，这条路线之后的牌序/意图缓存全部作废，
    ///     重新现掷 —— 否则就是在用旧路线的结果套新路线。
    /// </summary>
    internal static int ForgetTurnsFrom(string combatKey, int fromTurn)
    {
        lock (Gate)
        {
            var prefix = combatKey + ":turn";
            var doomed = _entries.Keys
                .Where(k => k.StartsWith(prefix, StringComparison.Ordinal) && TurnOfKey(k, prefix) >= fromTurn)
                .ToList();

            foreach (var key in doomed) _entries.Remove(key);
            if (doomed.Count > 0) FlushLocked();
            return doomed.Count;
        }
    }

    private static int TurnOfKey(string key, string prefix)
    {
        var start = prefix.Length;
        var end = key.IndexOf(':', start);
        var text = end < 0 ? key.Substring(start) : key.Substring(start, end - start);
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1;
    }

    private static Dictionary<string, string> LoadFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return new Dictionary<string, string>(StringComparer.Ordinal);
            var json = File.ReadAllText(path);
            var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return data == null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(data, StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            ModLog.Warn($"[Ledger] 读取 {Path.GetFileName(path)} 失败，按空表继续: {ex.Message}", 1);
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static void FlushLocked()
    {
        if (_path == null) return;
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_entries, WriteOptions));
            File.Move(tmp, _path, true);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[Ledger] 写盘失败: " + ex.Message, 1);
        }
    }

    private static void PruneOldFiles()
    {
        try
        {
            if (string.IsNullOrEmpty(_root) || !Directory.Exists(_root)) return;
            var files = new DirectoryInfo(_root).GetFiles("*.json")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();
            foreach (var stale in files.Skip(MaxKeptFiles))
            {
                stale.Delete();
            }
        }
        catch
        {
            // 清理失败不影响运行。
        }
    }

    private static string Sanitize(string raw)
    {
        var chars = raw.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        var text = new string(chars);
        if (text.Length > 96) text = text[..96];
        return string.IsNullOrWhiteSpace(text) ? "run" : text;
    }
}
