param(
    [switch]$AllUsers
)

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

$roots = @()
if ($AllUsers) {
    $roots += Join-Path ${env:ProgramData} "Autodesk"
} else {
    $roots += Join-Path ${env:APPDATA} "Autodesk"
}

$removed = 0
foreach ($root in $roots) {
    if (-not (Test-Path $root)) { continue }

    $invFolders = Get-ChildItem -Path $root -Directory -Filter "Inventor *" -ErrorAction SilentlyContinue
    foreach ($folder in $invFolders) {
        $addInDir = Join-Path $folder.FullName "Addins\InventorFlow"
        if (Test-Path $addInDir) {
            Remove-Item -Path $addInDir -Recurse -Force
            Write-Host "Đã gỡ bỏ: $addInDir" -ForegroundColor Yellow
            $removed++
        }
    }
}

if ($removed -eq 0) {
    Write-Host "Không tìm thấy bản cài đặt Add-in InventorFlow nào." -ForegroundColor Gray
} else {
    Write-Host "Đã gỡ bỏ InventorFlow khỏi $removed phiên bản Inventor." -ForegroundColor Green
}
