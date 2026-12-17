param(
    [switch]$FrameworkDependent,
    [switch]$IncludeEngines,
    [string]$EnginesCacheDir = "packaging\engines-cache"
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
[xml]$propsXml = Get-Content (Join-Path $root "Directory.Build.props")
$version = $propsXml.Project.PropertyGroup.Version.Trim()
$stagingDir = Join-Path $root "dist\setup-staging"
$installerDir = Join-Path $root "dist\installer"

Push-Location $root
try {
    if (Test-Path $stagingDir) {
        Remove-Item $stagingDir -Recurse -Force
    }

    $scArg = if ($FrameworkDependent) { "false" } else { "true" }
    Write-Host "=== Publicando staging de instalador Recast (SelfContained=$scArg, win-x64) ==="

    dotnet publish src/ConversorUniversal.App/ConversorUniversal.App.csproj `
        -c Release `
        -r win-x64 `
        --self-contained $scArg `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $stagingDir

    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    # En modo Instalado NO debe existir portable.mode (los datos van a %AppData%\Recast y bin a %LocalAppData%\Recast\bin)
    $portableMarker = Join-Path $stagingDir "portable.mode"
    if (Test-Path $portableMarker) { Remove-Item $portableMarker -Force }

    if ($IncludeEngines) {
        $resolvedCache = if ([System.IO.Path]::IsPathRooted($EnginesCacheDir)) { $EnginesCacheDir } else { Join-Path $root $EnginesCacheDir }
        if (Test-Path $resolvedCache) {
            $bundledBin = Join-Path $stagingDir "bin"
            New-Item -ItemType Directory -Path $bundledBin -Force | Out-Null
            Write-Host "=== Incluyendo motores offline en Setup.exe desde: $resolvedCache ==="
            Copy-Item -Path (Join-Path $resolvedCache "*") -Destination $bundledBin -Recurse -Force
        } else {
            Write-Warning "Se indico -IncludeEngines pero no existe la carpeta: $resolvedCache"
        }
    }

    New-Item -ItemType Directory -Path $installerDir -Force | Out-Null
    $issPath = Join-Path $installerDir "Recast.iss"
    $iconRel = "..\..\src\ConversorUniversal.App\Assets\recast.ico"

    $issContent = @"
[Setup]
AppId={{8F6A9C32-7B4B-4E91-9A2D-7F1D9B5E2A11}
AppName=Recast
AppVersion=$version
AppPublisher=fabi799
AppPublisherURL=https://github.com/fabi799/Recast
DefaultDirName={autopf}\Recast
DefaultGroupName=Recast
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
SetupIconFile=$iconRel
UninstallDisplayIcon={app}\Recast.exe
OutputDir=..
OutputBaseFilename=Recast-Setup-$version
Compression=lzma2
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear un acceso directo en el Escritorio"; GroupDescription: "Accesos directos:"; Flags: unchecked

[Files]
Source: "..\setup-staging\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Recast"; Filename: "{app}\Recast.exe"
Name: "{group}\Desinstalar Recast"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Recast"; Filename: "{app}\Recast.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Recast.exe"; Description: "Abrir Recast al finalizar"; Flags: nowait postinstall skipifsilent
"@

    Set-Content -Path $issPath -Value $issContent -Encoding UTF8

    $iscc = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($null -eq $iscc) {
        foreach ($candidate in @(
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
            "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
            "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
        )) {
            if (Test-Path $candidate) {
                $iscc = Get-Item $candidate
                break
            }
        }
    }

    if ($null -eq $iscc) {
        $regPaths = @(
            "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*",
            "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*",
            "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*"
        )
        $innoReg = Get-ItemProperty $regPaths -ErrorAction SilentlyContinue |
            Where-Object { $_.DisplayName -like '*Inno Setup*' -and $_.InstallLocation } |
            Select-Object -First 1
        if ($null -ne $innoReg) {
            $regCandidate = Join-Path $innoReg.InstallLocation "ISCC.exe"
            if (Test-Path $regCandidate) {
                $iscc = Get-Item $regCandidate
            }
        }
    }

    if ($null -ne $iscc) {
        Write-Host "=== Compilando Setup.exe con Inno Setup ==="
        & $iscc.FullName $issPath
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        $setupExe = Join-Path $root "dist\Recast-Setup-$version.exe"
        if (Test-Path $setupExe) {
            $sumsPath = Join-Path $root "dist\SHA256SUMS.txt"
            $setupName = [System.IO.Path]::GetFileName($setupExe)
            $hashHex = (Get-FileHash -Path $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()
            $existingLines = @()
            if (Test-Path $sumsPath) {
                $existingLines = Get-Content -Path $sumsPath | Where-Object { $_ -and ($_ -notmatch "\s+\*?$([regex]::Escape($setupName))$") }
            }
            $allLines = @($existingLines) + "$hashHex  $setupName"
            Set-Content -Path $sumsPath -Value $allLines -Encoding ASCII
            Write-Host "=== SHA256SUMS.txt actualizado: $hashHex  $setupName ==="
        }
        exit 0
    } else {
        Write-Host "Script Inno Setup generado en: $issPath"
        Write-Host "Staging autocontenido listo en: $stagingDir"
        Write-Host "Para compilar Recast-Setup-$version.exe instala Inno Setup: winget install JRSoftware.InnoSetup"
    }
} finally {
    Pop-Location
}
