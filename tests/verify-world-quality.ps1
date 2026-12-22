param(
    [string]$OutputDir = ("runs/world-quality-" + (Get-Date -Format "yyyyMMdd-HHmmss")),
    [string]$Before,
    [switch]$Validation
)

$ErrorActionPreference = "Stop"
Push-Location (Join-Path $PSScriptRoot "..")
try {
    if (Test-Path -LiteralPath $OutputDir) { throw "Choose a new output directory: $OutputDir" }
    $compare = @()
    if ($Before) {
        if (!(Test-Path -LiteralPath (Join-Path $Before "quality.csv"))) { throw "Missing baseline in $Before" }
        $compare = @("--before", $Before)
    }
    dotnet build tests/World.Tests.Local -c Release -m:1 --nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $sampleOptions = @()
    if ($Validation) { $sampleOptions += "--validation" }
    dotnet tests/World.Tests.Local/bin/Release/net8.0/World.Tests.Local.dll --world-quality $OutputDir @sampleOptions
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    python -X utf8 tests/render_world_quality.py $OutputDir $OutputDir @compare
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Output "Report: $OutputDir"
}
finally {
    Pop-Location
}
