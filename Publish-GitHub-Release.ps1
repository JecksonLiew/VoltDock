param(
    [string]$Version = "",
    [string]$Notes = "VoltDock update by Jeckson"
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content ".\VoltDock.csproj"
    $Version = $csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}

$tag = if ($Version.StartsWith("v")) { $Version } else { "v$Version" }
Write-Host "准备发布云端版本 $tag 到 GitHub..." -ForegroundColor Cyan

git add -A
$status = git status --porcelain
if ($status) {
    git commit -m "Release $tag - $Notes"
}

git tag -f $tag
git push origin HEAD
git push origin $tag --force

Write-Host ""
Write-Host "推送成功！GitHub Actions 正在云端自动打包零依赖单文件 VoltDock.exe（约 60 秒完成）。" -ForegroundColor Green
Write-Host "打包完成后，所有朋友电脑上的 VoltDock 会自动检测到 $tag 并弹出云端一键更新！" -ForegroundColor Green
