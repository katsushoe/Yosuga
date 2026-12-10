param(
    [Parameter(Mandatory)][string]$Iscc,
    # a.b.c.d (common versioning rule): the installer, the app folder and the executables all carry this version.
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')][string]$Version = '1.0.0.0',
    [string]$ReleasePublicKey
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = Split-Path -Parent $PSScriptRoot
$out = Join-Path $repo ".local\installer-$([guid]::NewGuid().ToString('N'))"
$app = Join-Path $out 'app'
$bin = Join-Path $out 'bin'
if ([version]::Parse($Version).ToString() -cne $Version) { throw 'Version must be canonical' }
if ($ReleasePublicKey) { $ReleasePublicKey = (Resolve-Path -LiteralPath $ReleasePublicKey).Path }

Push-Location $repo
try {
    npm.cmd --prefix web/Yosuga.WebUI ci --prefer-offline --no-fund
    npm.cmd --prefix web/Yosuga.WebUI run build
    dotnet publish src/Yosuga.Server -c Release -r win-x64 --self-contained -o $app "-p:Version=$Version"
    dotnet publish src/Yosuga.Tray -c Release -r win-x64 --self-contained -o $app "-p:Version=$Version"
    dotnet publish src/Yosuga.StdioProxy -c Release -r win-x64 --self-contained -o $bin "-p:Version=$Version"
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'yosuga.cmd') -Destination $bin
    Set-Content -Path (Join-Path $bin 'initial-version.txt') -Value $Version -Encoding ascii
    $arguments = @("/DAppVersion=$Version", "/DPayload=$out", "/O$out")
    if ($ReleasePublicKey) { $arguments += "/DReleasePublicKey=$ReleasePublicKey" }
    & $Iscc @arguments (Join-Path $PSScriptRoot 'Yosuga.iss')
    Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $out "Yosuga-$Version-win-x64-setup.exe")
} finally {
    Pop-Location
}
