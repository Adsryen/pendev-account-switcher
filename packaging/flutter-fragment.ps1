#Requires -Version 5.1
<#
.SYNOPSIS
  把 Flutter 产物目录生成一份 WiX fragment（文件清单），供 Installer.wxs 引用。

.DESCRIPTION
  WiX 4.0.6 没有 <Files Include> 这种通配展开，这里按标准做法做 harvest：
  生成 <DirectoryRef Id="FlutterDir"> 下的嵌套目录与逐个 <Component>，
  再汇总成 <ComponentGroup Id="FlutterFiles">。

.PARAMETER Source
  Flutter 产物目录（含 pen_accounts.exe、flutter_windows.dll、data\…）。

.PARAMETER OutputPath
  生成的 .wxs 路径。
#>
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$Source, [Parameter(Mandatory = $true)][string]$OutputPath)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Source).Path.TrimEnd('\')
if (!(Test-Path (Join-Path $root 'pen_accounts.exe'))) { throw "Flutter 产物目录里没有 pen_accounts.exe：$root" }

$files = @(Get-ChildItem -LiteralPath $root -Recurse -File | Sort-Object FullName)
if ($files.Count -eq 0) { throw "目录是空的：$root" }

# 按相对目录分组
$byDir = @{}
foreach ($file in $files) {
    $relative = $file.FullName.Substring($root.Length + 1)
    $dir = Split-Path $relative -Parent
    if ($null -eq $dir) { $dir = '' }
    if (!$byDir.ContainsKey($dir)) { $byDir[$dir] = New-Object System.Collections.Generic.List[object] }
    $byDir[$dir].Add($file)
}

# 目录 id：根目录用 FlutterDir，子目录按层级顺序编号
$dirIds = @{ '' = 'FlutterDir' }
$dirIndex = 0
foreach ($dir in ($byDir.Keys | Where-Object { $_ -ne '' } | Sort-Object)) {
    $dirIndex++
    $dirIds[$dir] = "FlutterSubDir$dirIndex"
}
# 中途目录可能没文件、只有子目录，也要给 id
foreach ($dir in $byDir.Keys) {
    $parts = $dir -split '\\'
    for ($i = 1; $i -lt $parts.Count; $i++) {
        $prefix = ($parts[0..($i - 1)] -join '\')
        if (!$dirIds.ContainsKey($prefix)) {
            $dirIndex++
            $dirIds[$prefix] = "FlutterSubDir$dirIndex"
        }
    }
}

function Get-ChildDirectories([string]$parent) {
    $prefix = if ($parent -eq '') { '' } else { "$parent\" }
    $children = @{}
    foreach ($key in $dirIds.Keys) {
        if ($key -eq '' -or $key -eq $parent) { continue }
        if ($parent -ne '' -and !$key.StartsWith($prefix)) { continue }
        if ($parent -eq '' -and $key.Contains('\')) { continue }
        $leaf = if ($parent -eq '') { $key } else { $key.Substring($prefix.Length) }
        if ($leaf.Contains('\')) { continue }
        $children[$key] = $leaf
    }
    return $children.GetEnumerator() | Sort-Object Name
}

$componentIds = New-Object System.Collections.Generic.List[string]
$output = New-Object System.Text.StringBuilder
$esc = { param($value) [Security.SecurityElement]::Escape($value) }

[void]$output.AppendLine('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
[void]$output.AppendLine('  <Fragment>')
[void]$output.AppendLine('    <DirectoryRef Id="FlutterDir">')

$fileIndex = 0
$script:emitDir = {
    param([string]$dir, [int]$level)
    $pad = ' ' * (6 + ($level * 2))
    foreach ($child in (Get-ChildDirectories $dir)) {
        [void]$output.AppendLine("$pad<Directory Id=""$($dirIds[$child.Key])"" Name=""$(& $esc $child.Value)"">")
        & $script:emitDir $child.Key ($level + 1)
        [void]$output.AppendLine("$pad</Directory>")
    }
    if ($byDir.ContainsKey($dir)) {
        foreach ($file in $byDir[$dir]) {
            $script:fileIndex++
            $componentId = "FlutterComponent$($script:fileIndex)"
            $fileId = "FlutterFile$($script:fileIndex)"
            $componentIds.Add($componentId)
            [void]$output.AppendLine("$pad<Component Id=""$componentId"" Guid=""*"">")
            [void]$output.AppendLine("$pad  <File Id=""$fileId"" Source=""$(& $esc $file.FullName)"" KeyPath=""yes"" />")
            [void]$output.AppendLine("$pad</Component>")
        }
    }
}
& $script:emitDir '' 0

[void]$output.AppendLine('    </DirectoryRef>')
[void]$output.AppendLine('    <ComponentGroup Id="FlutterFiles">')
foreach ($id in $componentIds) { [void]$output.AppendLine("      <ComponentRef Id=""$id"" />") }
[void]$output.AppendLine('    </ComponentGroup>')
[void]$output.AppendLine('  </Fragment>')
[void]$output.AppendLine('</Wix>')

# WiX 读 XML 时按声明编码解析，这里写 UTF-8（带 BOM）最稳
[IO.File]::WriteAllText($OutputPath, $output.ToString(), (New-Object Text.UTF8Encoding($true)))
Write-Output ("Flutter fragment: {0} files -> {1}" -f $fileIndex, $OutputPath)