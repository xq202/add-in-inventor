@echo off
chcp 65001 >nul
setlocal
title Cai dat InventorFlow (1-Click)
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
$checkOnly = $rawArgs -match "(?i)(--check|--dry-run)"
$buildOnly = $rawArgs -match "(?i)(--build-only)"
$skipSamples = $rawArgs -match "(?i)(--skip-samples|-SkipSamples)"

$ScriptDir = Split-Path -Parent $env:INVFLOW_SELF
$RepoRoot = $ScriptDir
if (-not (Test-Path (Join-Path $RepoRoot "src\InventorFlow.AddIn\InventorFlow.AddIn.csproj"))) {
    $parentDir = Split-Path -Parent $ScriptDir
    if ($parentDir -and (Test-Path (Join-Path $parentDir "src\InventorFlow.AddIn\InventorFlow.AddIn.csproj"))) {
        $RepoRoot = $parentDir
    }
}

$AddInProject = Join-Path $RepoRoot "src\InventorFlow.AddIn\InventorFlow.AddIn.csproj"
$HasSourceProject = Test-Path $AddInProject
$SamplesDir = if (Test-Path (Join-Path $RepoRoot "samples")) { Join-Path $RepoRoot "samples" } else { Join-Path $ScriptDir "samples" }

function Get-InstalledInventors {
    $found = @()
    $autodeskDir = Join-Path ${env:ProgramFiles} "Autodesk"
    if (Test-Path $autodeskDir) {
        $dirs = Get-ChildItem -Path $autodeskDir -Directory -Filter "Inventor *" -ErrorAction SilentlyContinue
        foreach ($d in $dirs) {
            if ($d.Name -match "Inventor\s+(20\d{2})") {
                $year = [int]$Matches[1]
                $interop = @(
                    (Join-Path $d.FullName "Bin\Public Assemblies\Autodesk.Inventor.Interop.dll"),
                    (Join-Path $d.FullName "Bin\Autodesk.Inventor.Interop.dll")
                ) | Where-Object { Test-Path $_ } | Select-Object -First 1

                if ($interop) {
                    $tfm = if ($year -ge 2025) { "net8.0-windows" } else { "net48" }
                    $found += [PSCustomObject]@{
                        Year        = $year
                        InstallDir  = $d.FullName
                        InteropPath = $interop
                        TargetTfm   = $tfm
                    }
                }
            }
        }
    }

    if ($found.Count -eq 0) {
        $regRoot = "HKLM:\SOFTWARE\Autodesk\Inventor"
        if (Test-Path $regRoot) {
            $keys = Get-ChildItem -Path $regRoot -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -match "RegistryVersion(\d+)\." }
            foreach ($k in $keys) {
                $major = [int]$Matches[1]
                $year = 1996 + $major
                $props = Get-ItemProperty -Path $k.PSPath -ErrorAction SilentlyContinue
                $binDir = $props.InventorBinLocation
                if (-not [string]::IsNullOrWhiteSpace($binDir)) {
                    $interop = Join-Path $binDir "Public Assemblies\Autodesk.Inventor.Interop.dll"
                    if (-not (Test-Path $interop)) {
                        $interop = Join-Path $binDir "Autodesk.Inventor.Interop.dll"
                    }
                    if (Test-Path $interop) {
                        $tfm = if ($major -ge 29) { "net8.0-windows" } else { "net48" }
                        $found += [PSCustomObject]@{
                            Year        = $year
                            InstallDir  = Split-Path -Parent $binDir
                            InteropPath = $interop
                            TargetTfm   = $tfm
                        }
                    }
                }
            }
        }
    }

    return $found | Sort-Object -Property Year -Descending
}

function Test-DotnetHasSdk {
    param([string]$DotnetExe)
    if (-not (Test-Path $DotnetExe)) { return $false }
    try {
        $sdks = & $DotnetExe --list-sdks 2>$null
        return ($LASTEXITCODE -eq 0 -and ($sdks | Where-Object { $_ -match "^[89]\.|^1\d\." }))
    } catch {
        return $false
    }
}

