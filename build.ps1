# TrueRandom 构建脚本：编译源码并组装成可直接放进 mods\ 的完整模组目录
#
# 用法：
#   pwsh -File build.ps1              # 编译并组装到 dist\TrueRandom\
#   pwsh -File build.ps1 -Clean       # 先清 dist\ 再编译
param(
    [string]$ProjectDir = $PSScriptRoot,
    [string]$DistDir = (Join-Path $PSScriptRoot 'dist'),
    [switch]$Clean
)
$ErrorActionPreference = 'Stop'

$csproj = Join-Path $ProjectDir 'TrueRandom.csproj'
$stage = Join-Path $DistDir 'TrueRandom'
if (-not (Test-Path $csproj)) { throw "路径不存在: $csproj" }

if ($Clean -and (Test-Path $DistDir)) { Remove-Item -Recurse -Force $DistDir }

Write-Output "[1/3] dotnet build $csproj"
& dotnet build $csproj -v m --nologo
if ($LASTEXITCODE -ne 0) { throw "编译失败（exit $LASTEXITCODE）" }

Write-Output "[2/3] 组装模组目录 → $stage"
New-Item -ItemType Directory -Force -Path $stage | Out-Null
foreach ($f in 'TrueRandom.dll', 'TrueRandom.pdb') {
    $src = Join-Path $stage $f
    if (-not (Test-Path $src)) { throw "编译产物缺失: $src" }
}
Copy-Item (Join-Path $ProjectDir 'mod\TrueRandom.json') $stage -Force

Write-Output "[3/3] 产物清单"
Get-ChildItem $stage | Select-Object Name, Length | Format-Table -AutoSize

$required = 'TrueRandom.dll', 'TrueRandom.json'
$missing = $required | Where-Object { -not (Test-Path (Join-Path $stage $_)) }
if ($missing) { throw "产物缺文件: $($missing -join ', ')" }
$hash = (Get-FileHash (Join-Path $stage 'TrueRandom.dll') -Algorithm SHA256).Hash
Write-Output "TrueRandom.dll SHA256 = $hash"
Write-Output "OK → $stage"
