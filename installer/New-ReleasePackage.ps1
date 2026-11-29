param(
    [Parameter(Mandatory)][string]$ApplicationDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$SigningKey,
    [Parameter(Mandatory)][version]$Version,
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$SchemaAfter,
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$OldReaderMin,
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$OldReaderMax
)

$ErrorActionPreference = 'Stop'
if ($OldReaderMin -gt $OldReaderMax) { throw 'OldReaderMin exceeds OldReaderMax' }
$app = (Resolve-Path -LiteralPath $ApplicationDirectory).Path
$output = (Resolve-Path -LiteralPath $OutputDirectory).Path
$key = (Resolve-Path -LiteralPath $SigningKey).Path
if ($key.StartsWith($app + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Keep the signing key outside the application payload'
}
if ($output -eq $app -or $output.StartsWith($app + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Keep release output outside the application payload'
}
$files = [ordered]@{}
foreach ($file in Get-ChildItem -LiteralPath $app -Recurse -File) {
    $relative = [IO.Path]::GetRelativePath($app, $file.FullName).Replace('\', '/')
    if ($relative -in 'release.json', 'release.sig') { throw 'Use a fresh application payload' }
    $files[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
}
$manifestText = [ordered]@{
    version = $Version.ToString()
    architecture = 'x64'
    schema_after = $SchemaAfter
    old_reader_min = $OldReaderMin
    old_reader_max = $OldReaderMax
    files = $files
} | ConvertTo-Json -Depth 5 -Compress
$manifest = [Text.Encoding]::UTF8.GetBytes($manifestText)
$rsa = [Security.Cryptography.RSA]::Create()
try {
    $rsa.ImportFromPem([IO.File]::ReadAllText($key))
    $signature = $rsa.SignData($manifest, [Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.RSASignaturePadding]::Pkcs1)
} finally {
    $rsa.Dispose()
}
$zipPath = Join-Path $output "Yosuga-$Version-win-x64.zip"
$zipStream = [IO.File]::Open($zipPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite)
try {
    $zip = [IO.Compression.ZipArchive]::new($zipStream, [IO.Compression.ZipArchiveMode]::Create, $true)
    try {
        foreach ($relative in $files.Keys) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $app $relative), $relative) | Out-Null
        }
        foreach ($item in @(@{ Name = 'release.json'; Data = $manifest }, @{ Name = 'release.sig'; Data = $signature })) {
            $entry = $zip.CreateEntry($item.Name).Open()
            try { $entry.Write($item.Data) } finally { $entry.Dispose() }
        }
    } finally {
        $zip.Dispose()
    }
} finally {
    $zipStream.Dispose()
}
$digest = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($zipPath + '.sha256', $digest + "`n")
Get-Item -LiteralPath $zipPath, ($zipPath + '.sha256')
