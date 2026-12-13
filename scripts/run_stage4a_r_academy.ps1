param(
    [ValidateSet('low', 'balanced', 'max')]
    [string]$Profile = 'balanced',
    [int]$Threads = 0,
    [double]$MaxHours = 168.0,
    [double]$DiskCapGb = 40.0,
    [string]$OutDir = 'prototype\Artifacts\v060_stage4a_r_academy',
    [string]$SeedPolicy = 'prototype\Artifacts\v060_stage4a_campaign\phase1_league_cmaes\best_league_params.json',
    [string]$SeedLearned = '',
    [switch]$Smoke,
    [switch]$Detach,
    [switch]$Status,
    [switch]$StopGraceful,
    [switch]$Resume
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $RepoRoot

if ($Threads -le 0) {
    $Threads = switch ($Profile) {
        'low' { 12 }
        'balanced' { 24 }
        'max' { 28 }
    }
}

$CliExe = Join-Path $RepoRoot 'tools\MobaSimCli\bin\Release\net9.0\MobaSimCli.exe'
$ProgFile = Join-Path $OutDir 'academy_progress.md'
$PidFile = Join-Path $OutDir 'academy_pid.txt'
$StopFile = Join-Path $OutDir 'STOP_REQUESTED'
$StdoutLog = Join-Path $OutDir 'academy_stdout.log'
$StderrLog = Join-Path $OutDir 'academy_stderr.log'

if ($Status) {
    if (Test-Path $PidFile) {
        $pidVal = [int](Get-Content $PidFile -Raw).Trim()
        $proc = Get-Process -Id $pidVal -ErrorAction SilentlyContinue
        if ($proc) { Write-Host "AcademyCampaign RUNNING (PID=$pidVal, CPU=$([math]::Round($proc.CPU,1))s)" }
        else { Write-Host "AcademyCampaign NOT RUNNING (last PID=$pidVal)" }
    } else {
        Write-Host "No academy_pid.txt in $OutDir"
    }
    if (Test-Path $ProgFile) { Get-Content $ProgFile }
    exit 0
}

if ($StopGraceful) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
    Set-Content -Path $StopFile -Value "Requested at $(Get-Date -Format o)" -Encoding UTF8
    Write-Host "Wrote STOP_REQUESTED sentinel -> $StopFile. Academy will finish current iteration/stage and checkpoint cleanly."
    exit 0
}

# Remove stale STOP_REQUESTED when starting or resuming intentionally
if (Test-Path $StopFile) { Remove-Item $StopFile -Force }

if (-not (Test-Path $CliExe) -or -not $Resume) {
    Write-Host "Building MobaSimCli Release..."
    dotnet build tools\MobaSimCli\MobaSimCli.csproj -c Release | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed!" }
}

$argList = @(
    'academy-campaign',
    '--threads', $Threads,
    '--max-hours', $MaxHours,
    '--disk-cap-gb', $DiskCapGb,
    '--out', "`"$OutDir`""
)
if ($SeedPolicy -and (Test-Path $SeedPolicy)) {
    $argList += @('--seed-policy', "`"$SeedPolicy`"")
}
if ($SeedLearned -and (Test-Path $SeedLearned)) {
    $argList += @('--seed-learned', "`"$SeedLearned`"")
}
if ($Smoke) {
    $argList += '--smoke'
}
$argLine = $argList -join ' '

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

if ($Detach) {
    $proc = Start-Process -FilePath $CliExe -ArgumentList $argLine -WorkingDirectory $RepoRoot -WindowStyle Hidden -RedirectStandardOutput $StdoutLog -RedirectStandardError $StderrLog -PassThru
    Set-Content -Path $PidFile -Value $proc.Id -Encoding UTF8
    Write-Host "Launched DETACHED Stage 4A-R Academy Campaign (PID=$($proc.Id), Threads=$Threads, MaxHours=$MaxHours, OutDir=$OutDir)"
    Write-Host "Monitor: powershell -ExecutionPolicy Bypass -File scripts\run_stage4a_r_academy.ps1 -Status -OutDir `"$OutDir`""
    Write-Host "Stop cleanly: powershell -ExecutionPolicy Bypass -File scripts\run_stage4a_r_academy.ps1 -StopGraceful -OutDir `"$OutDir`""
    Write-Host "Resume later: powershell -ExecutionPolicy Bypass -File scripts\run_stage4a_r_academy.ps1 -Resume -Detach -Profile $Profile -OutDir `"$OutDir`""
    exit 0
}

Write-Host "Running Stage 4A-R Academy Campaign in foreground: $CliExe $argLine"
$fgProc = Start-Process -FilePath $CliExe -ArgumentList $argLine -WorkingDirectory $RepoRoot -NoNewWindow -PassThru
Set-Content -Path $PidFile -Value $fgProc.Id -Encoding UTF8
$fgProc.WaitForExit()
exit $fgProc.ExitCode
