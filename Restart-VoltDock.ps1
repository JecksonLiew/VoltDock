$root = $PSScriptRoot
$distDir = Join-Path $root "dist"
$binDir = Join-Path $root "bin\Release\net9.0-windows"
$exePath = Join-Path $binDir "VoltDock.exe"

Write-Host "正在关闭旧版 VoltDock..." -ForegroundColor Cyan
Get-Process -Name "VoltDock" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

if (Test-Path $distDir) {
    New-Item -ItemType Directory -Force -Path $binDir | Out-Null
    Copy-Item -Path (Join-Path $distDir "*") -Destination $binDir -Recurse -Force
    Write-Host "已更新到最新版本。" -ForegroundColor Green
}

Start-Process $exePath
Write-Host "VoltDock 已重启！" -ForegroundColor Green
