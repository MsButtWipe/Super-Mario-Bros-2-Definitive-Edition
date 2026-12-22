# Builds the Windows executable:
#   build/Smb2Godot.exe          - expects a ROM next to it (or in user://)
$ErrorActionPreference = "Stop"

# Set GODOT to the console exe of Godot 4.6.2 .NET when it is somewhere else
$godot = if ($env:GODOT) { $env:GODOT } else { "$HOME\Desktop\Programs\Godot\Godot_v4.6.2-stable_mono_win64_console.exe" }
$root = $PSScriptRoot

Push-Location $root
try {
    dotnet build Smb2Godot.csproj -c Debug

    New-Item -ItemType Directory -Force build | Out-Null

    Write-Host "Exporting..."
    & $godot --headless --path . --export-release "Windows Desktop" build/Smb2Godot.exe

    Write-Host "Done:"
    Get-ChildItem build | Select-Object Name, Length
}
finally {
    Pop-Location
}
