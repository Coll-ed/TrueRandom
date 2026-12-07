using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrueRandom;

/// <summary>
///     <c>&lt;mods&gt;\TrueRandom\settings.json</c> —— 本模组的全部可调项。
///     文件不存在时启动自动写一份带说明的默认文件；JSON 坏了回落默认值，并在日志里留一行 Error。
///
/// ## 每一项为什么存在
/// - <c>randomizeMainSeed</c>：给每一局换一个**真正随机的主种子**（按局身份落记录表，读档不变）。
///   这一项才是「同一个种子重开还是完全一样」的根治点：原版的事件 Rng、地图布局、遭遇、
///   怪物 Rng 全都是 <c>new Rng(RunState.Rng.Seed + ...)</c> 现算出来的，
///   而那个 Seed 就是 hash(字符串种子) —— 不动它，同种连开必然一模一样。
/// - <c>lockRoomRandomness</c>：进入房间时把 13 条 run 流 + 每个玩家的 4 条流重新播种。
///   种子来自记录表：**第一次进这个房间才现掷**，之后复用 → 房间内的随机结果读档后不变。
///   关掉 = 房间内仍走原版确定性种子。
/// - <c>lockCombatShuffle</c>：战斗开始时的那次洗牌同样走记录表 → 第一轮手牌读档后固定。
/// - <c>reshuffleDrawPileEachTurn</c>：第二回合起，每个回合开始前用真随机重排抽牌堆。
///   这是「第一轮固定、后续未知」的机关：一个均匀洗牌本就决定了整场牌序，
///   不重排的话第二三回合也会被锁死。重排只改顺序、不改牌堆内容，
///   所以每回合手牌仍是「从剩余牌中均匀无放回抽取」，分布与原版完全一致。
/// - <c>keepPinnedCardsOnTop</c>：重排时把被效果明确放到抽牌堆顶的牌留在顶部（不参与重排）。
/// - <c>log</c>：诊断日志（默认关）。
///
/// ## 为什么没有「怪物出招随机」
///     实测 123 个怪物类里只有 21 个使用声明式随机分支（<c>RandomBranchState</c>，带次数/冷却约束），
///     其余是作者为「对应玩家压力曲线」写死的固定链条，那一层没有任何合法性元数据。
///     打乱它等于破坏别人的设计感，且无法保证不产生非法序列 —— 所以本模组**不接管怪物**。
/// </summary>
internal sealed class TrSettings
{
    public bool Enabled { get; set; } = true;

    public bool RandomizeMainSeed { get; set; } = true;

    public bool LockRoomRandomness { get; set; } = true;

    public bool LockCombatShuffle { get; set; } = true;

    public bool ReshuffleDrawPileEachTurn { get; set; } = true;

    public bool KeepPinnedCardsOnTop { get; set; } = true;

    public bool Log { get; set; }

    [JsonIgnore]
    public const string FileName = "settings.json";

    [JsonIgnore]
    public static TrSettings Current { get; private set; } = new();

    private const string DefaultJson = """
    {
      "enabled": true,
      "randomizeMainSeed": true,
      "lockRoomRandomness": true,
      "lockCombatShuffle": true,
      "reshuffleDrawPileEachTurn": true,
      "keepPinnedCardsOnTop": true,
      "log": false,
      "_说明": "enabled = 总开关，关掉就完全走原版确定性种子。randomizeMainSeed = 每局换一个真随机主种子（按局身份落记录表，读档不变）——原版事件、地图、遭遇、怪物 Rng 全从主种子现算，不动它则同种子重开必然一模一样。lockRoomRandomness = 进房间时用记录表里的种子重新播种所有随机流（第一次现掷、之后复用）。lockCombatShuffle = 战斗开始那次洗牌同样记录，第一轮手牌读档后不变。reshuffleDrawPileEachTurn = 第二回合起每回合用真随机重排抽牌堆（只改顺序、不改内容，分布与原版一致）——这是让后续回合不可预知的机关。keepPinnedCardsOnTop = 重排时保留被效果放到牌堆顶的牌。log = 诊断日志。改完重启游戏生效。"
    }
    """;

    internal static void Load(string modDirectory)
    {
        var path = Path.Combine(modDirectory, FileName);
        try
        {
            if (!File.Exists(path))
            {
                TryWriteDefault(path);
                Current = new TrSettings();
                return;
            }

            var text = File.ReadAllText(path);
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            };

            var loaded = JsonSerializer.Deserialize<TrSettings>(text, options);
            Current = loaded ?? new TrSettings();
        }
        catch (Exception ex)
        {
            ModEntry.Logger.Error($"读取 {FileName} 失败，已回落默认值: {ex.Message}", 1);
            Current = new TrSettings();
        }
    }

    private static void TryWriteDefault(string path)
    {
        try
        {
            File.WriteAllText(path, DefaultJson);
        }
        catch
        {
            // 只读目录（工坊缓存）不该拦住运行。
        }
    }
}
