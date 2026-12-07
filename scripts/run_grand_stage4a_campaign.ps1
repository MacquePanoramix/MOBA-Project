param(
    [ValidateSet('low', 'balanced', 'max')]
    [string]$Profile = 'balanced',
    [int]$Threads = 0,
    [double]$MaxHours = 168.0,
    [double]$DiskCapGb = 40.0,
    [int]$SeedStart = 200001,
    [string]$OutDir = 'prototype\Artifacts\v060_stage4a_grand',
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
$ProgFile = Join-Path $OutDir 'grand_progress.md'
$StateFile = Join-Path $OutDir 'grand_state.json'
$PidFile = Join-Path $OutDir 'campaign_pid.txt'
$StopFile = Join-Path $OutDir 'STOP_REQUESTED'
$StdoutLog = Join-Path $OutDir 'grand_stdout.log'

if ($Status) {
    if (Test-Path $PidFile) {
        $pidVal = [int](Get-Content $PidFile -Raw).Trim()
        $proc = Get-Process -Id $pidVal -ErrorAction SilentlyContinue
        if ($proc) { Write-Host "GrandCampaign RUNNING (PID=$pidVal, CPU=$([math]::Round($proc.CPU,1))s)" }
        else { Write-Host "GrandCampaign NOT RUNNING (last PID=$pidVal)" }
    } else {
        Write-Host "No campaign_pid.txt in $OutDir"
    }
    if (Test-Path $ProgFile) { Get-Content $ProgFile }
    exit 0
}

if ($StopGraceful) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
    Set-Content -Path $StopFile -Value "Requested at $(Get-Date -Format o)" -Encoding UTF8
    Write-Host "Wrote STOP_REQUESTED sentinel -> $StopFile. Campaign will finish current iteration/gen and checkpoint cleanly."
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
    'grand-campaign',
    '--threads', $Threads,
    '--max-hours', $MaxHours,
    '--disk-cap-gb', $DiskCapGb,
    '--seed-start', $SeedStart,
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
    # Launch genuinely detached independent OS process via cmd /c start /b
    $StderrLog = Join-Path $OutDir 'grand_stderr.log'
    $proc = Start-Process -FilePath $CliExe -ArgumentList $argLine -WorkingDirectory $RepoRoot -WindowStyle Hidden -RedirectStandardOutput $StdoutLog -RedirectStandardError $StderrLog -PassThru
    Set-Content -Path $PidFile -Value $proc.Id -Encoding UTF8
    Write-Host "Launched DETACHED Grand-Scale Campaign (PID=$($proc.Id), Threads=$Threads, MaxHours=$MaxHours, OutDir=$OutDir)"
    Write-Host "Monitor: powershell -File scripts\run_grand_stage4a_campaign.ps1 -Status -OutDir `"$OutDir`""
    Write-Host "Stop cleanly: powershell -File scripts\run_grand_stage4a_campaign.ps1 -StopGraceful -OutDir `"$OutDir`""
    Write-Host "Resume later: powershell -File scripts\run_grand_stage4a_campaign.ps1 -Resume -Detach -Profile $Profile -OutDir `"$OutDir`""
    exit 0
}

Write-Host "Running Grand-Scale Campaign in foreground: $CliExe $argLine"
$fgProc = Start-Process -FilePath $CliExe -ArgumentList $argLine -WorkingDirectory $RepoRoot -NoNewWindow -PassThru
Set-Content -Path $PidFile -Value $fgProc.Id -Encoding UTF8
$fgProc.WaitForExit()
exit $fgProc.ExitCode
