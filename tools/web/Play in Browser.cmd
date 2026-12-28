@echo off
title Super Mario Bros. 2 Definitive Edition
set "SELF=%~f0"
powershell -NoProfile -Command "& ([scriptblock]::Create(((Get-Content -Raw -LiteralPath $env:SELF) -split ('#P'+'S#'),2)[1]))"
if errorlevel 1 pause
exit /b
#PS#
# Browsers don't let a page opened from a file load the game, so this hands it to the browser from this computer.
# Only this computer can reach it. The address must stay the same, because browsers keep saves for each address.
$port = if ($env:SMB2_PORT) { $env:SMB2_PORT } else { 25582 }
$address = "http://localhost:$port/"
$folder = Split-Path -Parent $env:SELF
$types = @{ '.html' = 'text/html'; '.js' = 'text/javascript'; '.wasm' = 'application/wasm'; '.png' = 'image/png'; '.dat' = 'application/octet-stream'; '.pck' = 'application/octet-stream' }
$server = New-Object System.Net.HttpListener
$server.Prefixes.Add($address)
try { $server.Start() } catch {
	try { $page = (Invoke-WebRequest -UseBasicParsing -TimeoutSec 5 $address).Content } catch { $page = '' }
	if ($page -match 'Super Mario Bros. 2') { if (-not $env:NO_BROWSER) { Start-Process $address }; exit 0 }
	Write-Host "The game could not start, because something else uses $address"; exit 1
}
Write-Host "The game is at $address"
Write-Host 'Keep this window open while you play. Close it when you are done.'
# Firefox gives a page from this computer no way to reach other devices. Pages on the internet are fine.
Write-Host 'To play with others online, open that address in Chrome or Edge. Firefox blocks it here.'
if (-not $env:NO_BROWSER) { Start-Process $address }
while ($true) {
	$request = $server.GetContext(); $answer = $request.Response
	try {
		$name = $request.Request.Url.LocalPath.TrimStart('/'); if (-not $name) { $name = 'index.html' }
		$file = Join-Path $folder $name; $type = $types[[IO.Path]::GetExtension($name)]
		if ($type -and $name -cmatch '^(_framework/)?[\w.-]+$' -and (Test-Path -LiteralPath $file -PathType Leaf)) {
			$answer.ContentType = $type; $answer.Headers.Add('Cache-Control', 'no-cache')
			$data = [IO.File]::OpenRead($file)
			try { $answer.ContentLength64 = $data.Length; if ($request.Request.HttpMethod -ne 'HEAD') { $data.CopyTo($answer.OutputStream, 1MB) } } finally { $data.Close() }
		} else { $answer.StatusCode = 404 }
	} catch {} finally { try { $answer.Close() } catch {} }
}
