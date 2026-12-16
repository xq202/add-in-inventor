@echo off
chcp 65001 >nul
setlocal
title Go bo InventorFlow
set "INVFLOW_SELF=%~f0"
set "INVFLOW_ARGS=%*"
set "INVFLOW_NOPAUSE="
for %%A in (%*) do if /I "%%~A"=="--no-pause" set "INVFLOW_NOPAUSE=1"

powershell -NoProfile -ExecutionPolicy Bypass -Command "$raw = [System.IO.File]::ReadAllText($env:INVFLOW_SELF, [System.Text.Encoding]::UTF8); $idx = $raw.IndexOf('#__PS' + '_START__'); & ([scriptblock]::Create($raw.Substring($idx)))"
set "EC=%errorlevel%"

if not defined INVFLOW_NOPAUSE (
    echo.
    pause
)
exit /b %EC%

#__PS_START__
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

$rawArgs = if ($env:INVFLOW_ARGS) { $env:INVFLOW_ARGS } else { "" }
$allUsers = $rawArgs -match "(?i)(--all-users|-AllUsers)"

$roots = @((Join-Path ${env:APPDATA} "Autodesk"))
if ($allUsers) {
    $roots = @((Join-Path ${env:ProgramData} "Autodesk"))
}

$removed = 0
foreach ($root in $roots) {
    if (-not (Test-Path $root)) { continue }

    $invFolders = Get-ChildItem -Path $root -Directory -Filter "Inventor *" -ErrorAction SilentlyContinue
    foreach ($folder in $invFolders) {
        $addInDir = Join-Path $folder.FullName "Addins\InventorFlow"
        if (Test-Path $addInDir) {
            try {
                Remove-Item -Path $addInDir -Recurse -Force
                Write-Host "✓ Đã gỡ bỏ: $addInDir" -ForegroundColor Yellow
                $removed++
            } catch {
                Write-Host "× Không thể gỡ $addInDir (hãy đóng Autodesk Inventor rồi thử lại): $($_.Exception.Message)" -ForegroundColor Red
                exit 1
            }
        }
    }
}

if ($removed -eq 0) {
    Write-Host "Không tìm thấy bản cài đặt Add-in InventorFlow nào." -ForegroundColor Gray
} else {
    Write-Host "Đã gỡ bỏ InventorFlow khỏi $removed phiên bản Inventor." -ForegroundColor Green
}
