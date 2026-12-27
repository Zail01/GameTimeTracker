$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$project = Join-Path $PSScriptRoot 'GameTimeTracker\GameTimeTracker.csproj'
$publishDir = Join-Path $PSScriptRoot 'dist'
$sdkDir = Join-Path $env:LOCALAPPDATA 'GameTimeTracker\dotnet-sdk'
$dotnet = Join-Path $sdkDir 'dotnet.exe'

Write-Host ''
Write-Host '=========================================' -ForegroundColor Cyan
Write-Host '       GameTime Tracker - Build' -ForegroundColor Cyan
Write-Host '=========================================' -ForegroundColor Cyan

if (-not (Test-Path $dotnet)) {
    Write-Host 'Installation locale du SDK .NET 10...' -ForegroundColor Yellow
    New-Item -ItemType Directory -Force -Path $sdkDir | Out-Null
    $installer = Join-Path $env:TEMP 'dotnet-install-gtt.ps1'
    Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $installer -Channel 10.0 -InstallDir $sdkDir
    if ($LASTEXITCODE -ne 0) { throw 'Échec de l’installation du SDK .NET.' }
}

if (-not (Test-Path $project)) { throw "Projet introuvable : $project" }

Write-Host 'Compilation et publication autonome pour Windows 64 bits...' -ForegroundColor Yellow
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
& $dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'La compilation a échoué. Copie le message d’erreur et transmets-le-moi.' }

Write-Host ''
Write-Host 'Compilation terminée !' -ForegroundColor Green
Write-Host "Application : $(Join-Path $publishDir 'GameTimeTracker.exe')" -ForegroundColor Green
Write-Host 'Tu peux maintenant lancer GameTimeTracker.exe.' -ForegroundColor Green
