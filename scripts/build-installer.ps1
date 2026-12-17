param(
    [switch]$FrameworkDependent,
    [switch]$IncludeEngines,
    [string]$EnginesCacheDir = "packaging\engines-cache"
)

& (Join-Path $PSScriptRoot "build-setup.ps1") `
    -FrameworkDependent:$FrameworkDependent `
    -IncludeEngines:$IncludeEngines `
    -EnginesCacheDir $EnginesCacheDir
exit $LASTEXITCODE
