$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    Write-Host "=== [1/2] Compilando solucion (Release) ==="
    dotnet build ConversorUniversal.sln -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "=== [2/2] Ejecutando pruebas xUnit (Release) ==="
    dotnet test ConversorUniversal.sln -c Release --no-build --verbosity normal
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
