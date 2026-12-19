param([switch]$IncludePrivate)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ArchitectureRules.ps1"
& "$PSScriptRoot/Test-ArchitectureRules.ps1"
$root = Split-Path -Parent $PSScriptRoot
$violations = [Collections.Generic.List[string]]::new()
$required = @('AGENTS.md','Rules/always-on.md','Rules/agent-workflow.md','Rules/code-style.md','Rules/testing.md','docs/features.md','docs/controls.md','docs/compiled-sources.md','README.md')
if ($IncludePrivate) {
    $required += @('docs/architecture.md','.specify/memory/constitution.md')
    $feature = (Get-Content -Raw -LiteralPath (Join-Path $root '.specify/feature.json') | ConvertFrom-Json).feature_directory
    foreach ($name in 'spec.md','plan.md','tasks.md') { $required += Join-Path $feature $name }
    $package = Get-Content -LiteralPath (Join-Path $root 'package-1.2.ps1') -Raw
    if ($package -notmatch 'Project.PropertyGroup.Version') { $violations.Add('打包默认版本未读取工程版本') }
} else {
    Write-Host '仅检查公开源码架构，未验证私有阶段文档和打包入口。'
}
foreach ($relative in $required) {
    if (![IO.File]::Exists((Join-Path $root $relative)) -or ![IO.File]::ReadAllText((Join-Path $root $relative)).Trim()) {
        $violations.Add("缺少项目文档 $relative")
    }
}
$manual = Get-Content -Raw -LiteralPath (Join-Path $root 'docs/features.md')
foreach ($id in 1..12) {
    $section = 'F{0:D2}' -f $id
    if ($manual -notmatch "(?m)^## $section ") { $violations.Add("缺少功能说明 $section") }
}
$src = Join-Path $root 'src'
$loose = Get-ChildItem -LiteralPath $src -File | Where-Object {
    $_.Extension -in '.cs','.xaml' -and $_.Name -notin 'App.xaml','App.xaml.cs','GlobalUsings.cs'
}
if ($loose) { throw "B01 应用根目录存在散落源码 $($loose.Count)" }
$checks = @{
    'Presentation/Shell/MainWindow.xaml.cs' = 'bool refreshFixedTraits = _exeState|VersionDllService\.Set\(|PatchService\.Save\(|File\.(Write|Delete|Replace)|GateService\.Save\('
    'Presentation/Records/NativeRecordPreview.cs' = 'RecordViewState|ListQuery<int>|new Record(Read|Delete|QueryPage|Detail|Repair|Audit|ExcelExport)Service\('
    'Presentation/Bili/NativeBiliPreview.cs' = 'SemaphoreSlim|_pendingCommands|new NativeRecordQueryService|new NativeCommandExecutor|new NativeGameCommandBackend\(|new StreamWriter\('
    'Presentation/Live/LiveRecordsPage.cs' = 'SearchTerms\.|new NativeGameReader\('
    'Presentation/Live/LiveOfficerPage.cs' = 'SearchTerms\.|new NativeGameReader\('
    'Presentation/Live/EntertainmentPage.cs' = 'SearchTerms\.|new NativeGameReader\('
    'Presentation/Map/MapTerrainPage.xaml.cs' = 'new MapChannel|Process\.(Start|Kill)\(|\.Kill\('
    'Presentation/Formations/FormationEditorPage.xaml.cs' = 'new FileStream\(|File\.Delete\('
    'Presentation/Roster/RosterRelationsPicker.cs' = 'SearchTerms\.Numbered|selected\.(Add|Remove)\('
    'Presentation/Roster/RosterPage.cs' = 'new RosterDocument\(|SearchTerms\.(Contains|Numbered)\('
    'Presentation/Regions/RegionIncomePage.xaml.cs' = 'RegionBatch\.Plan|_selected\.(Gold|Food|Troops)\s*=|MidpointRounding\.|RegionIncomeService\.(Load|Save)\('
    'Presentation/Tactics/TacticMakerPage.xaml.cs' = 'Directory\.EnumerateFiles\(|TacticTitleRenderer\.Render\(|TacticTextureService\.Apply\('
}
foreach ($entry in $checks.GetEnumerator()) {
    $sources = @((Join-Path $src $entry.Key))
    $parent = Split-Path -Parent $sources[0]
    $stem = (Split-Path -Leaf $sources[0]) -replace '(\.xaml)?\.cs$', ''
    $sources = @($sources + (Get-ChildItem $parent -Filter "$stem.*.cs").FullName | Where-Object { $_ } | Sort-Object -Unique)
    foreach ($hit in Select-String -LiteralPath $sources -Pattern $entry.Value) {
        $violations.Add("$($hit.Filename) L$($hit.LineNumber) 视图直接访问底层服务")
    }
}
foreach ($file in Get-ChildItem -LiteralPath @((Join-Path $src 'Contracts'), (Join-Path $src 'Modules'), (Join-Path $src 'Infrastructure')) -Filter '*.cs' -Recurse) {
    if (Get-Content -LiteralPath $file.FullName | Where-Object { Test-KanhaiUiLine $file.FullName $_ } | Select-Object -First 1) {
        $violations.Add("$($file.Name) 依赖界面")
    }
}
$views = Get-ChildItem (Join-Path $src 'Presentation') -Filter '*.cs' -Recurse
$names = foreach ($file in $views) {
    foreach ($line in (Get-Content $file.FullName)) {
        if ($line -cmatch '^(?:public|internal) (?:[\w]+ )*class (\w+)') { $Matches[1] }
    }
}
$reverse = '\b(' + (($names | Sort-Object -Unique) -join '|') + ')\b'
foreach ($directory in 'Contracts','Modules','Infrastructure','Native') {
    foreach ($file in Get-ChildItem (Join-Path $src $directory) -Filter '*.cs' -Recurse) {
        foreach ($hit in Select-String -LiteralPath $file.FullName -Pattern $reverse -CaseSensitive) {
            if ($hit.Line -notmatch '^\s*//') {
                $violations.Add("$($file.Name) L$($hit.LineNumber) 反向引用 $($hit.Matches[0].Value)")
            }
        }
    }
}
foreach ($xaml in Get-ChildItem (Join-Path $src 'Presentation') -Filter '*.xaml' -Recurse) {
    if ($xaml.Name -ne 'RosterPicker.xaml' -and !(Test-Path -LiteralPath ($xaml.FullName + '.cs'))) {
        $violations.Add("XAML 缺少配套源码 $($xaml.FullName)")
    }
}
foreach ($proj in Get-ChildItem (Join-Path $root 'tests') -Filter '*.csproj' -Recurse) {
    $xml = [xml](Get-Content -Raw -LiteralPath $proj.FullName)
    foreach ($node in $xml.SelectNodes('//Compile[@Include]|//ProjectReference[@Include]')) {
        foreach ($item in $node.Include.Split(';')) {
            if ($item -and !$item.Contains('$(') -and !(Test-Path -Path (Join-Path $proj.DirectoryName $item))) {
                $violations.Add("$($proj.Name) 失效引用 $item")
            }
        }
    }
}
$edges = @{
    'LiKanhaiTools.csproj' = @('Kanhai.Infrastructure','Kanhai.Application')
    'Modules/Kanhai.Application.csproj' = @('Kanhai.Contracts', 'Kanhai.Domain')
    'Infrastructure/Kanhai.Infrastructure.csproj' = @('Kanhai.Contracts','Kanhai.Domain')
    'Contracts/Kanhai.Contracts.csproj' = @('Kanhai.Domain')
    'Modules/Domain/Kanhai.Domain.csproj' = @()
}
foreach ($path in $edges.Keys) {
    $xml = [xml](Get-Content -LiteralPath (Join-Path $src $path) -Raw)
    $deps = foreach ($node in $xml.SelectNodes('//ProjectReference')) { [IO.Path]::GetFileNameWithoutExtension($node.Include) }
    if (!(Test-KanhaiReferences $deps $edges[$path])) { $violations.Add("$path 的依赖方向变化") }
    if ($path -ne 'LiKanhaiTools.csproj' -and $xml.Project.PropertyGroup.UseWPF -eq 'true') { $violations.Add("$path 依赖 WPF") }
}
foreach ($path in 'Contracts','Modules','Infrastructure','Native','Presentation') {
    $dir = Join-Path $src $path
    if (!(Test-Path -LiteralPath $dir -PathType Container)) { $violations.Add("缺少 $path") }
}
$archiveItems = Get-ChildItem -LiteralPath $root -File | Where-Object {
    $_.Name -like '*.bak*' -or $_.Name -like 'deploy-*' -or $_.Name -like 'package-1.1*'
}
if ($archiveItems) { $violations.Add('历史备份或旧发布脚本回到了主目录') }
if ($violations.Count) { throw ($violations -join [Environment]::NewLine) }
Write-Host "PASS architecture ($($checks.Count) views + Modules + Infrastructure)"
