$exePath = Join-Path $PSScriptRoot "bin\Release\net9.0-windows\VoltDock.exe"
if (-not (Test-Path $exePath)) {
    Write-Host "未找到 VoltDock.exe，请先执行 dotnet build -c Release。" -ForegroundColor Red
    exit 1
}

$desktop = [Environment]::GetFolderPath("Desktop")
$lnkPath = Join-Path $desktop "VoltDock 电量管家.lnk"

$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($lnkPath)
$shortcut.TargetPath = $exePath
$shortcut.WorkingDirectory = Split-Path $exePath
$shortcut.Description = "VoltDock 无线外设电量桌面配件"
$shortcut.Save()

Write-Host "已在桌面创建快捷方式: $lnkPath" -ForegroundColor Green
