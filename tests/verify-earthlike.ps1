param(
    [string]$ReportDirectory = "tests/World.Tests.Local/bin/earthlike/acceptance",
    [switch]$SummarizeOnly
)

$ErrorActionPreference = "Stop"
Push-Location (Join-Path $PSScriptRoot "..")
try {
    $project = "tests/World.Tests.Local"
    $ReportDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReportDirectory)
    if (!$SummarizeOnly) {
        dotnet build $project --configuration Release
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    $summary = foreach ($seed in 42..51) {
        $path = Join-Path $ReportDirectory "seed-$seed.json"
        if (!$SummarizeOnly) {
            dotnet run --no-build --configuration Release --project $project -- --earthlike-audit 4 $seed $path | Out-Host
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
        $report = Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($report.Seed -ne $seed -or $report.Resolution -ne 4 -or $report.CompletedRounds -ne 100 -or
            ($report.Samples.Round -join ',') -ne '0,1,25,50,75,98,99,100') {
            throw "Unexpected sample sequence or world in $path"
        }
        $last = $report.Samples[-1]
        $terrain = $last.Terrain
        if ($last.MaxRelativeSolidError -gt 1e-9 -or $last.MaxRelativeWaterError -gt 1e-9) {
            throw "Conservation check failed in $path"
        }
        $belt = $last.Mountains.Belts | Where-Object { $_.Streak -ge 3 -and $_.SpanKm -ge 300 } |
            Sort-Object -Property SpanKm -Descending | Select-Object -First 1
        $land = $terrain.LandFraction -ge 0.25 -and $terrain.LandFraction -le 0.35
        if ($land -ne $report.LandInRange -or ($null -ne $belt) -ne $report.PersistentBelt) {
            throw "Inconsistent acceptance flags in $path"
        }
        [pscustomobject]@{
            Seed = $seed
            LandPercent = [Math]::Round(100 * $terrain.LandFraction, 3)
            InitialLandPercent = [Math]::Round(100 * $report.Samples[0].Terrain.LandFraction, 3)
            LandInRange = $land
            MajorLandmasses = $terrain.MajorLandmasses
            MainOceanPercent = [Math]::Round(100 * $terrain.MainOceanFraction, 3)
            InlandPercent = [Math]::Round(100 * $terrain.InlandFraction, 2)
            MedianReliefM = [Math]::Round($terrain.MedianReliefM, 1)
            LowlandPercent = [Math]::Round(100 * $terrain.LowlandFraction, 2)
            HighlandPercent = [Math]::Round(100 * $terrain.HighlandFraction, 2)
            ShallowPercent = [Math]::Round(100 * $terrain.ShallowFraction, 2)
            DeepPercent = [Math]::Round(100 * $terrain.DeepFraction, 2)
            DeepCoastPercent = [Math]::Round(100 * $terrain.DeepCoastFraction, 2)
            CoastSlopeP90 = [Math]::Round($terrain.CoastSlopeP90MPerKm, 2)
            MedianDepthM = [Math]::Round($terrain.MedianDepthM)
            PeakM = [Math]::Round($last.MaximumHeightM)
            PersistentSpanKm = [Math]::Round([double]$belt.SpanKm)
            PersistentBelt = $report.PersistentBelt
            ContinentalClosingEdgeRounds = $last.ContinentalClosingEdgeRounds
            ContinentalOpeningEdgeRounds = $last.ContinentalOpeningEdgeRounds
            OceanOpeningEdgeRounds = $last.OceanOpeningEdgeRounds
            SubductionEdgeRounds = $last.SubductionEdgeRounds
            NewOceanCellRounds = $last.NewOceanCellRounds
            CumulativeEmergenceKm2 = $last.CumulativeEmergenceKm2
            CumulativeFloodingKm2 = $last.CumulativeFloodingKm2
            SolidError = $last.MaxRelativeSolidError
            WaterError = $last.MaxRelativeWaterError
            InitialFingerprint = $report.InitialFingerprint
        }
    }
    $summary | Export-Csv -LiteralPath (Join-Path $ReportDirectory "summary.csv") -NoTypeInformation -Encoding UTF8
    $summary | Format-Table Seed, LandPercent, MajorLandmasses, MainOceanPercent, ShallowPercent, PeakM, PersistentSpanKm
    $beltCount = @($summary | Where-Object PersistentBelt).Count
    $landCount = @($summary | Where-Object LandInRange).Count
    Write-Host "Persistent mountain belts $beltCount/10. Land in range $landCount/10."
    if ($beltCount -lt 6 -or $landCount -lt 10) { exit 1 }
}
finally {
    Pop-Location
}
