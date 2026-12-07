# TrueRandom 反射接线核验
#
# 本模组大量依赖「运行期反射取私有成员」：
#   Rng._random / Rng._counter       —— 播种接管
#   CardPile._cards                  —— 回合抽牌堆重排
#   RandomBranchState.GetStateWeight —— 意图合法性沿用游戏本体
#   CombatManager._turnState         —— StartTurn 里拿当前 CombatState（形参类型是 internal）
# 任何一处名字变了，功能都会**静默回落原版**而不会报错。
# 所以这里直接对真实的 sts2.dll 做一次断言，启动前就能知道接没接上。
#
# 用法： pwsh -File tools\verify-reference.ps1
param(
    [string]$GameDir = 'D:\Steam\steamapps\common\Slay the Spire 2'
)
$ErrorActionPreference = 'Stop'
$flags = [System.Reflection.BindingFlags]'Instance,Static,Public,NonPublic'

$dll = Join-Path $GameDir 'SlayTheSpire2_Data\Managed\sts2.dll'
if (-not (Test-Path $dll)) {
    # 备用：工作区 _refs 里那份（与安装目录同一版本）
    $dll = Join-Path $PSScriptRoot '..\..\_refs\game\sts2.dll'
}
if (-not (Test-Path $dll)) { throw "找不到 sts2.dll: $dll" }
Write-Output "target: $((Resolve-Path $dll).Path)"

# 依赖先入场，否则 GetType 会因为解析不到类型而返回 $null
foreach ($dep in 'GodotSharp.dll', '0Harmony.dll') {
    $p = Join-Path (Split-Path $dll) $dep
    if (Test-Path $p) { [void][System.Reflection.Assembly]::LoadFrom($p) }
}
$asm = [System.Reflection.Assembly]::LoadFrom($dll)

$results = New-Object System.Collections.Generic.List[object]

function Check($name, [scriptblock]$probe) {
    try {
        $ok = & $probe
        $results.Add([pscustomobject]@{ 项目 = $name; 结果 = $(if ($ok) { 'OK' } else { 'MISSING' }) })
    } catch {
        $results.Add([pscustomobject]@{ 项目 = $name; 结果 = "ERROR: $($_.Exception.Message)" })
    }
}

Check 'Rng 类型' { $null -ne $asm.GetType('MegaCrit.Sts2.Core.Random.Rng') }

Check 'Rng._random (MegaRandom)' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Random.Rng')
    $f = $t.GetField('_random', $flags)
    $f -and $f.FieldType.FullName -eq 'MegaCrit.Sts2.Core.Random.MegaRandom'
}

Check 'Rng._counter' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Random.Rng')
    $f = $t.GetField('_counter', $flags)
    $f -and $f.FieldType -eq [int]
}

Check 'MegaRandom.Reinitialise(ulong)' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Random.MegaRandom')
    $null -ne $t.GetMethod('Reinitialise', $flags, $null, [Type[]]@([ulong]), $null)
}

Check 'Rng.CreateChaoticSeed()' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Random.Rng')
    $null -ne $t.GetMethod('CreateChaoticSeed', $flags, $null, [Type[]]@(), $null)
}

Check 'RunRngSet.GetRng(RunRngType)' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Runs.RunRngSet')
    $null -ne $t.GetMethod('GetRng', $flags)
}

Check 'PlayerRngSet.GetRng(PlayerRngType)' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Random.PlayerRngSet')
    $null -ne $t.GetMethod('GetRng', $flags)
}

Check 'CardPile._cards (List<CardModel>)' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Entities.Cards.CardPile')
    $f = $t.GetField('_cards', $flags)
    $f -and $f.FieldType.Name -eq 'List`1'
}

Check 'CardPile.MoveToTopInternal(CardModel)' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Entities.Cards.CardPile')
    $null -ne $t.GetMethod('MoveToTopInternal', $flags)
}

Check 'CardPile.AddInternal(CardModel,int,bool)' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Entities.Cards.CardPile')
    $m = $t.GetMethods($flags) | Where-Object { $_.Name -eq 'AddInternal' }
    $m -and ($m[0].GetParameters().Count -eq 3)
}

Check 'CombatManager.SetUpCombat(CombatState)' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Combat.CombatManager')
    $null -ne $t.GetMethod('SetUpCombat', $flags)
}

Check 'CombatManager.StartTurn (private)' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Combat.CombatManager')
    $null -ne $t.GetMethod('StartTurn', $flags)
}

Check 'CombatManager._turnState' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Combat.CombatManager')
    $null -ne $t.GetField('_turnState', $flags)
}

Check 'CombatTurnState.State 属性' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Combat.CombatTurnState')
    $null -ne $t.GetProperty('State', $flags)
}

Check 'RunManager.RoomEntered 事件' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Runs.RunManager')
    $null -ne $t.GetEvent('RoomEntered', $flags)
}

Check 'RunManager.RunStarted 事件' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Runs.RunManager')
    $null -ne $t.GetEvent('RunStarted', $flags)
}

Check 'RunManager.DebugOnlyGetState()' {
    $t = $asm.GetType('MegaCrit.Sts2.Core.Runs.RunManager')
    $null -ne $t.GetMethod('DebugOnlyGetState', $flags)
}

$results | Format-Table -AutoSize | Out-String -Width 120 | Write-Output

$bad = $results | Where-Object { $_.结果 -ne 'OK' }
if ($bad) {
    Write-Output "FAIL: $($bad.Count) 项未通过"
    exit 1
}
Write-Output "PASS: 全部 $($results.Count) 项接线点存在"
