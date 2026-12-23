param(
    [Parameter(Mandatory)][string]$Msi,
    # Optional newer MSI: after the reinstall, upgrade to it and check the data and the active version.
    [string]$UpgradeMsi
)

$ErrorActionPreference = 'Stop'
$msiPath = (Resolve-Path -LiteralPath $Msi).Path
$repo = Split-Path -Parent $PSScriptRoot
$root = Join-Path $repo ".local\install smoke $([guid]::NewGuid().ToString('N'))"
$logs = Join-Path $repo ".local\install smoke logs"
New-Item -ItemType Directory -Force $logs | Out-Null
if (Get-ItemProperty -LiteralPath 'HKCU:\Software\Akatsukisoft\Yosuga' -Name InstallDirectory -ErrorAction SilentlyContinue) {
    throw 'Use a Windows profile without an installed Yosuga MSI'
}
$portReservation = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$portReservation.Start()
$port = $portReservation.LocalEndpoint.Port
$portReservation.Stop()
$address = "http://127.0.0.1:$port"

function Invoke-Msi([string[]]$Arguments, [string]$Name) {
    $log = Join-Path $logs "$Name-$([guid]::NewGuid().ToString('N')).log"
    $process = Start-Process msiexec.exe -ArgumentList ($Arguments + @('/qn', '/norestart', '/l*v', "`"$log`"")) -Wait -PassThru
    if ($process.ExitCode) { throw "msiexec $Name exit $($process.ExitCode) (log: $log)" }
}

function Invoke-Setup([string]$Path, [string]$Name, [string[]]$Options = @()) {
    Invoke-Msi (@('/i', "`"$Path`"", "INSTALLFOLDER=`"$root\`"", 'YOSUGA_PATH=0') + $Options) $Name
}

# The option "Start Yosuga when I sign in" is a logon task of the current user.
function Assert-StartupTask([bool]$Expected) {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $task = Get-ScheduledTask -TaskName "Yosuga-$sid" -ErrorAction SilentlyContinue
    if ([bool]$task -ne $Expected) { throw "Startup task: expected $Expected" }
    if ($task -and ($task.Actions[0].Execute -ne $launcher -or $task.Actions[0].Arguments -ne '--delegate tray')) {
        throw 'The startup task does not start this installation'
    }
}

function Invoke-Control([string]$Verb, [string]$ExpectedState) {
    $output = & $launcher --delegate cli server $Verb
    if ($LASTEXITCODE) { throw "Server control $Verb failed with exit code $LASTEXITCODE" }
    if ($ExpectedState -and ($output | ConvertFrom-Json).data.state -ne $ExpectedState) {
        throw "Server control $Verb did not report $ExpectedState"
    }
}

function Read-State { Get-Content -LiteralPath $state -Raw | ConvertFrom-Json }

function Assert-Collection {
    $collections = Invoke-RestMethod "$address/api/v1/collections"
    if (-not $collections.success -or ($collections.data | ConvertTo-Json -Depth 8) -notmatch 'Install smoke') {
        throw 'The collection was not preserved'
    }
}

Invoke-Setup $msiPath 'install' 'YOSUGA_STARTUP=0'
$installed = $true
$launcher = Join-Path $root 'bin\Yosuga.StdioProxy.exe'
$settings = Join-Path $root 'config\settings.json'
$database = Join-Path $root 'data\yosuga.db'
$state = Join-Path $root 'config\install-state.json'
try {
    if (-not (Test-Path -LiteralPath (Join-Path $root 'logs')) -or
        (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name Yosuga -ErrorAction SilentlyContinue)) {
        throw 'Install created unexpected folders or options'
    }
    Assert-StartupTask $false
    [IO.File]::WriteAllText($settings, (@{ server = @{ port = $port } } | ConvertTo-Json -Compress))
    Invoke-Control 'start'
    Invoke-Control 'status' 'Running'
    Invoke-Control 'pause' 'Paused'
    Invoke-Control 'resume' 'Running'
    $page = Invoke-WebRequest -UseBasicParsing "$address/"
    if ($page.StatusCode -ne 200 -or $page.Content -notmatch '<title>Yosuga</title>') { throw 'Web UI missing' }
    $request = @{ Method = 'Post'; ContentType = 'application/json'; Body = '{"name":"Install smoke"}' }
    $collection = Invoke-RestMethod "$address/api/v1/collections" @request
    if (-not $collection.success) { throw 'Smoke collection was not created' }
    $before = (Read-State).database_instance_id

    # Uninstall while the server runs: the uninstaller stops it and keeps config, data and logs.
    Invoke-Msi @('/x', "`"$msiPath`"") 'uninstall'
    $installed = $false
    if ((Test-Path -LiteralPath $launcher) -or (Test-Path -LiteralPath (Join-Path $root 'app')) -or
        -not (Test-Path -LiteralPath $database) -or -not (Test-Path -LiteralPath $settings)) {
        throw 'Uninstall did not preserve the expected files'
    }
    # The kept state may name another version (one a Tray update added); the uninstaller removed its folder.
    $kept = Read-State
    $kept.current_version = '0.9.0.0'
    [IO.File]::WriteAllText($state, ($kept | ConvertTo-Json -Depth 5 -Compress))

    Invoke-Setup $msiPath 'reinstall' 'YOSUGA_STARTUP=1'
    $installed = $true
    Assert-StartupTask $true
    Invoke-Control 'start'
    if ((Read-State).database_instance_id -ne $before) { throw 'Reinstall did not preserve database identity' }
    $version = (Get-Content -LiteralPath (Join-Path $root 'bin\initial-version.txt') -Raw).Trim()
    if ((Read-State).current_version -ne $version) { throw 'Reinstall did not adopt the installed version' }
    Assert-Collection
    $result = 'PASS: install, server control, Web UI, uninstall, persisted database, reinstall'

    if ($UpgradeMsi) {
        # Upgrade while the server runs: the old product (and its version folder) is removed first, so there is
        # nothing to roll back to.
        Invoke-Setup (Resolve-Path -LiteralPath $UpgradeMsi).Path 'upgrade'
        $msiPath = (Resolve-Path -LiteralPath $UpgradeMsi).Path
        # The upgrade keeps the previous choice.
        Assert-StartupTask $true
        Invoke-Control 'start'
        $upgraded = (Get-Content -LiteralPath (Join-Path $root 'bin\initial-version.txt') -Raw).Trim()
        $after = Read-State
        if ($upgraded -eq $version -or $after.current_version -ne $upgraded -or $null -ne $after.previous_version -or
            $after.database_instance_id -ne $before) { throw 'Upgrade did not switch to the new version' }
        if (Test-Path -LiteralPath (Join-Path $root "app\$version")) { throw 'Upgrade left the replaced version folder' }
        Assert-Collection
        $result += ', upgrade'
    }
    Invoke-Msi @('/x', "`"$msiPath`"") 'final-uninstall'
    $installed = $false
    Assert-StartupTask $false
    $result + ', startup task'
} finally {
    if ($installed) { Invoke-Msi @('/x', "`"$msiPath`"") 'cleanup' }
}