function Resolve-DotnetOrMsBuild {
    $candidates = @()
    $cmdAll = Get-Command dotnet -All -ErrorAction SilentlyContinue
    foreach ($item in $cmdAll) {
        if ($item.Source) { $candidates += $item.Source }
    }
    $candidates += @(
        "$env:LocalAppData\Microsoft\dotnet\dotnet.exe",
        "$env:ProgramFiles\dotnet\dotnet.exe",
        "${env:ProgramFiles(x86)}\dotnet\dotnet.exe",
        "$env:USERPROFILE\.dotnet\dotnet.exe"
    )

    $checked = New-Object System.Collections.Generic.HashSet[string]([StringComparer]::OrdinalIgnoreCase)
    foreach ($c in $candidates) {
        if ([string]::IsNullOrWhiteSpace($c) -or -not $checked.Add($c)) { continue }
        if (Test-DotnetHasSdk $c) {
            $dir = Split-Path -Parent $c
            $env:DOTNET_ROOT = $dir
            $env:PATH = "$dir;$env:PATH"
            return @{ Kind = "dotnet"; Path = $c }
        }
    }

    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
        if ($msbuild -and (Test-Path $msbuild)) {
            return @{ Kind = "msbuild"; Path = $msbuild }
        }
    }

    Write-Host ">> Chưa có .NET 8 SDK. Đang tự động tải và cài cục bộ (không cần quyền Admin)..." -ForegroundColor Yellow
    $installDir = "$env:LocalAppData\Microsoft\dotnet"
    $installScript = Join-Path $env:TEMP "dotnet-install.ps1"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri "https://dot.net/v1/dotnet-install.ps1" -OutFile $installScript -UseBasicParsing
    & $installScript -Channel 8.0 -InstallDir $installDir
    if ($LASTEXITCODE -ne 0) {
        throw "Không thể tự động cài .NET 8 SDK (mã lỗi $LASTEXITCODE)."
    }

    $userPath = [Environment]::GetEnvironmentVariable("Path", "User")
    if ($userPath -notlike "*$installDir*") {
        $newPath = if ([string]::IsNullOrWhiteSpace($userPath)) { $installDir } else { "$installDir;$userPath" }
        [Environment]::SetEnvironmentVariable("Path", $newPath, "User")
    }
    $env:DOTNET_ROOT = $installDir
    $env:PATH = "$installDir;$env:PATH"
    return @{ Kind = "dotnet"; Path = (Join-Path $installDir "dotnet.exe") }
}

function Invoke-Build {
    param(
        [hashtable]$Tool,
        [string]$Framework,
        [string]$InteropDll
    )

    Write-Host ">> Đang biên dịch InventorFlow.AddIn [$Framework | Release]..." -ForegroundColor Cyan
    if ($Tool.Kind -eq "dotnet") {
        & $Tool.Path build $AddInProject -c Release -f $Framework "-p:InventorInteropPath=$InteropDll"
        if ($LASTEXITCODE -ne 0) {
            throw "Biên dịch thất bại cho $Framework (mã lỗi $LASTEXITCODE)."
        }
        return
    }

    & $Tool.Path $AddInProject /t:Restore,Build /p:Configuration=Release "/p:TargetFramework=$Framework" "/p:InventorInteropPath=$InteropDll"
    if ($LASTEXITCODE -ne 0) {
        throw "MSBuild thất bại cho $Framework (mã lỗi $LASTEXITCODE)."
    }
}

function New-AddInManifestXml {
    param([string]$Framework)

    $guid = "{E7A4C8B2-6F19-4D3A-9C52-8B1E4F20A6D1}"
    if ($Framework -eq "net8.0-windows") {
        $name = "InventorFlow - Quản lý Kịch bản (.NET 8)"
        $desc = "Nhập, quản lý (CRUD) và chạy tự động đa kịch bản cho Autodesk Inventor 2025 trở lên."
        $verTag = "  <SupportedSoftwareVersionGreaterThan>28..</SupportedSoftwareVersionGreaterThan>"
        $asm = "net8.0-windows\InventorFlow.AddIn.dll"
    } else {
        $name = "InventorFlow - Quản lý Kịch bản (.NET Framework 4.8)"
        $desc = "Nhập, quản lý (CRUD) và chạy tự động đa kịch bản cho Autodesk Inventor 2024 trở xuống."
        $verTag = "  <SupportedSoftwareVersionLessThan>29..</SupportedSoftwareVersionLessThan>"
        $asm = "net48\InventorFlow.AddIn.dll"
    }

    return @"
<?xml version="1.0" encoding="utf-8"?>
<Addin Type="Standard">
  <ClassId>$guid</ClassId>
  <ClientId>$guid</ClientId>
  <DisplayName>$name</DisplayName>
  <Description>$desc</Description>
  <Assembly>$asm</Assembly>
  <LoadOnStartUp>1</LoadOnStartUp>
  <UserUnloadable>1</UserUnloadable>
  <Hidden>0</Hidden>
$verTag
  <DataVersion>1</DataVersion>
  <UserInterfaceVersion>1</UserInterfaceVersion>
</Addin>
"@
}

