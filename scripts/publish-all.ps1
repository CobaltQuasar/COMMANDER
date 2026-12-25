param(
    [string[]]$Apps = @(
        "SpaceCommander",
        "TimeCommander",
        "GlyphCommander",
        "AltSpace",
        "CalcCommander",
        "ClipCommander",
        "ViewCommander",
        "KryptCommander"
    )
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

foreach ($app in $Apps) {
    $proj = Join-Path $root "src\$app\$app.csproj"
    if (-not (Test-Path $proj)) {
        Write-Host "Skipping $app (project not found: $proj)" -ForegroundColor Yellow
        continue
    }

    $out = Join-Path $root "dist\$app"
    New-Item -ItemType Directory -Force -Path $out | Out-Null

    Write-Host "Publishing $app..." -ForegroundColor Cyan
    dotnet publish $proj -c Release -r win-x64 --self-contained false `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -p:DebugSymbols=false -o $out | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed for $app"
    }

    if ($app -eq "AltSpace") {
        $built = Join-Path $out "AltSpace.exe"
        $final = Join-Path $out "AltSpace-framework-dependent-win-x64.exe"
        if (Test-Path $built) {
            Move-Item -LiteralPath $built -Destination $final -Force
        }
    }
}

Write-Host "All publishes finished." -ForegroundColor Green
