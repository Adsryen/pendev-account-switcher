[CmdletBinding()]
param([Parameter(Mandatory)][string]$Tag, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if ($Tag -cnotmatch '^v?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') { throw "Expected a stable version tag such as v0.0.1, got $Tag" }
$version = $Tag.TrimStart('v')
$parsed = [version]$version
if ($parsed.Major -gt 255 -or $parsed.Minor -gt 255 -or $parsed.Build -gt 65535) { throw 'Version exceeds Windows Installer limits.' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'dist' }
$destination = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$destinationRoot = [IO.Path]::GetPathRoot($destination)
if ($destination.TrimEnd('\') -eq $destinationRoot.TrimEnd('\') -or $destination.TrimEnd('\') -eq [IO.Path]::GetFullPath($root).TrimEnd('\')) {
    throw "Refusing to clear unsafe output directory $destination"
}
foreach ($entry in [IO.Directory]::EnumerateFileSystemEntries($destination)) {
    $resolvedEntry = [IO.Path]::GetFullPath($entry)
    if (!$resolvedEntry.StartsWith($destination.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Output entry escaped destination: $resolvedEntry" }
    if ([IO.Directory]::Exists($resolvedEntry)) { [IO.Directory]::Delete($resolvedEntry, $true) }
    else { [IO.File]::Delete($resolvedEntry) }
}
$work = [IO.Directory]::CreateTempSubdirectory('pen-package-').FullName
$publish = Join-Path $work 'app'
$stem = "PenAccountSwitcher-$version-win-x64"
function Confirm-Exit([string]$step) { if ($LASTEXITCODE -ne 0) { throw "$step exited with $LASTEXITCODE" } }
Push-Location $root
try {
    dotnet tool restore
    Confirm-Exit 'WiX restore'
    dotnet publish PenAccountSwitcher.csproj -c Release -r win-x64 --self-contained true -o $publish "-p:Version=$version" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false
    Confirm-Exit 'Publish'
    $exe = Join-Path $publish 'PenAccountSwitcher.exe'
    if ((Get-ChildItem -LiteralPath $publish -File -Recurse).Count -ne 1 -or !(Test-Path -LiteralPath $exe)) { throw 'Portable output must contain one self-contained executable.' }
    $installedVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion
    if ([version]$installedVersion -ne [version]"$version.0") { throw "Unexpected file version $installedVersion" }
    $report = Join-Path $work 'self-test.txt'
    $process = Start-Process -FilePath $exe -ArgumentList "--self-test `"$report`"" -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0 -or (Get-Content -LiteralPath $report -Tail 1) -ne 'RESULT PASS') { throw "Release self-test failed. See $report" }
    $zip = Join-Path $work "$stem-portable.zip"
    Compress-Archive -LiteralPath $exe -DestinationPath $zip -CompressionLevel Optimal
    $msi = Join-Path $work "$stem-setup.msi"
    dotnet tool run wix -- build packaging/Installer.wxs -arch x64 -d "Version=$version" -d "PublishDir=$publish" -intermediateFolder (Join-Path $work 'wix') -pdbtype none -o $msi
    Confirm-Exit 'MSI build'
    $sums = Join-Path $work SHA256SUMS.txt
    @($zip, $msi) | ForEach-Object { '{0}  {1}' -f (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant(), [IO.Path]::GetFileName($_) } | Set-Content -Encoding ascii $sums
    Copy-Item -LiteralPath $zip,$msi,$sums -Destination $destination
    Write-Output "Replaced local artifacts with $version in $destination"
} finally {
    Pop-Location
    $basePath = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path $resolved -Parent) -eq $basePath -and (Split-Path $resolved -Leaf) -like 'pen-package-*') { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
