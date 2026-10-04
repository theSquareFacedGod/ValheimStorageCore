# Sets up the free "Valheim Dedicated Server" (Steam -> Library -> Tools) as a local test server for Storage Core:
#   - copies BepInEx (from your r2modman profile) and the freshly built Storage Core (bin\StorageCore.dll) into the
#     server folder - only these two, none of your other mods
#   - turns on AllowMpTestOnServer and LogEveryTransfer in the SERVER's StorageCore.cfg
#   - writes start-test-server.bat (project folder): a private test world "storagecoretest" with a password, not
#     listed publicly, saved in test-server\save (your real worlds are not touched)
#   - Valheim Plus too, if your profile has it (your game refuses servers without it), with your valheim_plus.cfg
#   - -AllMods: ALL mods and settings of the profile (if another mod also refuses servers without it); your own
#     Storage Core copy from the profile is skipped, the server always gets the fresh build
# Run it again after every build-quick.bat to update the server's copy of the mod.
param(
    [string]$Profile = "$env:APPDATA\r2modmanPlus-local\Valheim\profiles\Mod2",
    [string]$ServerDir = "",
    [switch]$AllMods
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

function Fail($msg) { Write-Host ""; Write-Host "ERROR: $msg" -ForegroundColor Red; exit 1 }

# --- find the dedicated server (all Steam libraries)
function Find-Server {
    $steam = $null
    try { $steam = (Get-ItemProperty -Path "HKCU:\Software\Valve\Steam" -Name SteamPath -ErrorAction Stop).SteamPath } catch { }
    if (-not $steam) { $steam = "C:\Program Files (x86)\Steam" }
    $libs = @($steam)
    $vdf = Join-Path $steam "steamapps\libraryfolders.vdf"
    if (Test-Path $vdf) {
        foreach ($m in (Select-String -Path $vdf -Pattern '"path"\s+"([^"]+)"')) { $libs += ($m.Matches[0].Groups[1].Value -replace '\\\\', '\') }
    }
    foreach ($lib in ($libs | Select-Object -Unique)) {
        $dir = Join-Path $lib "steamapps\common\Valheim dedicated server"
        if (Test-Path (Join-Path $dir "valheim_server.exe")) { return $dir }
    }
    return $null
}

if (-not $ServerDir) { $ServerDir = Find-Server }
if (-not $ServerDir -or -not (Test-Path (Join-Path $ServerDir "valheim_server.exe"))) {
    Fail "Valheim Dedicated Server not found. Install it: Steam -> Library -> (filter: Tools) -> 'Valheim Dedicated Server'. Or run: setup-test-server.ps1 -ServerDir 'C:\path\to\Valheim dedicated server'"
}
$dll = Join-Path $root "bin\StorageCore.dll"
if (-not (Test-Path $dll)) { Fail "bin\StorageCore.dll not found - run build-quick.bat first." }
$core = Join-Path $Profile "BepInEx\core"
if (-not (Test-Path (Join-Path $core "BepInEx.Preloader.dll"))) { Fail "BepInEx not found in the r2modman profile '$Profile'. Use -Profile 'path to your profile'." }

Write-Host "Server:  $ServerDir"
Write-Host "Profile: $Profile"

# --- BepInEx core + doorstop (the loader that starts BepInEx with the server)
New-Item -ItemType Directory -Force (Join-Path $ServerDir "BepInEx\core") | Out-Null
Copy-Item (Join-Path $core "*") (Join-Path $ServerDir "BepInEx\core") -Recurse -Force
$clientDir = $null
$steamCommon = Split-Path -Parent $ServerDir
if (Test-Path (Join-Path $steamCommon "Valheim\valheim.exe")) { $clientDir = Join-Path $steamCommon "Valheim" }
foreach ($file in @("winhttp.dll", "doorstop_config.ini", ".doorstop_version")) {
    $src = Join-Path $Profile $file
    if (-not (Test-Path $src) -and $clientDir) { $src = Join-Path $clientDir $file }
    if (Test-Path $src) { Copy-Item $src (Join-Path $ServerDir $file) -Force }
    elseif ($file -ne ".doorstop_version") { Fail "$file not found in the profile or the Valheim folder (it comes with BepInExPack_Valheim)." }
}

$profilePlugins = Join-Path $Profile "BepInEx\plugins"
$serverPlugins = Join-Path $ServerDir "BepInEx\plugins"
$cfgDir = Join-Path $ServerDir "BepInEx\config"
New-Item -ItemType Directory -Force $serverPlugins, $cfgDir | Out-Null

# Copies one mod (its folder in the profile's plugins, or the single dll if it lies directly in plugins)
function Copy-Mod($dllFile) {
    $dir = $dllFile.Directory.FullName
    if ($dir.TrimEnd('\') -eq (Resolve-Path $profilePlugins).Path.TrimEnd('\')) { Copy-Item $dllFile.FullName $serverPlugins -Force }
    else {
        $dest = Join-Path $serverPlugins $dllFile.Directory.Name
        New-Item -ItemType Directory -Force $dest | Out-Null
        Copy-Item (Join-Path $dir "*") $dest -Recurse -Force
    }
}

if ($AllMods) {
    # every mod folder of the profile except Storage Core (the server gets the fresh build below), and all settings
    foreach ($item in (Get-ChildItem $profilePlugins)) {
        if ($item.PSIsContainer -and (Get-ChildItem $item.FullName -Recurse -Filter "StorageCore.dll" -ErrorAction SilentlyContinue)) { continue }
        if ($item.Name -eq "StorageCore.dll") { continue }
        Copy-Item $item.FullName $serverPlugins -Recurse -Force
    }
    Copy-Item (Join-Path $Profile "BepInEx\config\*") $cfgDir -Recurse -Force
    Write-Host "All mods and settings of the profile copied (except your old Storage Core)."
}
else {
    # --- Valheim Plus: a game with it refuses servers without it, so the test server gets the same copy and settings
    $vplus = Get-ChildItem $profilePlugins -Recurse -Filter "ValheimPlus.dll" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($vplus) {
        Copy-Mod $vplus
        $vcfg = Join-Path $Profile "BepInEx\config\valheim_plus.cfg"
        if (Test-Path $vcfg) { Copy-Item $vcfg (Join-Path $cfgDir "valheim_plus.cfg") -Force }
        Write-Host "Valheim Plus copied too, with your valheim_plus.cfg (your game refuses servers without it)."
    }
}

# --- Storage Core (always the fresh build)
$plugins = Join-Path $serverPlugins "StorageCore"
New-Item -ItemType Directory -Force $plugins | Out-Null
Copy-Item $dll (Join-Path $plugins "StorageCore.dll") -Force

# --- server config: test mode + transfer log on (BepInEx adds the other settings with their defaults)
$cfg = Join-Path $cfgDir "StorageCore.cfg"
$text = if (Test-Path $cfg) { Get-Content $cfg -Raw } else { "" }
foreach ($key in @("AllowMpTestOnServer", "LogEveryTransfer")) {
    if ($text -match "(?m)^$key\s*=") { $text = $text -replace "(?m)^$key\s*=[^\r\n]*", "$key = true" }
    else { $text += "`r`n[7 - Debug]`r`n`r`n$key = true`r`n" }
}
Set-Content -Path $cfg -Value $text -Encoding UTF8

# --- start file (password made up here, only for this local test server)
$save = Join-Path $root "test-server\save"
New-Item -ItemType Directory -Force $save | Out-Null
$startBat = Join-Path $root "start-test-server.bat"
$password = $null
if (Test-Path $startBat) { # keep the password of an earlier setup (Valheim remembers it)
    $m = Select-String -Path $startBat -Pattern '-password "(sc\d+)"' | Select-Object -First 1
    if ($m) { $password = $m.Matches[0].Groups[1].Value }
}
if (-not $password) { $password = "sc" + (Get-Random -Minimum 100000 -Maximum 999999) }
$bat = @"
@echo off
rem Local Valheim dedicated server for Storage Core tests (made by tools\setup-test-server.bat).
rem Join in Valheim: Start game - Join game - Join IP - 127.0.0.1:2456 - password $password
cd /d "$ServerDir"
set SteamAppId=892970
echo Storage Core test server. Join with IP 127.0.0.1:2456, password $password
echo Close this window (or press Ctrl+C) to stop the server.
valheim_server.exe -nographics -batchmode -name "StorageCore test" -port 2456 -world "storagecoretest" -password "$password" -public 0 -savedir "$save"
"@
Set-Content -Path $startBat -Value $bat -Encoding ASCII

Write-Host ""
Write-Host "Done." -ForegroundColor Green
Write-Host "1. Double-click start-test-server.bat (project folder). Wait until the window says 'Game server connected' (about a minute)."
Write-Host "2. Start Valheim with r2modman: Start game - Join game - Join IP - 127.0.0.1:2456 - password $password"
Write-Host "3. In the console (F5): storagecore_mptest run"
Write-Host "Run this setup again after every build-quick.bat, so the server gets the new Storage Core too."
