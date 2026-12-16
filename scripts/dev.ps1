$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    dotnet run --project src/ConversorUniversal.App/ConversorUniversal.App.csproj
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
