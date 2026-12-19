. "$PSScriptRoot/ArchitectureRules.ps1"
$generated = 'Modules/obj/Release/net8.0-windows/Kanhai.Application.GlobalUsings.g.cs'
$import = 'global using global::System.Windows.Forms;'
if (Test-KanhaiUiLine $generated $import) { throw 'generated import' }
if (!(Test-KanhaiUiLine 'Modules/Service.cs' $import)) { throw 'manual import' }
if (!(Test-KanhaiUiLine $generated 'MessageBox.Show("bad");')) { throw 'hidden call' }
if (Test-KanhaiUiLine 'Modules/Service.cs' '// Dispatcher.Invoke') { throw 'comment' }
$target = @('Kanhai.Contracts','Kanhai.Domain')
if (!(Test-KanhaiReferences $target $target)) { throw 'legal references' }
if (Test-KanhaiReferences ($target + 'Kanhai.Infrastructure') $target) { throw 'illegal reference' }
Write-Host 'PASS 6 architecture cases'