function Wait-IfTargetLocked {
    param([string]$TargetDllPath)

    if (-not (Test-Path $TargetDllPath)) {
        return
    }

    while ($true) {
        try {
            $fs = [System.IO.File]::Open($TargetDllPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
            $fs.Close()
            return
        } catch {
            Write-Host ">> Autodesk Inventor đang mở và khóa tệp: $TargetDllPath" -ForegroundColor Yellow
            Write-Host "   Vui lòng đóng Autodesk Inventor rồi bấm Enter để tiếp tục cài đặt..." -ForegroundColor Yellow
            [void](Read-Host)
        }
    }
}

function Install-SampleScenarios {
    $scenariosRoot = Join-Path $env:APPDATA "InventorFlow\Scenarios"
    New-Item -ItemType Directory -Path $scenariosRoot -Force | Out-Null
    if (-not (Test-Path $SamplesDir)) { return }

    $sampleMap = @(
        @{ File = "01_ipt_sheetmetal_dxf_step.json"; Name = "01_ipt_sheetmetal_dxf_step"; Engine = "JsonWorkflow"; Docs = @("Part"); Desc = "Chuẩn hóa iProperties, xuất Flat Pattern DXF và STEP cho tệp .ipt" },
        @{ File = "02_iam_bom_and_sync_iprops.json"; Name = "02_iam_bom_and_sync_iprops"; Engine = "JsonWorkflow"; Docs = @("Assembly"); Desc = "Đồng bộ iProperties cha-con và xuất BOM CSV cho tệp .iam" },
        @{ File = "03_idw_publish_pdf_dwg.json"; Name = "03_idw_publish_pdf_dwg"; Engine = "JsonWorkflow"; Docs = @("Drawing"); Desc = "Cập nhật trang bản vẽ và xuất PDF + DWG cho tệp .idw" },
        @{ File = "04_ipt_health_check.iLogicVb"; Name = "04_ipt_health_check"; Engine = "ILogic"; Docs = @("Part"); Desc = "Quy tắc iLogic kiểm tra vật liệu Generic và ghi kích thước bao" },
        @{ File = "05_iam_list_components.cs"; Name = "05_iam_list_components"; Engine = "CSharpScript"; Docs = @("Assembly"); Desc = "Mã nguồn C# thống kê chi tiết theo vật liệu trong cụm lắp ráp .iam" },
        @{ File = "06_multi_pipeline_release.json"; Name = "06_multi_pipeline_release"; Engine = "JsonWorkflow"; Docs = @("Any"); Desc = "Chuỗi quy trình chạy lồng nhiều kịch bản con theo thứ tự" }
    )

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    foreach ($item in $sampleMap) {
        $srcFile = Join-Path $SamplesDir $item.File
        if (-not (Test-Path $srcFile)) { continue }

        $destFolder = Join-Path $scenariosRoot $item.Name
        if (Test-Path $destFolder) { continue }

        New-Item -ItemType Directory -Path $destFolder -Force | Out-Null
        Copy-Item -Path $srcFile -Destination (Join-Path $destFolder $item.File) -Force

        $metaObj = @{
            Id             = $item.Name
            Name           = $item.Name
            Description    = $item.Desc
            Category       = "Kịch bản mẫu"
            Tags           = @("mẫu")
            Engine         = $item.Engine
            EntryFile      = $item.File
            TargetDocTypes = $item.Docs
            DefaultScope   = "ActiveDocument"
            Variables      = @{}
            StopOnError    = $true
            Enabled        = $true
            CreatedUtc     = (Get-Date).ToUniversalTime().ToString("o")
            UpdatedUtc     = (Get-Date).ToUniversalTime().ToString("o")
        }

        [System.IO.File]::WriteAllText((Join-Path $destFolder "scenario.meta.json"), ($metaObj | ConvertTo-Json -Depth 4), $utf8NoBom)
    }

    Write-Host ">> Đã sẵn sàng 6 kịch bản mẫu tại: $scenariosRoot" -ForegroundColor Green
}

Write-Host "=================================================" -ForegroundColor Cyan
Write-Host "  CÀI ĐẶT NHANH INVENTORFLOW (1-CLICK)" -ForegroundColor Cyan
Write-Host "=================================================" -ForegroundColor Cyan

$installedInventors = @(Get-InstalledInventors)
if ($installedInventors.Count -eq 0) {
    throw "Không tìm thấy Autodesk Inventor nào trên máy này. Vui lòng cài Autodesk Inventor trước."
}

foreach ($inv in $installedInventors) {
    Write-Host ("• Phát hiện Inventor {0} ({1})" -f $inv.Year, $inv.TargetTfm) -ForegroundColor White
}

if ($checkOnly) {
    Write-Host ">> Chế độ kiểm tra (--check): đã hoàn tất, không ghi thay đổi lên hệ thống." -ForegroundColor Yellow
    return
}

$neededTfms = $installedInventors | Select-Object -ExpandProperty TargetTfm -Unique

if ($HasSourceProject) {
    $tool = Resolve-DotnetOrMsBuild
    foreach ($tfm in $neededTfms) {
        $matchingInv = $installedInventors | Where-Object { $_.TargetTfm -eq $tfm } | Select-Object -First 1
        Invoke-Build -Tool $tool -Framework $tfm -InteropDll $matchingInv.InteropPath
    }
}

if ($buildOnly) {
    Write-Host ">> Đã biên dịch xong (--build-only)." -ForegroundColor Green
    return
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
foreach ($inv in $installedInventors) {
    $prebuiltDir = Join-Path $ScriptDir $inv.TargetTfm
    $repoBuildDir = Join-Path $RepoRoot ("src\InventorFlow.AddIn\bin\Release\{0}" -f $inv.TargetTfm)
    $sourceOutDir = if (Test-Path (Join-Path $repoBuildDir "InventorFlow.AddIn.dll")) { $repoBuildDir } else { $prebuiltDir }

    if (-not (Test-Path (Join-Path $sourceOutDir "InventorFlow.AddIn.dll"))) {
        throw "Không tìm thấy tệp biên dịch InventorFlow.AddIn.dll cho $($inv.TargetTfm)."
    }

    $baseAddinsRoot = if ($allUsers) {
        Join-Path ${env:ProgramData} ("Autodesk\Inventor {0}\Addins" -f $inv.Year)
    } else {
        Join-Path ${env:APPDATA} ("Autodesk\Inventor {0}\Addins" -f $inv.Year)
    }

    $targetInstallDir = Join-Path $baseAddinsRoot "InventorFlow"
    $targetTfmOutDir = Join-Path $targetInstallDir $inv.TargetTfm

    Wait-IfTargetLocked -TargetDllPath (Join-Path $targetTfmOutDir "InventorFlow.AddIn.dll")

    New-Item -ItemType Directory -Path $targetTfmOutDir -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceOutDir "*") -Destination $targetTfmOutDir -Recurse -Force

    $manifestName = if ($inv.TargetTfm -eq "net8.0-windows") { "InventorFlow.Net8.addin" } else { "InventorFlow.Net48.addin" }
    $manifestXml = New-AddInManifestXml -Framework $inv.TargetTfm
    [System.IO.File]::WriteAllText((Join-Path $targetInstallDir $manifestName), $manifestXml, $utf8NoBom)

    Write-Host ("✓ Đã cài InventorFlow [{0}] cho Inventor {1} -> {2}" -f $inv.TargetTfm, $inv.Year, $targetInstallDir) -ForegroundColor Green
}

if (-not $skipSamples) {
    Install-SampleScenarios
}

Write-Host ""
Write-Host "HOÀN TẤT! Mở Autodesk Inventor -> tab Tools -> Tự động hóa -> Quản lý Kịch bản." -ForegroundColor Cyan
