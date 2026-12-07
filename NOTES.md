# 开发笔记 · TrueRandom

记录**为什么这么做**、**否掉了什么**、**踩过什么坑**。面向以后回来改这个模组的自己。

---

## 一、核心机制：结果记录表（Ledger）

### 否掉的方案

- **「每次随机都用真随机，不记录」** —— 读档后什么都能重掷，等于把 SL 变成无限刷。
  而且已经看过的手牌会变，玩家会觉得游戏出 bug。
- **「把结果写进存档」** —— `SerializableRun.ExtraFields` 是**固定字段**的类
  （`StartedWithNeow` / `TestSubjectKills` / `FreedRepy` / `UsedDebugCommand`），
  不是自由字典，且要参与网络包序列化。想塞自定义数据得改存档结构，跨版本必炸。
- **「换一个 Rng 实例替换掉」** —— `RunRngSet.MockRng` 虽然是 public，但换实例后
  任何缓存过旧实例的调用点会继续用旧对象，出现「一半新一半旧」的分裂。
  改为**原地重置内部状态**：`Rng._random.Reinitialise(seed)` + `Rng._counter = 0`（反射）。

### 采用

外部 JSON 记录表：`<mods>\TrueRandom\ledger\<种子>-<哈希>.json`。
键是「决策点的稳定坐标」，读档后重新算出来必须**一模一样**；值是种子（房间播种 / 战斗洗牌）。

判据只有一句：**命中记录就复用，不命中就真随机并记下来。**

### 记录表里放什么、不放什么

| 内容 | 是否落表 | 理由 |
|---|---|---|
| 房间播种（13 条 run 流 + 每玩家 4 条） | ✅ | 事件 / 奖励 / 变化牌要「出了结果就固定」 |
| 战斗开始那次洗牌 | ✅ | 第一轮手牌读档后必须不变 |
| 后续回合的抽牌堆重排 | ❌ | 落了表就变成「第二回合也锁死」，与「后续未知」相反 |

---

## 二、键的设计（正确性全押在这里）

只用存档里已经存在的字段：`CurrentActIndex` / `CurrentMapCoord` / `TotalFloor` / encounter id。

```
room   : a{幕}-c{列},{行}-f{层}:{流名}
combat : {room}-{encounterId}:shuffle
turn   : （不落表，每回合现掷）
```

### 踩过的坑（已修，别再犯）

**坑 1：拿「楼层/坐标是否变化」做惰性重置。**
最初 `RunContext` 在每次取键时都比对房间坐标，变了就清零计数。
问题：战斗中那些字段何时更新不由本模组决定，一旦中途变化，计数器被清零，
后续键全部错位 —— 表现为「读档回来结果变了」。
**修正：重置只发生在两个明确边界 —— 进房事件、战斗开始。**

**坑 2：无条件在 `RoomEntered` 里清零。**

实测顺序**不是**「先进房再开战」：战斗房间的 `RoomEntered` 可能**晚于** `SetUpCombat`。
修复前的记录表顺序就是证据：

```
"combat:a0-c2,1-f2-n1:shuffle"   ← 战斗先建了键
"room:a0-c2,1-f2:UpFront"        ← 房间事件后到
```

若此时无条件清零，刚建好的战斗键会被抹成 `none`：回合重排不触发，日志里却没有任何异常。
**修正：`OnRoomEntered` 里房间键相同就不动任何战斗内状态。**

**坑 3（最隐蔽，实机踩到）：用「本房间第几场」当战斗键。**

最初的键是 `{房间}-n{本房间第几场}`，计数器在每次 `SetUpCombat` 里 +1。
单独玩原版 encounter 时一切正常，但**带模组 encounter 时同一个房间会连续触发两次 `SetUpCombat`**：

```
Creating NCombatRoom ... encounter=ACTSFROMTHEPAST-JAW_WORM_WEAK
[Combat] a0-c4,1-f2-n1 洗牌种子 新建 b1938...
Creating NCombatRoom ... encounter=ACTSFROMTHEPAST-JAW_WORM_WEAK
[Combat] a0-c4,1-f2-n2 洗牌种子 新建 eaf3d...
```

于是手牌取决于「这次房间被建了几次」。读档重进与首次进入的次数不同 → 键不同 → 现掷新种子 →
**第一轮手牌不固定**，而日志里没有任何异常。

**修正：键改为 `{房间}-{encounterId}`**，与调用次数解耦。修复后验证：

