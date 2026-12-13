[CmdletBinding()]
param([string]$Tag, [string]$OutputDirectory, [switch]$CreatePortableZip, [string]$FlutterDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$Tag) {
    # 版本跟发布走：默认取 csproj 的 <Version>，发布前把它改成 GitHub release 的版本号。
    $project = Join-Path $root 'PenAccountSwitcher.csproj'
    $match = Select-String -LiteralPath $project -Pattern '<Version>([0-9]+\.[0-9]+\.[0-9]+)</Version>'
    if (!$match) { throw "Cannot read <Version> from $project; pass -Tag." }
    $Tag = 'v' + $match.Matches[0].Groups[1].Value
}
if ($Tag -cnotmatch '^v?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') { throw "Expected a stable version tag such as v0.0.1, got $Tag" }
$version = $Tag.TrimStart('v')

# 轮换号：每次构建自增，写进 InformationalVersion，形如 0.0.4-r9。
$revisionFile = Join-Path $PSScriptRoot 'revision.txt'
$revision = 0
if (Test-Path $revisionFile) { $revision = [int]((Get-Content -LiteralPath $revisionFile -Raw).Trim()) }
$revision++
Set-Content -LiteralPath $revisionFile -Value $revision -Encoding ascii
$informational = "$version-r$revision"
$parsed = [version]$version
if ($parsed.Major -gt 255 -or $parsed.Minor -gt 255 -or $parsed.Build -gt 65535) { throw 'Version exceeds Windows Installer limits.' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'dist' }
$destination = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$destinationRoot = [IO.Path]::GetPathRoot($destination)
if ($destination.TrimEnd('\') -eq $destinationRoot.TrimEnd('\') -or $destination.TrimEnd('\') -eq [IO.Path]::GetFullPath($root).TrimEnd('\')) {
    throw "Refusing to clear unsafe output directory $destination"
}
function Remove-OutputEntry([string]$path) {
    for ($attempt = 1; $attempt -le 20; $attempt++) {
        try {
            if ([IO.Directory]::Exists($path)) { [IO.Directory]::Delete($path, $true) }
            elseif ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
            return
        } catch [IO.IOException], [UnauthorizedAccessException] {
            if ($attempt -eq 20) { throw }
            Start-Sleep -Milliseconds 250
        }
    }
}
foreach ($entry in [IO.Directory]::EnumerateFileSystemEntries($destination)) {
    $resolvedEntry = [IO.Path]::GetFullPath($entry)
    if (!$resolvedEntry.StartsWith($destination.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Output entry escaped destination: $resolvedEntry" }
    Remove-OutputEntry $resolvedEntry
}
# Windows PowerShell 5.1 没有 Directory::CreateTempSubdirectory，这里手工建临时目录，7.x 与 5.1 都能跑。
$work = Join-Path ([IO.Path]::GetTempPath()) ('pen-package-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($work) | Out-Null
# 发布到仓库内的 dist\service（已 gitignore）：本地重打包与 CI 的下一步都能直接复用，
# 不会出现「临时目录一删，前端便携包就找不到服务 exe」的情况。
$publish = Join-Path $root 'dist\service'
if (Test-Path -LiteralPath $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
[IO.Directory]::CreateDirectory($publish) | Out-Null
$stem = "PenAccountSwitcher-$version-r$revision-win-x64"
function Confirm-Exit([string]$step) { if ($LASTEXITCODE -ne 0) { throw "$step exited with $LASTEXITCODE" } }
Push-Location $root
try {
    dotnet tool restore
    Confirm-Exit 'WiX restore'
    dotnet publish PenAccountSwitcher.csproj -c Release -r win-x64 --self-contained true -o $publish "-p:Version=$version" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false "-p:InformationalVersion=$informational" -p:IncludeSourceRevisionInInformationalVersion=false
    Confirm-Exit 'Publish'
    $exe = Join-Path $publish 'PenAccountSwitcher.exe'
    if ((Get-ChildItem -LiteralPath $publish -File -Recurse).Count -ne 1 -or !(Test-Path -LiteralPath $exe)) { throw 'Portable output must contain one self-contained executable.' }
    $installedVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion
    if ([version]$installedVersion -ne [version]"$version.0") { throw "Unexpected file version $installedVersion" }
    $productVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
    if ($productVersion -ne $informational) { throw "Unexpected product version $productVersion" }
    $report = Join-Path $work 'self-test.txt'
    $process = Start-Process -FilePath $exe -ArgumentList "--self-test `"$report`"" -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0 -or (Get-Content -LiteralPath $report -Tail 1) -ne 'RESULT PASS') { throw "Release self-test failed. See $report" }
    # 同步自检在本机回环上跑完整链路（上传/下载/重命名/冲突/口令加密），不依赖任何外部服务器。
    $syncReport = Join-Path $work 'sync-check.txt'
    $syncProcess = Start-Process -FilePath $exe -ArgumentList "--sync-check `"$syncReport`"" -WindowStyle Hidden -Wait -PassThru
    if ($syncProcess.ExitCode -ne 0) { throw "Release sync check failed. See $syncReport" }
    # Flutter 前端：装进 MSI 的 ui 子目录，快捷方式指向它；没有现成产物就现场构建。
    if (!$FlutterDir) {
        Write-Output 'Building Flutter front-end'
        Push-Location (Join-Path $root 'apps\desktop-flutter')
        try { flutter build windows --release } finally { Pop-Location }
        Confirm-Exit 'Flutter build'
        $FlutterDir = Join-Path $root 'apps\desktop-flutter\build\windows\x64\runner\Release'
    }
    if (!(Test-Path (Join-Path $FlutterDir 'pen_accounts.exe'))) { throw "Flutter artifacts missing in $FlutterDir" }
    # 文件清单：WiX 4 不能通配展开目录，构建时生成 fragment
    $fragment = Join-Path $work 'flutter-files.wxs'
    & (Join-Path $PSScriptRoot 'flutter-fragment.ps1') -Source $FlutterDir -OutputPath $fragment
    $msi = Join-Path $work "$stem-setup.msi"
    $wixArgs = @('build', 'packaging/Installer.wxs', $fragment, '-arch', 'x64', '-d', "Version=$version", '-d', "PublishDir=$publish",
        '-intermediateFolder', (Join-Path $work 'wix'), '-pdbtype', 'none', '-o', $msi)

    dotnet tool run wix -- @wixArgs
    Confirm-Exit 'MSI build'
    $sums = Join-Path $work SHA256SUMS.txt
    if ($CreatePortableZip) {
        $zip = Join-Path $work "$stem-portable.zip"
        Compress-Archive -LiteralPath $exe -DestinationPath $zip -CompressionLevel Optimal
        @($zip, $msi) | ForEach-Object { '{0}  {1}' -f (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant(), [IO.Path]::GetFileName($_) } | Set-Content -Encoding ascii $sums
        Copy-Item -LiteralPath $zip,$msi,$sums -Destination $destination
        Write-Output "Created release ZIP, MSI and checksums for $version in $destination"
    } else {
        $portable = [IO.Directory]::CreateDirectory((Join-Path $destination 'portable')).FullName
        Copy-Item -LiteralPath $exe -Destination $portable
        @(
            '{0}  portable/PenAccountSwitcher.exe' -f (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
            '{0}  {1}' -f (Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash.ToLowerInvariant(), [IO.Path]::GetFileName($msi)
        ) | Set-Content -Encoding ascii $sums
        Copy-Item -LiteralPath $msi,$sums -Destination $destination
        Write-Output "Created runnable portable directory, MSI and checksums for $version in $destination"
    }
} finally {
    Pop-Location
    $basePath = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path $resolved -Parent) -eq $basePath -and (Split-Path $resolved -Leaf) -like 'pen-package-*') { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
