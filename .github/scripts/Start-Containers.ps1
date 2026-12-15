<#
.SYNOPSIS
    Starts the e2e job's SQL Server and Mailpit containers, retrying stalled image pulls.

.DESCRIPTION
    Replaces job services: GitHub pulls service images before any step runs, with no timeout or
    retry, so a stalled registry download hangs the job. Here each pull gets -PullTimeoutSeconds and
    -Attempts tries.

    -Start runs in the background from an early step (so pulls overlap the build), writing its
    output and then a done marker to -StateDirectory. -Wait, in the step that needs the containers,
    waits for the marker, prints the output, and fails when the start failed.

.EXAMPLE
    ./.github/scripts/Start-Containers.ps1 -Start -SqlImage $sql -MailpitImage $mailpit -StateDirectory $dir
    ./.github/scripts/Start-Containers.ps1 -Wait -StateDirectory $dir
#>
[CmdletBinding(DefaultParameterSetName = 'Start')]
param (
    [Parameter(ParameterSetName = 'Start', Mandatory)]
    [switch]$Start,

    [Parameter(ParameterSetName = 'Wait', Mandatory)]
    [switch]$Wait,

    [Parameter(ParameterSetName = 'Start', Mandatory)]
    [string]$SqlImage,

    [Parameter(ParameterSetName = 'Start', Mandatory)]
    [string]$MailpitImage,

    # The repository's local-development sa password (examples/DancingGoat/appsettings.json)
    [Parameter(ParameterSetName = 'Start')]
    [string]$SqlPassword = 'Pass@12345',

    [Parameter(ParameterSetName = 'Start')]
    [int]$PullTimeoutSeconds = 240,

    [Parameter(ParameterSetName = 'Start')]
    [int]$Attempts = 3,

    [Parameter(ParameterSetName = 'Start')]
    [int]$HealthTimeoutSeconds = 180,

    [Parameter(ParameterSetName = 'Wait')]
    # Above -Start's worst case with its defaults: 2 images x 3 attempts x 240 s, then 180 s for health
    [int]$WaitTimeoutSeconds = 1800,

    [Parameter(Mandatory)]
    [string]$StateDirectory
)

$ErrorActionPreference = 'Stop'
$log = Join-Path $StateDirectory 'containers.log'
$done = Join-Path $StateDirectory 'containers.done'

if ($Wait) {
    $deadline = (Get-Date).AddSeconds($WaitTimeoutSeconds)
    while (-not (Test-Path $done)) {
        if ((Get-Date) -gt $deadline) {
            if (Test-Path $log) { Get-Content $log }
            throw "Containers not started after $WaitTimeoutSeconds seconds."
        }
        Start-Sleep -Seconds 2
    }
    Get-Content $log
    $result = (Get-Content $done -Raw).Trim()
    if ($result -ne 'ok') { throw "Starting containers failed: $result" }
    return
}

New-Item -ItemType Directory -Force $StateDirectory | Out-Null
Remove-Item $done -ErrorAction SilentlyContinue

# Written to a temporary file and renamed, so -Wait never sees a marker without its content
function Set-Done([string]$result) {
    $temporary = "$done.tmp"
    Set-Content $temporary $result
    Move-Item $temporary $done -Force
}

function Write-Log([string]$message) {
    $line = "[$((Get-Date).ToUniversalTime().ToString('HH:mm:ss'))] $message"
    Add-Content $log $line
    Write-Host $line
}

function Invoke-Pull([string]$image) {
    for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
        Write-Log "Pulling $image (attempt $attempt of $Attempts)"
        # timeout ends a stalled download; exit code 124 means it ran out of time
        $output = & timeout $PullTimeoutSeconds docker pull --quiet $image 2>&1
        $exitCode = $LASTEXITCODE
        if ($exitCode -eq 0) {
            Write-Log "Pulled $image"
            return
        }
        $reason = if ($exitCode -eq 124) { "stalled for $PullTimeoutSeconds seconds" } else { "exit code $exitCode`: $output" }
        Write-Log "Pull of $image failed ($reason)"
    }
    throw "Could not pull $image after $Attempts attempts."
}

function Invoke-Docker([string[]]$arguments) {
    $output = & docker @arguments 2>&1
    if ($LASTEXITCODE -ne 0) { throw "docker $($arguments[0]) failed: $output" }
}

try {
    # Mailpit first: small, so a stalled SQL pull does not also delay it
    Invoke-Pull $MailpitImage
    Invoke-Docker @('run', '-d', '--name', 'mailpit', '-p', '1025:1025', '-p', '8025:8025', $MailpitImage)
    Write-Log 'Started mailpit'

    Invoke-Pull $SqlImage
    Invoke-Docker @(
        'run', '-d', '--name', 'sql', '-p', '1433:1433',
        '-e', 'ACCEPT_EULA=Y', '-e', "MSSQL_SA_PASSWORD=$SqlPassword",
        '--health-cmd', "/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P '$SqlPassword' -C -Q 'SELECT 1'",
        '--health-interval', '5s', '--health-timeout', '5s', '--health-retries', '1000',
        $SqlImage)
    Write-Log 'Started sql; waiting for it to accept connections'

    $deadline = (Get-Date).AddSeconds($HealthTimeoutSeconds)
    while ((docker inspect --format '{{.State.Health.Status}}' sql) -ne 'healthy') {
        if ((Get-Date) -gt $deadline) {
            docker logs --tail 50 sql 2>&1 | ForEach-Object { Write-Log "sql: $_" }
            throw "sql not healthy after $HealthTimeoutSeconds seconds."
        }
        Start-Sleep -Seconds 2
    }
    Write-Log 'sql is healthy'
    Set-Done 'ok'
}
catch {
    Write-Log $_.Exception.Message
    Set-Done $_.Exception.Message
    exit 1
}