```
第一次： [Combat] a0-c4,1-f2-ACTSFROMTHEPAST-JAW_WORM_WEAK 洗牌种子 新建 7ce08039e7a49a98
重载后： [Combat] a0-c4,1-f2-ACTSFROMTHEPAST-JAW_WORM_WEAK 洗牌种子 命中记录 7ce08039e7a49a98
```

教训：**键里不许出现「这是第几次调用」**，只能出现存档里稳定存在的状态。

**坑 4：后续回合的种子必须先落表，再谈随机。**

走过一段弯路：一度把 `turn{N}:shuffle` 从记录表里拿掉，想让第二三回合每次重载都重新掷。
**这是错的**，理由不是「随机不随机」，而是**时间线一致性**：

> 第二回合如果有抽牌效果（过牌），它同样从这副牌堆里取牌。
> 顺序一变，本该第三回合才拿到的攻击牌就可能被第二回合的过牌提前抽走，
> 整场战斗的走向就全变了 —— 那是逻辑错乱，不是随机。

所以后续回合的种子**必须**落表：同一回合号 → 同一副顺序 → 读档原样复现。
「未知」的意思是「你还没经历过所以不知道」，不是「重载就换一批」。

另外键里的回合号必须用**游戏自己的** `PlayerCombatState.TurnNumber`，
不能用本模组的计数器：读档时游戏可能重放若干回合、也可能直接恢复到某一回合，
计数器会与实际回合错位。

---

## 三、抽牌：为什么是「每回合重排」而不是「按概率抽」

`CardPileCmd.DrawInternal` 抽的是 `drawPile.Cards.First()` —— 抽牌堆顺序就是抽牌顺序。
一次洗牌决定整场，所以「第一轮固定」的同时第二三回合也被同一份顺序钉死了。

要做出「第一轮固定、后续未知」，只能在回合边界把**还没抽的部分**重排。

- 不改分布：均匀重排 ≡ 一开始就均匀洗好（对无放回抽取而言分布相同），改的只有相关性。
- 不走 `CardPile.RandomizeOrderInternal`：它会再触发一次 `Hook.ModifyShuffleOrder(isInitialShuffle: true)`，
  那是「战斗开始洗牌」的钩子（瓶装类效果），回合内重排不该重复触发。直接操作后备 `_cards` 列表。
- 保护堆顶牌：`MoveToTopInternal` / `AddInternal(index:0)` 上打标记，重排时留在顶部。

---

## 四、怪物：为什么**不做**（曾实现，已撤）

| 状态 | 性质 | 结论 |
|---|---|---|
| `RandomBranchState` | 作者声明为随机，合法性由 `GetStateWeight` 保证 | 曾接管，**已撤** |
| `MoveState` | `FollowUpStateId` 是写死的链条，**没有任何合法性元数据** | 不能动 |
| `ConditionalBranchState` | 按血量等条件走阶段，是设计逻辑不是随机 | 更不能动 |

**实测统计：123 个怪物类里只有 21 个使用 `RandomBranchState`，另 102 个是固定链条
（其中 32 个带跨招式记忆字段，14 个带阶段门）。**

### 为什么最终撤掉

1. **那 102 个不是「没写好」，是作者故意排的压力曲线。** 固定链条里每一条边都对应
   「这一回合玩家该承受什么」，打乱它等于否定设计，而不是增加深度。
2. **没有合法性元数据就保证不了正确性。** 合法性藏在每个招式的 `onPerform` 里，
   而实测招式是 `private async Task X(...)`，真正代码在编译器生成的 `<X>d__N.MoveNext()`，
   状态多半经**属性 setter** 写入 —— 静态分析的链条不可控。
3. **做过但不值得保留**：类名白名单（模组怪物覆盖不到，必然错）；IL 读写集分析（工程量大）；
   图可达性 + 运行时写入集学习（能保证不崩，保证不了符合设计）。

保留的是**房间播种**这一层：`MonsterAi` 流同样被重新播种，出招不再能被种子预知，
但模式本身仍是设计好的。

---

## 五、验证方法（可复现）

```powershell
pwsh -File build.ps1
pwsh -File tools\verify-reference.ps1     # 17 项反射接线点断言
pwsh -File install.ps1 -Apply
# 启动只能走 Steam：Start-Process 'steam://rungameid/2868840'
# 关闭只能 CloseMainWindow —— Stop-Process 强杀会在日志里留 leaked 资源
```

看证据的地方：

- 启动日志：`%APPDATA%\SlayTheSpire2\logs\godot.log` 里搜 `TrueRandom`
  - `Patch self-check: ... 挂了 4 个方法` + 4 条「已由 TrueRandom 挂上」
  - 两条 `Wiring: ... 反射成功`
