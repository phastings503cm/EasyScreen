<#
.SYNOPSIS
    Builds EasyScreen for Windows: a self-contained single-file EasyScreen.exe, a zip and
    (when Inno Setup is installed) a per-user installer, each with a .sha256 file.

.EXAMPLE
    ./windows/scripts/build.ps1 -Version 1.4.0 -Runtime win-x64

.OUTPUTS
    windows/artifacts/publish/<rid>/EasyScreen.exe          (the published app)
    windows/artifacts/EasyScreen-<version>-<rid>.zip         (+ .zip.sha256)
    windows/artifacts/EasyScreen-<version>-<rid>-setup.exe   (+ -setup.exe.sha256, needs ISCC.exe)
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string] $Version,

    [ValidateSet('win-x64', 'win-arm64')]
    [string] $Runtime = 'win-x64',

    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$windowsRoot = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $windowsRoot
$project = Join-Path $windowsRoot 'src/EasyScreen/EasyScreen.csproj'
$artifacts = Join-Path $windowsRoot 'artifacts'
# The published exe stays in a subfolder so it never matches artifacts/EasyScreen-*.exe.
$publishDir = Join-Path $artifacts "publish/$Runtime"
$baseName = "EasyScreen-$Version-$Runtime"

function Invoke-Native([string] $what, [scriptblock] $command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)" }
}

function Write-Checksum([string] $path) {
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant()
    $name = Split-Path -Leaf $path
    Set-Content -LiteralPath "$path.sha256" -Value "$hash  $name" -NoNewline -Encoding ascii
    Write-Host "  $name  sha256 $hash"
}

$dotnet = if ($env:DOTNET_EXE) { $env:DOTNET_EXE } else { 'dotnet' }
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

Write-Host "Publishing EasyScreen $Version for $Runtime..."
Invoke-Native 'dotnet publish' {
    & $dotnet publish $project `
        -c $Configuration `
        -r $Runtime `
        --self-contained true `
        -o $publishDir `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -p:Version=$Version `
        -p:AssemblyVersion="$Version.0" `
        -p:FileVersion="$Version.0" `
        -p:InformationalVersion=$Version `
        -p:IncludeSourceRevisionInInformationalVersion=false
}

$exe = Join-Path $publishDir 'EasyScreen.exe'
if (-not (Test-Path $exe)) { throw "Publish did not produce $exe" }
Write-Host "  $exe ($([math]::Round((Get-Item $exe).Length / 1MB, 1)) MB)"

# Zip: the exe plus the license.
$zip = Join-Path $artifacts "$baseName.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
$zipItems = @($exe)
$license = Join-Path $repoRoot 'LICENSE'
if (Test-Path $license) { $zipItems += $license }
Compress-Archive -Path $zipItems -DestinationPath $zip -CompressionLevel Optimal
Write-Checksum $zip

# Installer (Inno Setup 6), if available.
# (Strict mode: don't read .Source off a $null result.)
$isccCommand = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
$iscc = if ($isccCommand) { $isccCommand.Source } else { $null }
if (-not $iscc) {
    foreach ($candidate in @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")) {
        if ($candidate -and (Test-Path $candidate)) { $iscc = $candidate; break }
    }
}
if ($iscc) {
    Write-Host "Building installer with $iscc..."
    $setupName = "$baseName-setup"
    $setup = Join-Path $artifacts "$setupName.exe"
    if (Test-Path $setup) { Remove-Item -Force $setup }
    Invoke-Native 'Inno Setup' {
        & $iscc /Qp `
            "/DAppVersion=$Version" `
            "/DRuntime=$Runtime" `
            "/DSourceExe=$exe" `
            "/DOutputDir=$artifacts" `
            "/DOutputBaseFilename=$setupName" `
            (Join-Path $windowsRoot 'installer/EasyScreen.iss')
    }
    if (-not (Test-Path $setup)) { throw "Inno Setup did not produce $setup" }
    Write-Checksum $setup
} else {
    Write-Warning 'Inno Setup 6 (ISCC.exe) not found: skipping the installer. Install it with "choco install innosetup" or from https://jrsoftware.org.'
}

Write-Host "Done. Artifacts in $artifacts"
