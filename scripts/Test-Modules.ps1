param([switch]$Offline, [switch]$IncludeUI)
$ErrorActionPreference = "Stop"
& (Join-Path $PSScriptRoot 'Test-Architecture.ps1')
$root = Split-Path -Parent $PSScriptRoot
$workspace = if ($root -match '[\\/]tools[\\/]kanhai$') { Split-Path -Parent (Split-Path -Parent $root) } else { $root }
$version = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'src/LiKanhaiTools.csproj'))).Project.PropertyGroup.Version
$output = [IO.Path]::GetFullPath((Join-Path $workspace "outputs/dev/栗子看海工具/$version/checks"))
$env:DOTNET_CLI_HOME = Join-Path $output 'dotnet'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
if (!$env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $HOME '.nuget/packages' }
$buildOptions = @('-m:1','--artifacts-path', $output, '-v:q', '-p:UseSharedCompilation=false')
if ($Offline) { $buildOptions += @('-p:NuGetAudit=false',"-p:RestoreSources=$env:NUGET_PACKAGES") }
$cases = @('ModuleContracts','DesktopContracts','LiveCatalogContracts','FormationGridContracts','RegionEditorContracts','ModelConnectionsContracts','QuhaiQuizContracts','CommentaryContracts','NativeCommands','NativeCommandExecution','NativeCompatibility','NativeLogEvents','NativeRecords','NativeProbeOffline','NativeBili','NativeOverlay','NativeRecordInteractive','Updater')
if ($IncludeUI) { $cases += @('NativeUiLayout','CapacityUi') }
$work = Join-Path $output ("fixtures/" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work -Force | Out-Null
Push-Location $work
try {
    foreach ($name in $cases + 'LiKanhaiTools') {
        $proj = if ($name -eq 'LiKanhaiTools') { Join-Path $root 'src/LiKanhaiTools.csproj' }
                else { Join-Path $root "tests/$name/$name.csproj" }
        Write-Host "BUILD $name"
        dotnet build $proj @buildOptions
        if ($LASTEXITCODE) { throw "$name build failed" }
        if ($name -eq 'LiKanhaiTools') { continue }
        $dll = Join-Path $output "bin/$name/debug/$name.dll"
        if (!(Test-Path -LiteralPath $dll)) { throw "Missing $dll" }
        $arguments = @()
        if ($name -eq 'NativeRecordInteractive') { $arguments += (Join-Path $work 'records') }
        if ($name -eq 'CapacityUi') { $arguments += (Join-Path $work 'capacity') }
        dotnet $dll @arguments
        if ($LASTEXITCODE) { throw "$name failed" }
        Write-Host "PASS $name"
    }
} finally { Pop-Location }

