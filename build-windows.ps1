$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$version = '14.0.1'
$project = Join-Path $PSScriptRoot 'GameTimeTracker\GameTimeTracker.csproj'
$launcherProject = Join-Path $PSScriptRoot 'GameTimeTracker.Launcher\GameTimeTracker.Launcher.csproj'
$publishDir = Join-Path $PSScriptRoot 'dist'
$launcherPublishDir = Join-Path $PSScriptRoot '.launcher-publish'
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
if (-not (Test-Path $launcherProject)) { throw "Lanceur introuvable : $launcherProject" }

if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
if (Test-Path $launcherPublishDir) { Remove-Item $launcherPublishDir -Recurse -Force }

Write-Host 'Compilation de GameTime Tracker...' -ForegroundColor Yellow
& $dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'La compilation de GameTime Tracker a échoué.' }

Write-Host 'Compilation du lanceur de mises à jour...' -ForegroundColor Yellow
& $dotnet publish $launcherProject -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $launcherPublishDir
if ($LASTEXITCODE -ne 0) { throw 'La compilation du lanceur a échoué.' }

Copy-Item (Join-Path $launcherPublishDir 'GameTimeTracker.Launcher.exe') -Destination $publishDir -Force
Set-Content -Path (Join-Path $publishDir 'version.txt') -Value $version -Encoding ASCII
Remove-Item $launcherPublishDir -Recurse -Force

Write-Host ''
Write-Host "Compilation terminée : GameTime Tracker V$version" -ForegroundColor Green
Write-Host "Application : $(Join-Path $publishDir 'GameTimeTracker.exe')" -ForegroundColor Green
Write-Host "Lanceur : $(Join-Path $publishDir 'GameTimeTracker.Launcher.exe')" -ForegroundColor Green
Write-Host 'Tu peux lancer GameTimeTracker.exe : le contrôle de mise à jour sera effectué avant l’ouverture de la fenêtre.' -ForegroundColor Green
