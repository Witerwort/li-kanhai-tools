param([switch]$Offline)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'Test-Architecture.ps1')
python -B (Join-Path $PSScriptRoot 'check_sources.py')
if ($LASTEXITCODE) { throw '检查编译文件归属失败' }
$version = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'LiKanhaiTools.csproj'))).Project.PropertyGroup.Version
$base = [IO.Path]::GetFullPath((Join-Path $root "../../outputs/dev/栗子看海工具/$version/consumers"))
$env:DOTNET_CLI_HOME = Join-Path $base 'dotnet'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
if (!$env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $HOME '.nuget/packages' }
$options = @('-m:1','--artifacts-path', $base, '-p:UseSharedCompilation=false', '-v:q')
if ($Offline) { $options += @('-p:NuGetAudit=false', "-p:RestoreSources=$env:NUGET_PACKAGES") }
$projects = @((Get-ChildItem -LiteralPath (Join-Path $root 'tests') -Recurse -Filter '*.csproj').FullName)
$external = @('../kanhai-legacy-updater/LegacyUpdater.csproj','../../tests/TacticsData/TacticsDataTests.csproj',
    '../../tests/TacticsImage/TacticsImage.csproj','../../tests/TacticsTexture/TacticsTexture.csproj',
    '../../tests/VarPreview/VarPreview.csproj')
foreach ($relative in $external) { $projects += (Resolve-Path -LiteralPath (Join-Path $root $relative)).Path }
$failed = @()
foreach ($project in $projects) {
    $name = [IO.Path]::GetFileNameWithoutExtension($project)
    Write-Host "BUILD $name"
    dotnet build $project @options
    if ($LASTEXITCODE) { $failed += $name }
}
if ($failed.Count) { throw "Build failures $($failed -join ', ')" }
Write-Host "PASS $($projects.Count) consumer builds (compile only)"
