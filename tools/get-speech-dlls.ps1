<#
.SYNOPSIS
    Downloads the 64-bit speech bridge DLLs used by MKFusion Accessibility.

.DESCRIPTION
    Fetches:
      * UniversalSpeech.dll        (MIT)  - speaks through NVDA, JAWS, SAPI and more
      * nvdaControllerClient64.dll (LGPL) - direct, low-latency NVDA output

    The DLLs are placed next to the built MKFusionAccessibility.exe so the app can
    find them at runtime. None of these binaries are stored in this repository;
    this script downloads them from their official sources.

.PARAMETER Destination
    Optional. Folder to copy the DLLs into. Defaults to the Release build output.
#>
[CmdletBinding()]
param(
    [string]$Destination = ""
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$repoRoot = Split-Path -Parent $PSScriptRoot
$project  = Join-Path $repoRoot "src\MKFusionAccessibility\MKFusionAccessibility.csproj"

function Get-BuildOutput {
    $base = Join-Path $repoRoot "src\MKFusionAccessibility\bin\Release"
    if (Test-Path $base) {
        $dir = Get-ChildItem $base -Directory |
            Where-Object { $_.Name -like "net8.0-windows*" } |
            Sort-Object Name -Descending | Select-Object -First 1
        if ($dir) { return $dir.FullName }
    }
    return $null
}

if (-not $Destination) {
    $out = Get-BuildOutput
    if (-not $out) {
        Write-Host "Building Release first..."
        dotnet build $project -c Release | Out-Host
        $out = Get-BuildOutput
    }
    if (-not $out) { throw "Could not locate build output. Build the project first." }
    $Destination = $out
}

New-Item -ItemType Directory -Force -Path $Destination | Out-Null

function Get-PEMachine([string]$path) {
    $fs = [System.IO.File]::OpenRead($path)
    try {
        $br = New-Object System.IO.BinaryReader($fs)
        $fs.Seek(0x3C, [System.IO.SeekOrigin]::Begin) | Out-Null
        $peOffset = $br.ReadInt32()
        $fs.Seek($peOffset, [System.IO.SeekOrigin]::Begin) | Out-Null
        if ($br.ReadUInt32() -ne 0x00004550) { return 0 } # "PE\0\0"
        return $br.ReadUInt16()
    }
    finally { $fs.Close() }
}

function Find-X64Dll([string]$dir, [string]$pattern) {
    $dlls = Get-ChildItem -Path $dir -Recurse -Filter $pattern -File -ErrorAction SilentlyContinue
    foreach ($d in $dlls) {
        if ((Get-PEMachine $d.FullName) -eq 0x8664) { return $d.FullName } # AMD64
    }
    return $null
}

$tmp = Join-Path $env:TEMP ("mkf-speech-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$ok = 0

try {
    # --- UniversalSpeech (NVDA / JAWS / SAPI, MIT) ---
    try {
        Write-Host "Downloading UniversalSpeech..."
        $usZip = Join-Path $tmp "UniversalSpeech.zip"
        Invoke-WebRequest -Uri "http://vrac.quentinc.net/UniversalSpeech.zip" -OutFile $usZip -UseBasicParsing
        $usDir = Join-Path $tmp "us"
        Expand-Archive -Path $usZip -DestinationPath $usDir -Force
        $us = Find-X64Dll $usDir "UniversalSpeech*.dll"
        if ($us) {
            Copy-Item $us (Join-Path $Destination "UniversalSpeech.dll") -Force
            Write-Host "  UniversalSpeech.dll -> OK"
            $ok++
        } else {
            Write-Warning "  UniversalSpeech 64-bit DLL not found in archive."
        }
    } catch {
        Write-Warning ("  UniversalSpeech download failed: " + $_.Exception.Message)
    }

    # --- NVDA controller client (LGPL) ---
    try {
        Write-Host "Downloading NVDA controller client..."
        $listing = (Invoke-WebRequest -Uri "https://download.nvaccess.org/releases/stable/" -UseBasicParsing).Content
        $m = [regex]::Match($listing, 'href="([^"]*controllerClient\.zip)"')
        if ($m.Success) {
            $url = [Uri]::new([Uri]"https://download.nvaccess.org/releases/stable/", $m.Groups[1].Value).AbsoluteUri
            $nvdaZip = Join-Path $tmp "nvdaCC.zip"
            Invoke-WebRequest -Uri $url -OutFile $nvdaZip -UseBasicParsing
            $nvdaDir = Join-Path $tmp "nv"
            Expand-Archive -Path $nvdaZip -DestinationPath $nvdaDir -Force
            $dll = Find-X64Dll $nvdaDir "nvdaControllerClient*.dll"
            if ($dll) {
                Copy-Item $dll (Join-Path $Destination "nvdaControllerClient64.dll") -Force
                Write-Host "  nvdaControllerClient64.dll -> OK ($url)"
                $ok++
            } else {
                Write-Warning "  NVDA controller client 64-bit DLL not found."
            }
        } else {
            Write-Warning "  Could not find controllerClient.zip in the NVDA stable listing."
        }
    } catch {
        Write-Warning ("  NVDA controller client download failed: " + $_.Exception.Message)
    }
}
finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}

Write-Host ""
if ($ok -gt 0) {
    Write-Host "Done. Speech DLLs are in: $Destination"
} else {
    Write-Warning "No DLLs were downloaded. You can still use the built-in Windows SAPI fallback."
}
