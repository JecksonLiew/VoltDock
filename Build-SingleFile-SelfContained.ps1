# 运行此脚本前请确保 Windows 系统日期/时间为当前准确时间（否则 NuGet SSL 证书校验会报错）
$root = $PSScriptRoot
$outDir = Join-Path $root "release\SingleFile-Standalone"

Write-Host "正在打包独立单文件 VoltDock.exe（无需任何 .NET 运行库，约 65MB）..." -ForegroundColor Cyan
dotnet publish (Join-Path $root "VoltDock.csproj") `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $outDir

if ($LASTEXITCODE -eq 0) {
    Write-Host "打包成功：$outDir\VoltDock.exe" -ForegroundColor Green
}
