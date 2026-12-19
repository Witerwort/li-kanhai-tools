param([Parameter(Mandatory)][string]$AssemblyPath)
$ErrorActionPreference = 'Stop'
$stream = [IO.File]::OpenRead((Resolve-Path -LiteralPath $AssemblyPath).Path)
try {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    if ($metadata.GetString($metadata.GetAssemblyDefinition().Name) -ne 'Kanhai.Application') {
        throw 'Expected Kanhai.Application.dll'
    }
    $types = foreach ($handle in $metadata.TypeReferences) {
        $type = $metadata.GetTypeReference($handle)
        if ($type.ResolutionScope.Kind -ne 'AssemblyReference') { continue }
        $assembly = $metadata.GetAssemblyReference([System.Reflection.Metadata.AssemblyReferenceHandle]$type.ResolutionScope)
        if ($metadata.GetString($assembly.Name) -eq 'Kanhai.Infrastructure') {
            $metadata.GetString($type.Namespace) + '.' + $metadata.GetString($type.Name)
        }
    }
    $types | Sort-Object -Unique
} finally {
    if ($pe) { $pe.Dispose() }
    $stream.Dispose()
}
