# Builds the release exe and puts everything a user needs, apart from the shared Windows App
# Runtime, in publish\. Blood links the C runtime dynamically and clean Windows has no
# VCRUNTIME140.dll, so Microsoft's redistributable copy goes beside the exe.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'publish'
New-Item -ItemType Directory -Force $out | Out-Null
$blood = (Get-Command blood -ErrorAction SilentlyContinue)?.Source ?? "$env:LOCALAPPDATA\Programs\Blood\bin\blood.exe"
Push-Location $root
try {
    & $blood build credexp.main --release -o publish\CredentialExplorer.exe
    if ($LASTEXITCODE -ne 0) { throw 'blood build failed.' }
} finally { Pop-Location }
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -property installationPath
$dll = Get-ChildItem "$vs\VC\Redist\MSVC\*\x64\Microsoft.VC*.CRT\vcruntime140.dll" | Sort-Object FullName | Select-Object -Last 1
if (-not $dll) { throw 'vcruntime140.dll not found. Install the C++ build tools for Visual Studio.' }
Copy-Item $dll.FullName $out
Get-ChildItem $out -File | Where-Object Extension -in '.exe', '.dll' | Select-Object Name, Length
