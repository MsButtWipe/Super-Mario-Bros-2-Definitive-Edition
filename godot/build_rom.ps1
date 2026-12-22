# Assembles the SMB2 ROM from the disassembly source next to this project.
$ErrorActionPreference = "Stop"

$source = Join-Path $PSScriptRoot "..\smb2-xkeeper"

if (-not (Test-Path $source)) {
    Write-Error "Disassembly source not found at $source"
    exit 1
}

Push-Location $source
try {
    .\build.bat
}
finally {
    Pop-Location
}
