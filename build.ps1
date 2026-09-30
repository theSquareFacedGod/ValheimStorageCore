# Storage Core - build script
# Copies the reference DLLs from your Valheim install (read-only copy, the game is not modified),
# installs the .NET SDK if needed, compiles the mod and creates a Thunderstore/r2modman zip.
#
# Usage:  build.bat                 (or: powershell -ExecutionPolicy Bypass -File build.ps1)
#         build.bat -Decompile      also decompiles assembly_valheim.dll into .\decompiled (for development)
#         build.bat -ValheimPath "D:\Games\Valheim"

param(
    [string]$ValheimPath = "",
    [switch]$Decompile,
    [switch]$SkipCopy
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root
$log = Join-Path $root 'build.log'
"=== Storage Core build $(Get-Date -Format s) ===" | Set-Content $log

function Log([string]$msg) {
    Write-Host $msg
    Add-Content -Path $log -Value $msg
}

function Run([string]$exe, [string[]]$arguments) {
    Log "> $exe $($arguments -join ' ')"
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & $exe @arguments 2>&1 | ForEach-Object { $line = "$_"; Write-Host $line; Add-Content -Path $log -Value $line }
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    return $code
}

function Find-Valheim {
    $candidates = New-Object System.Collections.Generic.List[string]
    if ($ValheimPath) { $candidates.Add($ValheimPath) }
    try {
        $steam = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name SteamPath -ErrorAction Stop).SteamPath
        if ($steam) {
            $steam = $steam -replace '/', '\'
            $candidates.Add("$steam\steamapps\common\Valheim")
            $vdf = "$steam\steamapps\libraryfolders.vdf"
            if (Test-Path $vdf) {
                foreach ($m in (Select-String -Path $vdf -Pattern '"path"\s+"([^"]+)"' -AllMatches)) {
                    foreach ($g in $m.Matches) {
                        $p = $g.Groups[1].Value -replace '\\\\', '\'
                        $candidates.Add("$p\steamapps\common\Valheim")
                    }
                }
            }
        }
    } catch { }
    $candidates.Add('C:\Program Files (x86)\Steam\steamapps\common\Valheim')
    $candidates.Add('C:\Program Files\Steam\steamapps\common\Valheim')
    foreach ($c in $candidates) {
        if (Test-Path (Join-Path $c 'valheim_Data\Managed\assembly_valheim.dll')) { return $c }
    }
    throw "Valheim install not found. Run: build.bat -ValheimPath `"<path to Valheim folder>`""
}

function Find-BepInExCore {
    $patterns = @(
        "$env:APPDATA\r2modmanPlus-local\Valheim\profiles\*\BepInEx\core",
        "$env:APPDATA\Thunderstore Mod Manager\DataFolder\Valheim\profiles\*\BepInEx\core",
        "$env:APPDATA\r2modmanPlus-local\Valheim\cache\denikson-BepInExPack_Valheim\*\BepInExPack_Valheim\BepInEx\core"
    )
    $found = @()
    foreach ($p in $patterns) {
        $found += Get-ChildItem -Path $p -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path (Join-Path $_.FullName 'BepInEx.dll') }
    }
    if ($script:valheim) {
        $g = Join-Path $script:valheim 'BepInEx\core'
        if (Test-Path (Join-Path $g 'BepInEx.dll')) { $found += Get-Item $g }
    }
    if ($found.Count -eq 0) { throw "BepInEx not found. Install BepInExPack_Valheim with r2modman first." }
    # newest BepInEx.dll wins
    return ($found | Sort-Object { (Get-Item (Join-Path $_.FullName 'BepInEx.dll')).LastWriteTime } -Descending | Select-Object -First 1).FullName
}

# ---------------------------------------------------------------- 1. reference DLLs
$libs = Join-Path $root 'libs'
New-Item -ItemType Directory -Force -Path $libs | Out-Null
if (-not $SkipCopy) {
    $script:valheim = Find-Valheim
    Log "Valheim: $script:valheim"
    $managed = Join-Path $script:valheim 'valheim_Data\Managed'
    $files = Get-ChildItem $managed -Filter '*.dll' | Where-Object {
        $_.Name -like 'assembly_*.dll' -or $_.Name -like 'UnityEngine*.dll' -or
        $_.Name -eq 'Unity.TextMeshPro.dll' -or $_.Name -eq 'Unity.InputSystem.dll' -or
        $_.Name -in @('mscorlib.dll', 'netstandard.dll', 'System.dll', 'System.Core.dll')
    }
    foreach ($f in $files) { Copy-Item $f.FullName -Destination $libs -Force }
    Log "Copied $($files.Count) game DLLs"

    $bep = Find-BepInExCore
    Log "BepInEx: $bep"
    foreach ($n in @('BepInEx.dll', '0Harmony.dll')) { Copy-Item (Join-Path $bep $n) -Destination $libs -Force }

    # Record the game version for troubleshooting
    $ver = (Get-Item (Join-Path $managed 'assembly_valheim.dll')).VersionInfo.FileVersion
    Log "assembly_valheim.dll version: $ver, modified $((Get-Item (Join-Path $managed 'assembly_valheim.dll')).LastWriteTime)"
}

# ---------------------------------------------------------------- 2. .NET SDK
$env:Path = "$env:ProgramFiles\dotnet;$env:USERPROFILE\.dotnet\tools;$env:Path"
$sdks = ""
try { $sdks = (& dotnet --list-sdks 2>$null) -join "`n" } catch { }
if (-not $sdks) {
    Log "No .NET SDK found - installing .NET 8 SDK with winget (a UAC prompt may appear)..."
    $code = Run 'winget' @('install', '--id', 'Microsoft.DotNet.SDK.8', '-e', '--silent', '--accept-source-agreements', '--accept-package-agreements')
    $env:Path = "$env:ProgramFiles\dotnet;$env:Path"
    try { $sdks = (& dotnet --list-sdks 2>$null) -join "`n" } catch { }
    if (-not $sdks) { throw "The .NET SDK install failed (winget exit code $code). Install it from https://dotnet.microsoft.com/download/dotnet/8.0 and run again." }
}
Log "SDKs:`n$sdks"

# ---------------------------------------------------------------- 3. optional decompile (development only)
if ($Decompile) {
    $code = Run 'dotnet' @('tool', 'update', '--global', 'ilspycmd', '--version', '9.1.0.7988')
    $out = Join-Path $root 'decompiled'
    Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    foreach ($dll in @('assembly_valheim.dll', 'assembly_utils.dll', 'assembly_guiutils.dll')) {
        $name = [IO.Path]::GetFileNameWithoutExtension($dll)
        $code = Run 'ilspycmd' @('-p', '-o', (Join-Path $out $name), (Join-Path $libs $dll))
        Log "Decompile $dll exit code $code"
    }
}

# ---------------------------------------------------------------- 4. build
$code = Run 'dotnet' @('build', 'StorageCore.csproj', '-c', 'Release', '-nologo', '-clp:NoSummary')
if ($code -ne 0) { Log "BUILD FAILED (exit code $code)"; exit 1 }

# ---------------------------------------------------------------- 5. package
$manifest = Get-Content (Join-Path $root 'package\manifest.json') -Raw | ConvertFrom-Json
$version = $manifest.version_number
$stage = Join-Path $root 'dist\stage'
Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'plugins') | Out-Null
Copy-Item (Join-Path $root 'package\manifest.json'), (Join-Path $root 'package\icon.png'), (Join-Path $root 'package\README.md'), (Join-Path $root 'package\CHANGELOG.md') -Destination $stage
if (Test-Path (Join-Path $root 'LICENSE.md')) { Copy-Item (Join-Path $root 'LICENSE.md') -Destination $stage }
Copy-Item (Join-Path $root 'bin\StorageCore.dll') -Destination (Join-Path $stage 'plugins')
$zip = Join-Path $root "dist\StorageCore-$version.zip"
Remove-Item $zip -Force -ErrorAction SilentlyContinue
# Build the zip by hand: Compress-Archive in Windows PowerShell writes backslash paths, which Thunderstore rejects.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$fs = [System.IO.File]::Open($zip, [System.IO.FileMode]::Create)
$archive = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create)
foreach ($f in (Get-ChildItem -Path $stage -Recurse -File)) {
    $entryName = $f.FullName.Substring($stage.Length + 1) -replace '\\', '/'
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entryName) | Out-Null
}
$archive.Dispose()
$fs.Dispose()
Log "BUILD OK -> $zip"