- 记录表：`<mods>\TrueRandom\ledger\*.json`
  - 进房后 16 条 `room:...` 种子
  - 进战斗后 `combat:...-{encounter}:shuffle`
- 关键一行：`[Combat] ... 洗牌种子 命中记录 / 新建`
  —— 重进同一场战斗必须是「命中记录」，否则就是键不稳定。
- `[Turn] 第 N 回合重排 ...（新种子 xxxx）`：每次重载都应不同。

---

## 六、性能与副作用

- 每次产生新记录写一次盘（临时文件 + 覆盖移动），一局几十条，单条几 KB，可忽略。
  写在主线程，但都在「战斗/房间」边界，不在逐帧路径上。
- 重排是 O(n) 的 Fisher-Yates，n = 抽牌堆大小（通常 < 30）。
- 不新增任何逐帧补丁；`StartTurn` / `SetUpCombat` 都是一次性调用。
- `PinnedTracker` 用 `ConditionalWeakTable`，牌堆实例每场重建，不会在长局里堆积。

---

## 七、主种子覆盖（2026-12-07，根治「同种连开完全一致」）

### 症状

用**同一个字符串种子**重开一局，先古赐福 / 事件 / 地图全都和上一局一模一样。
不是「接近」，是完全一致。

### 根因（有源码依据）

原版所有「从主种子现算」的 Rng 都写成 `new Rng(RunState.Rng.Seed, ...)`：

| 位置 | 内容 |
|---|---|
| `EventModel.BeginEvent:241` | 事件 Rng（含**先古赐福**） |
| `StandardActMap:117` | 每一幕的地图布局 |
| `EncounterModel:265` | 遭遇 |
| `CombatState:514` | 每只怪物的 Rng |
| `Rng.cs:62` | 按 (玩家, 内容 Id) 取 Rng 的通用构造 |

而 `RunRngSet.Seed` 只有一个来源：

```csharp
Seed = StringHelper.GetDeterministicHashCode(seed);   // RunRngSet 构造函数
```

**所以同一个字符串种子 → 同一个 Seed → 上表全部一模一样。**
之前的「进房间重播种 17 条流」只覆盖 `_rngs` 里那几条流，
碰不到这些从主种子现算出来的 Rng —— 这就是反复修不好真随机的原因。

### 否掉的方案

- **逐个补丁 EventModel / ActMap / Encounter / CombatState** —— 四处参数拼法各不相同，
  容易漏，而且 vanilla 以后再加一处就漏一处。
- **改 `RunRngSet.Seed` 的 backing field** —— 会让内存里的值和存档里的
  `SerializableRunRngSet.Seed`（字符串）不再对应，属于自找麻烦。
- **把覆盖值写进 `ExtraRunFields`** —— 那是固定字段类（`StartedWithNeow` 之类），
  不是自由字典，加字段要改生成的序列化上下文，跨版本必炸。

### 采用

**只覆盖 getter**：`[HarmonyPatch(typeof(RunRngSet), nameof(RunRngSet.Seed), MethodType.Getter)]`
→ `MainSeed.Resolve(raw)`。

- 覆盖值按**本局身份**（`种子-哈希-开局时间`）落进记录表 → 读档不变、重开必变；
- backing field 不动，存档里存的仍是字符串 `StringSeed`，`LoadFromSerializable` 也只比较字符串
  → **没有任何持久化数据前后不一致**；
- 递归防护两道：`RunKeys.RawSeed` 直接读 `<Seed>k__BackingField`（不触发补丁），
  外加 getter 里的 `[ThreadStatic] _busy`。

### 顺带修正

`RunIdentity` 之前只有 `种子-哈希`，同种重开会复用同一个记录文件 —— 已补上
`RunManager._startTime`（`SetUpNewSingleplayer` 传 `DateTimeOffset.UtcNow.ToUnixTimeSeconds()`，
存档里的 `StartTime` 会恢复它）。

### 怎么验证

`settings.json` 里 `log: true` 时，每局第一次读主种子会打一行：

```
[Seed] 主种子 新建 xxxxxxxxxxxxxxxx（原版会是 yyyyyyyyyyyyyyyy）
```

- **同一种子开两局** → 两行的「新建」值必须不同；
- **同一局读档** → 必须变成「命中记录」，且值与读档前一致。

---

## 八、还没做

- `settings.json` 的 `log` 目前为排障期临时打开，稳定后应改回 `false`。
- 地图布局现在随主种子变了，但**同一局内**换幕时仍走 `SavedMapsToLoad`，属于原版行为，未改动。
