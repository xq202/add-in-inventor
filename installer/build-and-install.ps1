param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [switch]$AllUsers,
    [switch]$BuildAll,
    [switch]$SkipSamples,
    [string]$InventorInteropPath = ""
)

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$AddInProject = Join-Path $RepoRoot "src\InventorFlow.AddIn\InventorFlow.AddIn.csproj"
$SamplesDir = Join-Path $RepoRoot "samples"

function Get-InstalledInventors {
    $found = @()

    # 1. Quét thư mục cài đặt Autodesk Inventor tiêu chuẩn (2018 - 2030)
    $programFiles = ${env:ProgramFiles}
    $autodeskDir = Join-Path $programFiles "Autodesk"
    if (Test-Path $autodeskDir) {
        $dirs = Get-ChildItem -Path $autodeskDir -Directory -Filter "Inventor *" -ErrorAction SilentlyContinue
        foreach ($d in $dirs) {
            if ($d.Name -match "Inventor\s+(20\d{2})") {
                $year = [int]$Matches[1]
                $interopCandidates = @(
                    (Join-Path $d.FullName "Bin\Public Assemblies\Autodesk.Inventor.Interop.dll"),
                    (Join-Path $d.FullName "Bin\Autodesk.Inventor.Interop.dll")
                )
                $interop = $interopCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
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

    # 2. Dự phòng: kiểm tra Registry HKLM nếu cài ở ổ đĩa khác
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

function Invoke-BuildForFramework {
    param(
        [string]$Framework,
        [string]$InteropDll
    )

    Write-Host ">> Đang biên dịch InventorFlow.AddIn [$Framework | $Configuration]..." -ForegroundColor Cyan
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($dotnetCmd) {
        $argsList = @(
            "build",
            $AddInProject,
            "-c", $Configuration,
            "-f", $Framework,
            "-p:InventorInteropPath=$InteropDll"
        )
        & dotnet @argsList
        if ($LASTEXITCODE -ne 0) {
            throw "Lệnh dotnet build thất bại cho $Framework (mã lỗi $LASTEXITCODE)"
        }
        return
    }

    # Dự phòng bằng MSBuild.exe qua vswhere.exe nếu không có dotnet CLI
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
        if ($msbuild -and (Test-Path $msbuild)) {
            & $msbuild $AddInProject /t:Restore,Build "/p:Configuration=$Configuration" "/p:TargetFramework=$Framework" "/p:InventorInteropPath=$InteropDll"
            if ($LASTEXITCODE -ne 0) {
                throw "Lệnh MSBuild thất bại cho $Framework (mã lỗi $LASTEXITCODE)"
            }
            return
        }
    }

    throw "Không tìm thấy 'dotnet' CLI hoặc MSBuild.exe của Visual Studio trên máy này."
}

function Install-SampleScenarios {
    $scenariosRoot = Join-Path $env:APPDATA "InventorFlow\Scenarios"
    if (-not (Test-Path $scenariosRoot)) {
        New-Item -ItemType Directory -Path $scenariosRoot -Force | Out-Null
    }

    if (-not (Test-Path $SamplesDir)) {
        return
    }

    $sampleMap = @(
        @{ File = "01_ipt_sheetmetal_dxf_step.json"; Name = "01_ipt_sheetmetal_dxf_step"; Engine = "JsonWorkflow"; Docs = @("Part"); Desc = "Chuẩn hóa iProperties, xuất Flat Pattern DXF và STEP cho tệp .ipt" },
        @{ File = "02_iam_bom_and_sync_iprops.json"; Name = "02_iam_bom_and_sync_iprops"; Engine = "JsonWorkflow"; Docs = @("Assembly"); Desc = "Đồng bộ iProperties cha-con và xuất BOM CSV cho tệp .iam" },
        @{ File = "03_idw_publish_pdf_dwg.json"; Name = "03_idw_publish_pdf_dwg"; Engine = "JsonWorkflow"; Docs = @("Drawing"); Desc = "Cập nhật trang bản vẽ và xuất PDF + DWG cho tệp .idw" },
        @{ File = "04_ipt_health_check.iLogicVb"; Name = "04_ipt_health_check"; Engine = "ILogic"; Docs = @("Part"); Desc = "Quy tắc iLogic kiểm tra vật liệu Generic và ghi kích thước bao" },
        @{ File = "05_iam_list_components.cs"; Name = "05_iam_list_components"; Engine = "CSharpScript"; Docs = @("Assembly"); Desc = "Mã nguồn C# thống kê chi tiết theo vật liệu trong cụm lắp ráp .iam" },
        @{ File = "06_multi_pipeline_release.json"; Name = "06_multi_pipeline_release"; Engine = "JsonWorkflow"; Docs = @("Any"); Desc = "Chuỗi quy trình chạy lồng nhiều kịch bản con theo thứ tự" }
    )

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

        $metaJson = $metaObj | ConvertTo-Json -Depth 4
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText((Join-Path $destFolder "scenario.meta.json"), $metaJson, $utf8NoBom)
    }

    Write-Host ">> Đã cài sẵn 6 kịch bản mẫu tại: $scenariosRoot" -ForegroundColor Green
}

$installedInventors = Get-InstalledInventors
if ($installedInventors.Count -eq 0 -and [string]::IsNullOrWhiteSpace($InventorInteropPath)) {
    throw "Không tìm thấy bản cài đặt Autodesk Inventor nào. Hãy truyền tham số -InventorInteropPath 'C:\...\Autodesk.Inventor.Interop.dll' hoặc chép tệp vào thư mục lib\."
}

$defaultInterop = if (-not [string]::IsNullOrWhiteSpace($InventorInteropPath)) {
    $InventorInteropPath
} else {
    $installedInventors[0].InteropPath
}

$neededTfms = @()
if ($BuildAll) {
    $neededTfms = @("net48", "net8.0-windows")
} else {
    $neededTfms = $installedInventors | Select-Object -ExpandProperty TargetTfm -Unique
}

foreach ($tfm in $neededTfms) {
    $matchingInv = $installedInventors | Where-Object { $_.TargetTfm -eq $tfm } | Select-Object -First 1
    $interopToUse = if ($matchingInv) { $matchingInv.InteropPath } else { $defaultInterop }
    Invoke-BuildForFramework -Framework $tfm -InteropDll $interopToUse
}

foreach ($inv in $installedInventors) {
    $baseAddinsRoot = if ($AllUsers) {
        Join-Path ${env:ProgramData} ("Autodesk\Inventor {0}\Addins" -f $inv.Year)
    } else {
        Join-Path ${env:APPDATA} ("Autodesk\Inventor {0}\Addins" -f $inv.Year)
    }

    $targetInstallDir = Join-Path $baseAddinsRoot "InventorFlow"
    $targetTfmOutDir = Join-Path $targetInstallDir $inv.TargetTfm
    $buildOutDir = Join-Path $RepoRoot ("src\InventorFlow.AddIn\bin\{0}\{1}" -f $Configuration, $inv.TargetTfm)

    if (-not (Test-Path $buildOutDir)) {
        throw "Không tìm thấy thư mục kết quả biên dịch: $buildOutDir"
    }

    New-Item -ItemType Directory -Path $targetTfmOutDir -Force | Out-Null
    Copy-Item -Path (Join-Path $buildOutDir "*") -Destination $targetTfmOutDir -Recurse -Force

    $manifestSource = if ($inv.TargetTfm -eq "net8.0-windows") {
        Join-Path $PSScriptRoot "InventorFlow.Net8.addin"
    } else {
        Join-Path $PSScriptRoot "InventorFlow.Net48.addin"
    }

    $manifestDestName = [System.IO.Path]::GetFileName($manifestSource)
    Copy-Item -Path $manifestSource -Destination (Join-Path $targetInstallDir $manifestDestName) -Force

    Write-Host ("Đã cài đặt InventorFlow [{0}] cho Inventor {1} -> {2}" -f $inv.TargetTfm, $inv.Year, $targetInstallDir) -ForegroundColor Green
}

if (-not $SkipSamples) {
    Install-SampleScenarios
}

Write-Host "Hoàn tất! Hãy mở Autodesk Inventor và kiểm tra mục Tools -> Tự động hóa -> Quản lý Kịch bản." -ForegroundColor Cyan
