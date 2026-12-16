param(
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root "dist\portable"

Push-Location $root
try {
    $scArg = if ($SelfContained) { "true" } else { "false" }
    Write-Host "=== Publicando ConversorUniversal.exe portable (SelfContained=$scArg) ==="

    dotnet publish src/ConversorUniversal.App/ConversorUniversal.App.csproj `
        -c Release `
        -r win-x64 `
        --self-contained $scArg `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $outDir

    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $binDir = Join-Path $outDir "bin"
    New-Item -ItemType Directory -Path $binDir -Force | Out-Null
    $readme = @"
Coloca aqui binarios portables opcionales (ffmpeg.exe, magick.exe, qpdf.exe, gswin64c.exe, pdftoppm.exe, tesseract.exe, soffice.exe, pandoc.exe, 7z.exe).
Conversor Universal da prioridad a esta carpeta bin/ antes de buscar en PATH o rutas estandar de Windows.
"@
    Set-Content -Path (Join-Path $binDir "README.txt") -Value $readme -Encoding UTF8

    Write-Host "Build portable completado en: $outDir"
} finally {
    Pop-Location
}
