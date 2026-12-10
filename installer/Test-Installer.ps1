param([Parameter(Mandatory)][string]$Setup)

$ErrorActionPreference = 'Stop'
$setupPath = (Resolve-Path -LiteralPath $Setup).Path
$repo = Split-Path -Parent $PSScriptRoot
$root = Join-Path $repo ".local\install smoke $([guid]::NewGuid().ToString('N'))"
$registry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{61C639C0-B913-437A-B045-0B2736B00CEB}_is1'
if (Test-Path -LiteralPath $registry) { throw 'Use a Windows profile without a registered Yosuga installation' }
$portReservation = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$portReservation.Start()
$port = $portReservation.LocalEndpoint.Port
$portReservation.Stop()
$address = "http://127.0.0.1:$port"

function Invoke-Setup {
    $process = Start-Process -FilePath $setupPath -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES',
        '/NORESTART', '/TASKS=""', ('/DIR="' + $root + '"') -Wait -PassThru -WindowStyle Hidden
    if ($process.ExitCode) { throw "Setup exit $($process.ExitCode)" }
}

function Invoke-Control([string]$Verb, [string]$ExpectedState) {
    $output = & $launcher --delegate cli server $Verb
    if ($LASTEXITCODE) { throw "Server control $Verb failed with exit code $LASTEXITCODE" }
    if ($ExpectedState -and ($output | ConvertFrom-Json).data.state -ne $ExpectedState) {
        throw "Server control $Verb did not report $ExpectedState"
    }
}

function Invoke-Uninstall {
    $uninstaller = Join-Path $root 'unins000.exe'
    $process = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES',
        '/NORESTART' -Wait -PassThru -WindowStyle Hidden
    if ($process.ExitCode) { throw "Uninstaller exit $($process.ExitCode)" }
}

Invoke-Setup
$launcher = Join-Path $root 'bin\Yosuga.StdioProxy.exe'
$settings = Join-Path $root 'config\settings.json'
$database = Join-Path $root 'data\yosuga.db'
$state = Join-Path $root 'config\install-state.json'
[IO.File]::WriteAllText($settings, (@{ server = @{ port = $port } } | ConvertTo-Json -Compress))
try {
    Invoke-Control 'start'
    Invoke-Control 'status' 'Running'
    Invoke-Control 'pause' 'Paused'
    Invoke-Control 'resume' 'Running'
    $page = Invoke-WebRequest -UseBasicParsing "$address/"
    if ($page.StatusCode -ne 200 -or $page.Content -notmatch '<title>Yosuga</title>') { throw 'Web UI missing' }
    $request = @{ Method = 'Post'; ContentType = 'application/json'; Body = '{"name":"Install smoke"}' }
    $collection = Invoke-RestMethod "$address/api/v1/collections" @request
    if (-not $collection.success) { throw 'Smoke collection was not created' }
    $before = (Get-Content -LiteralPath $state -Raw | ConvertFrom-Json).database_instance_id

    Invoke-Uninstall
    if ((Test-Path -LiteralPath $launcher) -or -not (Test-Path -LiteralPath $database) -or
        -not (Test-Path -LiteralPath $settings)) { throw 'Uninstall did not preserve the expected files' }
    # The kept state may name another version (one a Tray update added); the uninstaller removed its folder.
    $kept = Get-Content -LiteralPath $state -Raw | ConvertFrom-Json
    $kept.current_version = '0.9.0.0'
    [IO.File]::WriteAllText($state, ($kept | ConvertTo-Json -Depth 5 -Compress))

    Invoke-Setup
    Invoke-Control 'start'
    $after = (Get-Content -LiteralPath $state -Raw | ConvertFrom-Json).database_instance_id
    if ($after -ne $before) { throw 'Reinstall did not preserve database identity' }
    $installed = (Get-Content -LiteralPath (Join-Path $root 'bin\initial-version.txt') -Raw).Trim()
    if ((Get-Content -LiteralPath $state -Raw | ConvertFrom-Json).current_version -ne $installed) {
        throw 'Reinstall did not adopt the installed version'
    }
    $collections = Invoke-RestMethod "$address/api/v1/collections"
    if (-not $collections.success -or ($collections.data | ConvertTo-Json -Depth 8) -notmatch 'Install smoke') {
        throw 'Reinstall did not preserve collection'
    }
    'PASS: install, server control, Web UI, uninstall, persisted database, reinstall'
} finally {
    if (Test-Path -LiteralPath (Join-Path $root 'unins000.exe')) { Invoke-Uninstall }
}
