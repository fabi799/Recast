param(
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$portableScript = Join-Path $PSScriptRoot "build-portable.ps1"
$installerDir = Join-Path $root "dist\installer"

& $portableScript -SelfContained:$SelfContained
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

New-Item -ItemType Directory -Path $installerDir -Force | Out-Null

$issPath = Join-Path $installerDir "ConversorUniversal.iss"
$issContent = @"
[Setup]
AppName=Conversor Universal
AppVersion=0.2.0
DefaultDirName={autopf}\Conversor Universal
DefaultGroupName=Conversor Universal
OutputDir=.
OutputBaseFilename=ConversorUniversal-Setup-0.2.0
Compression=lzma
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible

[Files]
Source: "..\portable\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Conversor Universal"; Filename: "{app}\ConversorUniversal.exe"
Name: "{autodesktop}\Conversor Universal"; Filename: "{app}\ConversorUniversal.exe"
"@

Set-Content -Path $issPath -Value $issContent -Encoding UTF8

$iscc = Get-Command ISCC.exe -ErrorAction SilentlyContinue
if ($null -eq $iscc) {
    $defaultIscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    if (Test-Path $defaultIscc) {
        $iscc = Get-Item $defaultIscc
    }
}

if ($null -ne $iscc) {
    & $iscc.FullName $issPath
    exit $LASTEXITCODE
} else {
    Write-Host "Script Inno Setup generado en: $issPath"
    Write-Host "Inno Setup (ISCC.exe) no esta instalado. Puedes instalarlo con: winget install JRSoftware.InnoSetup"
}
