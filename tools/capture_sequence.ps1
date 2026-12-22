Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WinCap {
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
}
"@

function Send-Key([IntPtr]$hwnd, [int]$vk) {
    [WinCap]::PostMessage($hwnd, 0x0100, [IntPtr]$vk, [IntPtr]0) | Out-Null
    Start-Sleep -Milliseconds 80
    [WinCap]::PostMessage($hwnd, 0x0101, [IntPtr]$vk, [IntPtr]0) | Out-Null
}

function Capture-Window([IntPtr]$hwnd, [string]$path) {
    $rect = New-Object WinCap+RECT
    [WinCap]::GetWindowRect($hwnd, [ref]$rect) | Out-Null
    $w = $rect.Right - $rect.Left
    $h = $rect.Bottom - $rect.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    [WinCap]::PrintWindow($hwnd, $hdc, 2) | Out-Null
    $g.ReleaseHdc($hdc)
    $g.Dispose()
    $bmp.Save($path)
    $bmp.Dispose()
    Write-Host "captured $path (${w}x${h})"
}

$exe = (Resolve-Path "$PSScriptRoot\..\godot\build\Smb2Godot.exe").Path
$p = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
Start-Sleep -Seconds 5

$hwnd = [IntPtr](Get-Process -Id $p.Id).MainWindowHandle
[WinCap]::SetForegroundWindow($hwnd) | Out-Null

Capture-Window $hwnd "$PSScriptRoot\seq_1_title.png"

# Open the Godot menu, then choose Play Game.
Send-Key $hwnd 0x0D
Start-Sleep -Milliseconds 700
Send-Key $hwnd 0x5A
Start-Sleep -Seconds 3

Capture-Window $hwnd "$PSScriptRoot\seq_2_charselect.png"

# Confirm the character.
Send-Key $hwnd 0x5A
Start-Sleep -Seconds 8

Capture-Window $hwnd "$PSScriptRoot\seq_3_gameplay.png"

Stop-Process -Id $p.Id -Force
