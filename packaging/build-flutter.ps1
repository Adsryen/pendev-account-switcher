#Requires -Version 5.1
<#
.SYNOPSIS
  打 Flutter 前端的便携包：Flutter 壳 + C# 本地服务。

.DESCRIPTION
  产出 dist\flutter-portable\ 目录和一个同名 zip。目录里两个 exe：
    pen_accounts.exe        Flutter 前端（界面）
    PenAccountSwitcher.exe  C# 本地服务（--serve 提供数据，WinForms 也仍在里面）
  前端起来发现握手文件不存在时，会在同目录拉起 PenAccountSwitcher.exe --serve。

.PARAMETER SkipBuild
  跳过编译，直接用已有的 apps\desktop-flutter\build\windows\x64\runner\Release 和 dist\service。

.PARAMETER Tag
  版本号（v0.0.6），默认取 csproj 的 <Version>。
#>
[CmdletBinding()]
param([string]$Tag, [string]$OutputDirectory, [switch]$SkipBuild)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$flutterApp = Join-Path $root 'apps\desktop-flutter'
$project = Join-Path $root 'PenAccountSwitcher.csproj'

if (!$Tag) {
    $match = Select-String -LiteralPath $project -Pattern '<Version>([0-9]+\.[0-9]+\.[0-9]+)</Version>'
    if (!$match) { throw "读不到 <Version>：$project" }
    $Tag = 'v' + $match.Matches[0].Groups[1].Value
}
$version = $Tag.TrimStart('v')
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'dist' }
$staging = Join-Path $OutputDirectory 'flutter-portable'
$zip = Join-Path $OutputDirectory "PenAccountSwitcher-$version-flutter-portable.zip"

function Invoke-Step([string]$label, [scriptblock]$body) {
    Write-Host "== $label" -ForegroundColor Cyan
    & $body
    if ($LASTEXITCODE -ne 0 -and $null -ne $LASTEXITCODE) { throw "$label 失败（exit $LASTEXITCODE）" }
}

if (!$SkipBuild) {
    Invoke-Step '编译 Flutter（release）' {
        Push-Location $flutterApp
        try { & flutter build windows --release } finally { Pop-Location }
    }
    Invoke-Step '发布 C# 服务（自包含单文件）' {
        & dotnet publish $project -c Release -r win-x64 --self-contained true -o (Join-Path $root 'dist\service') `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
            -p:DebugType=None -p:DebugSymbols=false
    }
}

$release = Join-Path $flutterApp 'build\windows\x64\runner\Release'
$service = Join-Path $root 'dist\service\PenAccountSwitcher.exe'
if (!(Test-Path (Join-Path $release 'pen_accounts.exe'))) { throw "缺少 Flutter 产物：$release" }
if (!(Test-Path $service)) { throw "缺少服务产物：$service" }

# 只清自己产出的目录，避免误删别的构建结果
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Force -Path $staging | Out-Null

Copy-Item (Join-Path $release '*') $staging -Recurse -Force
Copy-Item $service $staging -Force
Copy-Item (Join-Path $root 'README.md') $staging -Force

$readme = @"
Pen 账号切换器 · Flutter 前端便携包 $version

双击 pen_accounts.exe 即可。它会自动在同一目录拉起 PenAccountSwitcher.exe --serve，
由后者提供账号库、网关、MCP、同步的真实数据；服务不存在时界面会显示"演示数据"。

  pen_accounts.exe        界面（Flutter）
  PenAccountSwitcher.exe  本地服务 / 旧界面（--serve 只跑服务，不带参数开旧界面）

数据位置：%USERPROFILE%\.pencil（账号库）
服务日志：%LOCALAPPDATA%\PenAccountSwitcher\service.log
"@
Set-Content -LiteralPath (Join-Path $staging 'FLUTTER-PORTABLE.txt') -Value $readme -Encoding UTF8

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
$sums = Join-Path $OutputDirectory 'SHA256SUMS-flutter.txt'
Set-Content -LiteralPath $sums -Value ('{0}  {1}' -f $hash, [IO.Path]::GetFileName($zip)) -Encoding ascii

$sizeMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "完成：$zip（$sizeMb MB）" -ForegroundColor Green
Write-Host "校验：$sums" -ForegroundColor Green