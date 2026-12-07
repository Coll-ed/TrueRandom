# 把源码构建的 TrueRandom 装成本地 mod（不依赖工坊）
#
# 用法：
#   pwsh -File install.ps1            # 只检查，不动文件（默认 dry-run）
#   pwsh -File install.ps1 -Apply     # 真的复制到 mods\TrueRandom\
param(
    [string]$Source = 'D:\AI\AI实验室\杀戮尖塔2mod开发\TrueRandom\dist\TrueRandom',
    [string]$ModsDir = 'D:\Steam\steamapps\common\Slay the Spire 2\mods',
    [switch]$Apply
)
$ErrorActionPreference = 'Stop'
$target = Join-Path $ModsDir 'TrueRandom'

foreach ($p in $Source, $ModsDir) { if (-not (Test-Path $p)) { throw "路径不存在: $p（先跑 build.ps1）" } }

Write-Output "source : $Source"
Write-Output "target : $target"

$files = Get-ChildItem $Source -File
Write-Output ("待复制: " + (($files | ForEach-Object Name) -join ', '))

if (-not $Apply) { Write-Output '（dry-run：加 -Apply 才会真的复制）'; return }

New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item (Join-Path $Source '*') $target -Force

$srcHash = (Get-FileHash (Join-Path $Source 'TrueRandom.dll') -Algorithm SHA256).Hash
$dstHash = (Get-FileHash (Join-Path $target 'TrueRandom.dll') -Algorithm SHA256).Hash
Write-Output "已安装到 $target"
Write-Output ("dll 哈希一致: " + ($srcHash -eq $dstHash))
Get-ChildItem $target | Select-Object Name, Length | Format-Table -AutoSize
if ($srcHash -ne $dstHash) { throw '安装后 dll 哈希不一致，安装失败' }
