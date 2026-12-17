param(
    [switch]$FrameworkDependent,
    [switch]$IncludeEngines,
    [string]$EnginesCacheDir = "packaging\engines-cache",
    [switch]$SkipZip
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
[xml]$propsXml = Get-Content (Join-Path $root "Directory.Build.props")
$version = $propsXml.Project.PropertyGroup.Version.Trim()
$outDir = Join-Path $root "dist\portable"
$zipPath = Join-Path $root "dist\Recast-Portable-$version-win-x64.zip"

Push-Location $root
try {
    if (Test-Path $outDir) {
        Remove-Item $outDir -Recurse -Force
    }

    $scArg = if ($FrameworkDependent) { "false" } else { "true" }
    Write-Host "=== Publicando Recast.exe 100% Portable (SelfContained=$scArg, win-x64) ==="

    dotnet publish src/ConversorUniversal.App/ConversorUniversal.App.csproj `
        -c Release `
        -r win-x64 `
        --self-contained $scArg `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $outDir

    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    # Marcador oficial de Modo Portable (USB-ready, cero rastro en %AppData% ni Registro)
    Set-Content -Path (Join-Path $outDir "portable.mode") -Value "Recast Portable Mode — guarda config, workflows, logs y bin/ en rutas relativas." -Encoding UTF8

    foreach ($sub in @("data\config", "data\workflows", "data\logs", "bin")) {
        New-Item -ItemType Directory -Path (Join-Path $outDir $sub) -Force | Out-Null
    }

    $binDir = Join-Path $outDir "bin"
    $readme = @"
Coloca aqui binarios portables opcionales (ffmpeg, magick, qpdf, ghostscript, poppler, tesseract, pandoc, 7z).
Recast da prioridad a esta carpeta bin/ y en modo portable guarda todos sus datos dentro de data/.
"@
    Set-Content -Path (Join-Path $binDir "README.txt") -Value $readme -Encoding UTF8

    if ($IncludeEngines) {
        $resolvedCache = if ([System.IO.Path]::IsPathRooted($EnginesCacheDir)) { $EnginesCacheDir } else { Join-Path $root $EnginesCacheDir }
        if (Test-Path $resolvedCache) {
            Write-Host "=== Incluyendo motores offline desde: $resolvedCache ==="
            Copy-Item -Path (Join-Path $resolvedCache "*") -Destination $binDir -Recurse -Force
        } else {
            Write-Warning "Se indico -IncludeEngines pero no existe la carpeta: $resolvedCache"
        }
    }

    if (-not $SkipZip) {
        if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
        Write-Host "=== Empaquetando ZIP portable: $zipPath ==="
        Compress-Archive -Path (Join-Path $outDir "*") -DestinationPath $zipPath -Force

        # Generar o actualizar dist/SHA256SUMS.txt compatible con GitSelfUpdateService
        $sumsPath = Join-Path $root "dist\SHA256SUMS.txt"
        $zipFileName = [System.IO.Path]::GetFileName($zipPath)
        $hashHex = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $existingLines = @()
        if (Test-Path $sumsPath) {
            $existingLines = Get-Content -Path $sumsPath | Where-Object { $_ -and ($_ -notmatch "\s+\*?$([regex]::Escape($zipFileName))$") }
        }
        $allLines = @($existingLines) + "$hashHex  $zipFileName"
        Set-Content -Path $sumsPath -Value $allLines -Encoding ASCII
        Write-Host "=== SHA256SUMS.txt actualizado: $hashHex  $zipFileName ==="
    }

    Write-Host "Build portable completado en: $outDir"
} finally {
    Pop-Location
}
