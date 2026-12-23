# Builds the game into build/. Each expects the player's own ROM.
#   ./build_exes.ps1                 Windows, Linux and Android
#   ./build_exes.ps1 Windows, Linux  only these
# macOS and iOS need a Mac: see the README.
param([ValidateSet("Windows", "Linux", "Android")][string[]]$For = @("Windows", "Linux", "Android"))
$ErrorActionPreference = "Stop"

# Set GODOT to the console exe of Godot 4.6.2 .NET when it is somewhere else
$godot = if ($env:GODOT) { $env:GODOT } else { "$HOME\Desktop\Programs\Godot\Godot_v4.6.2-stable_mono_win64_console.exe" }
$files = @{ Windows = "build/Smb2Godot.exe"; Linux = "build/linux/SMB2-Linux.x86_64"; Android = "build/android/SMB2-Android.apk" }

# Godot only knows where Java is from its settings. This gives it settings of
# its own, so that those of the editor stay as they are.
function AndroidHome {
    $folder = "$PSScriptRoot\build\.android_home"
    $java = if ($env:JAVA_HOME) { $env:JAVA_HOME } else { "C:\Program Files\Java\jdk-17" }
    New-Item -ItemType Directory -Force "$folder\Godot" | Out-Null
    @('[gd_resource type="EditorSettings" format=3]', '', '[resource]',
      "export/android/java_sdk_path = `"$($java.Replace('\', '/'))`"",
      "export/android/android_sdk_path = `"$("$env:LOCALAPPDATA/Android/Sdk".Replace('\', '/'))`"") |
        Out-File "$folder\Godot\editor_settings-4.6.tres" -Encoding ascii
    if (-not (Test-Path "$folder\Godot\export_templates")) {
        New-Item -ItemType Junction -Path "$folder\Godot\export_templates" -Target "$env:APPDATA\Godot\export_templates" | Out-Null
    }
    return $folder
}

Push-Location $PSScriptRoot
try {
    dotnet build Smb2Godot.csproj -c Debug

    if ($For -contains "Android") {
        # Keep this key: Android only updates a game that was signed with the same one.
        $key = "$PSScriptRoot\signing\android.keystore"
        if (-not (Test-Path $key)) { throw "signing\android.keystore is missing. See the README." }
        $env:GODOT_ANDROID_KEYSTORE_RELEASE_PATH = $key
        $env:GODOT_ANDROID_KEYSTORE_RELEASE_USER = "smb2"
        $env:GODOT_ANDROID_KEYSTORE_RELEASE_PASSWORD = "android"

        # The export starts this helper when it isn't running, and would then wait for it forever.
        $adb = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
        if (Test-Path $adb) { (Start-Process $adb "start-server" -WindowStyle Hidden -PassThru).WaitForExit(20000) | Out-Null }
    }

    foreach ($system in $For) {
        $file = $files[$system]
        New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null
        if (Test-Path $file) { Remove-Item $file }
        Write-Host "Exporting $system..."
        $preset = if ($system -eq "Windows") { "Windows Desktop" } else { $system }
        $home_before = $env:APPDATA
        if ($system -eq "Android") { $env:APPDATA = AndroidHome }
        try { & $godot --headless --path . --export-release $preset $file } finally { $env:APPDATA = $home_before }
        if (-not (Test-Path $file)) { throw "$system was not built." }
    }

    Write-Host "Done:"
    $For | ForEach-Object { Get-Item $files[$_] } | Select-Object Name, Length
}
finally {
    Pop-Location
}
