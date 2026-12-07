param(
    [ValidateSet("quick", "medium", "overnight", "multiday")]
    [string]$Profile = "medium",
    [int]$Threads = 12,
    [int]$SeedStart = 50001,
    [string]$OutDir = "prototype\Artifacts\v060_stage4a_campaign"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot

try {
    Write-Host "[Stage 4A] Building MobaSimCli Release..."
    dotnet build tools\MobaSimCli\MobaSimCli.csproj -c Release
    if ($LASTEXITCODE -ne 0) {
        throw "MobaSimCli build failed with exit code $LASTEXITCODE"
    }

    switch ($Profile) {
        "quick" {
            $cmaGens = 2; $cmaPop = 4; $cmaMatches = 4; $distM = 6; $distEp = 16; $ppoIt = 4; $ppoRoll = 6; $ppoEv = 4; $ppoEp = 4; $gateM = 8
        }
        "medium" {
            $cmaGens = 6; $cmaPop = 10; $cmaMatches = 8; $distM = 16; $distEp = 30; $ppoIt = 10; $ppoRoll = 12; $ppoEv = 8; $ppoEp = 6; $gateM = 24
        }
        "overnight" {
            $cmaGens = 12; $cmaPop = 16; $cmaMatches = 12; $distM = 36; $distEp = 45; $ppoIt = 24; $ppoRoll = 24; $ppoEv = 12; $ppoEp = 8; $gateM = 40
        }
        "multiday" {
            $cmaGens = 24; $cmaPop = 20; $cmaMatches = 16; $distM = 64; $distEp = 60; $ppoIt = 48; $ppoRoll = 32; $ppoEv = 16; $ppoEp = 10; $gateM = 60
        }
    }

    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    $logFile = Join-Path $OutDir "campaign_launcher.log"
    Write-Host "[Stage 4A] Starting train-campaign profile=$Profile threads=$Threads out=$OutDir"
    Write-Host "[Stage 4A] Live progress: $OutDir\campaign_progress.md"

    tools\MobaSimCli\bin\Release\net9.0\MobaSimCli.exe train-campaign `
        --cma-gens $cmaGens --cma-pop $cmaPop --cma-matches $cmaMatches `
        --distill-matches $distM --distill-epochs $distEp `
        --ppo-iters $ppoIt --ppo-rollouts $ppoRoll --ppo-eval $ppoEv --ppo-epochs $ppoEp `
        --gate-matches $gateM --threads $Threads --seed-start $SeedStart --out $OutDir 2>&1 | Tee-Object -FilePath $logFile -Append

    if ($LASTEXITCODE -ne 0) {
        throw "train-campaign exited with code $LASTEXITCODE"
    }
    Write-Host "[Stage 4A] Campaign finished successfully. Summary: $OutDir\campaign_summary.txt"
}
finally {
    Pop-Location
}
