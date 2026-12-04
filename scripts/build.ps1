<#
.SYNOPSIS
Builds Cobble and, when Inno Setup is installed, its installer.

.DESCRIPTION
Publishes the WinUI app, downloads the official Python embeddable runtime, lays the
standard-library-only brain beside it, and compiles dist/Cobble-Setup-<version>.exe.
The resulting install needs neither Python nor the .NET runtime on the target PC.

.PARAMETER SkipInstaller
Build dist/app only; do not require Inno Setup.

.PARAMETER PythonVersion
Python embeddable version to bundle. Defaults to 3.11.9.
#>
[CmdletBinding()]
param(
    [switch]$SkipInstaller,
    [string]$PythonVersion = "3.11.9"
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src/Cobble/Cobble.csproj"
$brainSource = Join-Path $root "brain"
$buildCache = Join-Path $root ".build"
$dist = Join-Path $root "dist"
$appDir = Join-Path $dist "app"
$runtimeDir = Join-Path $appDir "runtime"
$version = if ($env:COBBLE_VERSION) { $env:COBBLE_VERSION } else { "0.1.0" }

function Write-Step([string]$message) {
    Write-Host ""
    Write-Host "==> $message" -ForegroundColor Cyan
}

if (-not (Test-Path $project)) {
    throw "Cobble.csproj was not found at $project."
}
if (Get-Process Cobble -ErrorAction SilentlyContinue) {
    throw "Cobble is running. Close it before building so the output is not locked."
}

New-Item -ItemType Directory -Force -Path $buildCache, $dist | Out-Null
if (Test-Path $appDir) {
    Remove-Item -Recurse -Force $appDir
}
New-Item -ItemType Directory -Force -Path $appDir | Out-Null

Write-Step "Publishing the Windows app"
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$publishArgs = @(
    "publish", $project,
    "-c", "Release",
    "-p:Platform=x64",
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:PublishSingleFile=false",
    "-p:PublishReadyToRun=false",
    "-p:DebugType=None",
    "-p:PublishDir=$appDir/"
)
& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

Write-Step "Downloading Python $PythonVersion (embeddable)"
$zipName = "python-$PythonVersion-embed-amd64.zip"
$zipPath = Join-Path $buildCache $zipName
if (-not (Test-Path $zipPath)) {
    $url = "https://www.python.org/ftp/python/$PythonVersion/$zipName"
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $zipPath
}
New-Item -ItemType Directory -Force -Path $runtimeDir | Out-Null
Expand-Archive -Path $zipPath -DestinationPath $runtimeDir -Force

# The embeddable runtime's _pth file controls sys.path. Adding ../brain makes the
# package importable no matter which directory the app is launched from.
$pth = Get-ChildItem $runtimeDir -Filter "python*._pth" | Select-Object -First 1 -ExpandProperty FullName
if (-not $pth) {
    throw "The Python embeddable archive did not contain a _pth file."
}
$pthLines = @(Get-Content $pth)
if ($pthLines -notcontains "../brain") {
    Add-Content -Path $pth -Value "../brain"
}

Write-Step "Adding the AI brain and licenses"
$brainTarget = Join-Path $appDir "brain"
New-Item -ItemType Directory -Force -Path $brainTarget | Out-Null
Get-ChildItem -Path $brainSource -Directory | Where-Object { $_.Name -ne "tests" } | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination $brainTarget -Recurse -Force
}
Copy-Item -Path (Join-Path $brainSource "main.py") -Destination $brainTarget -Force
Get-ChildItem -Path $brainTarget -Recurse -Directory -Filter "__pycache__" -ErrorAction SilentlyContinue |
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
Get-ChildItem -Path $brainTarget -Recurse -File -Include "*.pyc" -ErrorAction SilentlyContinue |
    Remove-Item -Force -ErrorAction SilentlyContinue

foreach ($license in @("LICENSE", "LICENSE-Atticus", "LICENSE-Plip")) {
    $source = Join-Path $root $license
    if (Test-Path $source) {
        Copy-Item $source $appDir -Force
    }
}
$readme = Join-Path $root "README.md"
if (Test-Path $readme) {
    Copy-Item $readme $appDir -Force
}

Write-Step "Checking the bundled brain"
$bundledPython = Join-Path $runtimeDir "python.exe"
$bundledScript = Join-Path $brainTarget "main.py"
if (-not (Test-Path $bundledPython) -or -not (Test-Path $bundledScript)) {
    throw "The bundled Python runtime or brain is missing."
}
$probe = '{"type":"ping"}' | & $bundledPython $bundledScript 2>&1 | Select-Object -First 2
if (-not ($probe -match '"type": "ready"')) {
    throw "The bundled Python could not start the brain. Probe output: $probe"
}

if ($SkipInstaller) {
    Write-Step "Done (installer skipped)"
    Write-Host "App folder: $appDir"
    exit 0
}

Write-Step "Looking for Inno Setup"
$programFilesX86 = [Environment]::GetEnvironmentVariable("ProgramFiles(x86)")
$isccCandidates = @(
    (Join-Path $programFilesX86 "Inno Setup 6/ISCC.exe"),
    (Join-Path $env:ProgramFiles "Inno Setup 6/ISCC.exe"),
    (Join-Path $env:LOCALAPPDATA "Programs/Inno Setup 6/ISCC.exe")
) | Where-Object { $_ -and (Test-Path $_) }
$iscc = $isccCandidates | Select-Object -First 1
if (-not $iscc) {
    Write-Warning "Inno Setup 6 was not found, so Cobble-Setup was not built."
    Write-Host "Install Inno Setup 6 from https://jrsoftware.org/isdl.php and run this script again."
    Write-Host "App folder: $appDir"
    exit 0
}

$iss = Join-Path $root "installer/Cobble.iss"
& $iscc "/DAppVersion=$version" "/DSourceDir=$appDir" $iss
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup failed with exit code $LASTEXITCODE."
}

Write-Step "Done"
Write-Host "App folder: $appDir"
Get-ChildItem $dist -Filter "Cobble-Setup-*.exe" | ForEach-Object { Write-Host "Installer:  $($_.FullName)" }
