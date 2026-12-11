# Watch Dogs 1 x DualSense Adaptation Suite — Clean Release Packager
# Usage: powershell -ExecutionPolicy Bypass -File build-dist.ps1 [-Version 1.0.1]

param(
    [string]$Version = '1.0.2'
)

$ErrorActionPreference = 'Stop'
$root = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
$version = $Version.TrimStart('v', 'V')
$stage = Join-Path $root 'dist\WatchDogs_DS5'
$coreDir = Join-Path $stage 'core'
$gfDir = Join-Path $stage 'game_files'

Write-Host "[1/4] Cleaning staging directory..." -ForegroundColor Cyan
$distRoot = Join-Path $root 'dist'
if (Test-Path $distRoot) { Remove-Item $distRoot -Recurse -Force }
New-Item -ItemType Directory -Path $coreDir -Force | Out-Null
New-Item -ItemType Directory -Path $gfDir -Force | Out-Null

Write-Host "[2/4] Publishing WatchDogs_DS5.exe (WPF Hub, single-file)..." -ForegroundColor Cyan
dotnet publish (Join-Path $root 'ui\WatchDogs_DS5.csproj') -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
    -o $stage | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to publish WatchDogs_DS5.csproj" }

Write-Host "[3/4] Publishing core\DS5Engine.exe (Core Engine, single-file)..." -ForegroundColor Cyan
dotnet publish (Join-Path $root 'src\DS5WatchDogs.csproj') -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
    -o $coreDir | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to publish DS5WatchDogs.csproj" }

Write-Host "[4/4] Staging config, bilingual READMEs, and game_files (own files only)..." -ForegroundColor Cyan
$cfgText = Get-Content (Join-Path $root 'app\config.ini') -Raw
$cfgText = [regex]::Replace($cfgText, '(?m)^GameDir=.*$', 'GameDir=')
[System.IO.File]::WriteAllText((Join-Path $stage 'config.ini'), $cfgText, (New-Object System.Text.UTF8Encoding($false)))
Copy-Item (Join-Path $root 'app\README_ZH.txt') (Join-Path $stage 'README_ZH.txt') -Force
Copy-Item (Join-Path $root 'app\README_EN.txt') (Join-Path $stage 'README_EN.txt') -Force

$bridgeDst = Join-Path $gfDir 'ds5_bridge\workspace\domino\user\windycity\mods\ds5_bridge'
New-Item -ItemType Directory -Path $bridgeDst -Force | Out-Null
Copy-Item (Join-Path $root 'game\mod\modconfig.json') (Join-Path $gfDir 'ds5_bridge\modconfig.json') -Force
Copy-Item (Join-Path $root 'game\mod\workspace\domino\user\windycity\mods\ds5_bridge\*.lua') $bridgeDst -Force
Copy-Item (Join-Path $root 'asi\zDS5AudioRouter.asi') (Join-Path $gfDir 'zDS5AudioRouter.asi') -Force

# Optional bundled ViGEmBus official installer (offline one-click install)
$vigemSrc = Join-Path $root 'app\redist\ViGEmBus_Setup.exe'
if (Test-Path $vigemSrc) {
    $redistDst = Join-Path $stage 'redist'
    New-Item -ItemType Directory -Path $redistDst -Force | Out-Null
    Copy-Item $vigemSrc (Join-Path $redistDst 'ViGEmBus_Setup.exe') -Force
}

# Keep local app\ synced with staged binaries
New-Item -ItemType Directory -Path (Join-Path $root 'app\core') -Force | Out-Null
Copy-Item (Join-Path $stage 'WatchDogs_DS5.exe') (Join-Path $root 'app\WatchDogs_DS5.exe') -Force
Copy-Item (Join-Path $coreDir 'DS5Engine.exe') (Join-Path $root 'app\core\DS5Engine.exe') -Force

$zip = Join-Path $root "DS5WatchDogs-v$version-win64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $stage -DestinationPath $zip -Force

Write-Host ""
Write-Host "=== Release Contents ===" -ForegroundColor Green
Get-ChildItem $stage -Recurse -File |
    Select-Object @{n='RelativePath';e={$_.FullName.Substring($stage.Length + 1)}},
                  @{n='KB';e={[math]::Round($_.Length/1KB,1)}} |
    Format-Table -AutoSize

$z = Get-Item $zip
Write-Host ("ZIP READY: " + $z.Name + " (" + [math]::Round($z.Length/1MB,2) + " MB)") -ForegroundColor Green
