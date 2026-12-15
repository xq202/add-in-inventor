# AGENTS.md — Hướng dẫn dự án InventorFlow (Bàn giao cho Agent sau này)

Tài liệu này tổng hợp đầy đủ ngữ cảnh, kiến trúc, quy tắc kỹ thuật, những phần đã hoàn thành, tiến độ hiện tại và kế hoạch tiếp theo cho dự án **InventorFlow** để các agent hoặc lập trình viên tiếp quản có thể bắt tay vào làm việc ngay mà không làm hỏng cấu trúc hiện tại.

---

## 1. Tổng quan dự án

* **Tên phần mềm:** **InventorFlow** — Add-in tự động hóa cho **Autodesk Inventor** trên **Windows**.
* **Mục tiêu cốt lõi:**
  * **Nhập (Import) mọi loại kịch bản** từ bên ngoài: `.json` (quy trình nhiều bước), `.iLogicVb` / `.vb` / `.txt` (quy tắc iLogic), `.cs` / `.csx` (mã nguồn C# gọi trực tiếp Inventor API), `.dll` (tiện ích cài đặt `IInventorScenarioPlugin`), `.ps1` / `.bat` / `.cmd` / `.py` / `.exe` (tập lệnh ngoài), gói `.zip` hoặc cả thư mục.
  * **Quản lý CRUD theo thư mục:** Mỗi kịch bản lưu thành 1 thư mục con gồm `scenario.meta.json` + tệp thực thi chính (mặc định tại `%AppData%\InventorFlow\Scenarios\`, có thể đổi sang thư mục mạng nội bộ/OneDrive để dùng chung). Hỗ trợ Tạo, Xem/Tìm/Lọc theo loại tệp & loại kịch bản, Sửa, Nhân bản, Xóa, Xuất gói `.zip`.
  * **Chạy đa kịch bản (Multi-Run & Pipeline):** Chọn nhiều kịch bản, sắp xếp thứ tự chạy trên **Tài liệu đang mở** (`ActiveDocument`), **Tất cả tài liệu đang mở** (`AllOpenDocuments`), **Toàn bộ cụm lắp ráp & chi tiết con** (`AssemblyChildren`), hoặc **Hàng loạt thư mục** (`BatchFolder`, tự bỏ qua `OldVersions`). Hỗ trợ **Chạy thử (Dry-Run)** và gọi lồng kịch bản con (`RunScenario`).
* **Các yêu cầu đã chốt với người dùng:**
  1. **Chỉ chạy trên Windows** (không cần hỗ trợ chạy Inventor trên Linux), dù quá trình viết code hiện tại đang thực hiện từ **Fedora Linux**.
  2. **Tự động nhận diện phiên bản Inventor để chọn bản .NET:**
     * Inventor **2024 trở xuống** (phiên bản nội bộ `<= 28`) → **`net48`** (.NET Framework 4.8).
     * Inventor **2025 trở lên** (phiên bản nội bộ `>= 29`) → **`net8.0-windows`** (.NET 8).
  3. **Lưu trữ kịch bản dạng thư mục** (dễ chia sẻ, chưa cần database).
  4. **Toàn bộ giao diện, thông báo, nhật ký, báo cáo, bộ cài và kịch bản mẫu phải bằng tiếng Việt có dấu đầy đủ** (giữ nguyên các từ khóa kỹ thuật CAD quen thuộc như `.ipt`, `.iam`, `.idw`, `.dwg`, `.ipn`, `STEP`, `IGES`, `STL`, `DXF`, `PDF`, `DWG`, `BOM`, `iProperties`, `iLogic`, `C#`, `.DLL`, `InventorFlow`).

---

## 2. Kiến trúc & Bản đồ mã nguồn

```text
InventorFlow.sln
├── AGENTS.md                                      # Tài liệu hướng dẫn & tiến độ cho Agent (tệp này)
├── Directory.Build.props                          # Cấu hình LangVersion 10.0, tự tìm Autodesk.Inventor.Interop.dll
├── README.md                                      # Hướng dẫn người dùng cuối (tiếng Việt)
├── .gitignore
├── src/
│   ├── InventorFlow.Contracts/                    # [net48;net8.0] Models, Enums, Interfaces (không phụ thuộc COM)
│   │   ├── Enums.cs                               # DocumentKind, ScenarioEngineType, ExecutionScope, LogSeverity, VietnameseDisplayNames
│   │   ├── ScenarioModels.cs                      # ScenarioMetadata, ScenarioRecord, ImportOptions, ValidationResult
│   │   ├── WorkflowModels.cs                      # WorkflowDefinition, PackagedJsonScenario, WorkflowStep, WorkflowActionTypes
│   │   ├── ExecutionModels.cs                     # DocumentInfo, LogEntry, StepRunResult, ScenarioRunResult, BatchRunReport, ScenarioExecutionContext
│   │   ├── ICadOperations.cs                      # Interface trừu tượng hóa toàn bộ thao tác CAD
│   │   ├── IInventorScenarioPlugin.cs             # Interface chuẩn cho mã nguồn C# & .dll plugin
│   │   └── IScenarioExecutor.cs                   # Strategy interface cho 5 bộ thực thi kịch bản
│   ├── InventorFlow.Core/                         # [net48;net8.0] Lõi nghiệp vụ thuần (test được không cần Inventor)
│   │   ├── TemplateResolver.cs                    # Phân giải biến {PartNumber}, {Material}, {Thickness}, {FileDir}, {Date}...
│   │   ├── ScenarioValidator.cs                   # Kiểm tra hợp lệ metadata, JSON workflow & script
│   │   ├── FolderScenarioRepository.cs            # CRUD thư mục, Importer đa định dạng, Export .zip
│   │   ├── JsonWorkflowExecutor.cs                # Chạy từng bước JSON workflow, hỗ trợ DryRun & RunScenario (tối đa 8 cấp)
│   │   └── ScenarioExecutionOrchestrator.cs       # Điều phối chạy hàng đợi đa kịch bản, lọc loại tệp, bỏ qua OldVersions, xuất CSV/TXT
│   ├── InventorFlow.Executors/                    # [net48;net8.0-windows] Gắn Autodesk.Inventor.Interop.dll
│   │   ├── InventorDocumentSession.cs             # Bật/tắt SilentOperation & quản lý mở/đóng tệp nền an toàn
│   │   ├── InventorCadOperations.cs               # Cài đặt ICadOperations gọi COM API (.ipt/.iam/.idw/.ipn)
│   │   ├── ILogicExecutor.cs                      # Gọi iLogic Add-in ({3BDD8D79-2179-4B11-8A5A-257B1C0263AC})
│   │   ├── CSharpScriptExecutor.cs                # Biên dịch & chạy .cs/.csx (CSharpCodeProvider trên net48; Roslyn + ALC trên net8)
│   │   ├── DllPluginExecutor.cs                   # Nạp .dll từ byte[]/MemoryStream tránh khóa tệp trên đĩa
│   │   ├── ExternalProcessExecutor.cs             # Chạy .ps1/.bat/.cmd/.py/.exe kèm biến môi trường INVENTORFLOW_*
│   │   └── InventorSessionHost.cs                 # Facade kết nối Inventor.Application với Repository & Orchestrator
│   └── InventorFlow.AddIn/                        # [net48;net8.0-windows] WPF + WinForms, COM Add-in
│       ├── AddInConstants.cs                      # GUID cố định & tên Ribbon/Panel/DockableWindow
│       ├── DockablePanelHost.cs                   # WinForms UserControl + ElementHost nhúng WPF MainControl vào DockableWindow
│       ├── StandardAddInServer.cs                 # Entry point COM Add-in + AssemblyResolve cho net48 + tạo nút Ribbon
│       └── UI/
│           ├── MainControl.xaml / .xaml.cs        # Giao diện chính 3 tab: Kịch bản & Chạy | Trình biên tập | Nhật ký
│           └── ImportScenarioDialog.xaml / .cs    # Hộp thoại xem trước & tùy chọn nhập tệp/thư mục/ZIP
├── samples/                                       # Bộ 6 kịch bản mẫu tiếng Việt
│   ├── 01_ipt_sheetmetal_dxf_step.json            # Chuẩn hóa Revision + DXF kim loại tấm + STEP (.ipt)
│   ├── 02_iam_bom_and_sync_iprops.json            # Đồng bộ iProperties cha→con + xuất BOM CSV (.iam)
│   ├── 03_idw_publish_pdf_dwg.json                # Cập nhật sheet + xuất PDF & DWG (.idw/.dwg)
│   ├── 04_ipt_health_check.iLogicVb               # Quy tắc iLogic kiểm tra vật liệu Generic & ghi kích thước bao
│   ├── 05_iam_list_components.cs                  # Mã C# gọi API đếm occurrences & thống kê vật liệu (.iam)
│   └── 06_multi_pipeline_release.json             # Chuỗi quy trình gọi lồng nhiều kịch bản con
├── installer/                                     # Triển khai tự nhận diện phiên bản Inventor
│   ├── InventorFlow.Net48.addin                   # Manifest tự nạp cho Inventor <= 2024 (<SupportedSoftwareVersionLessThan>29..)
│   ├── InventorFlow.Net8.addin                    # Manifest tự nạp cho Inventor >= 2025 (<SupportedSoftwareVersionGreaterThan>28..)
│   ├── build-and-install.ps1                      # Tự dò Inventor, chọn TFM, build, cài vào Addins & chép kịch bản mẫu
│   └── uninstall.ps1                              # Gỡ cài đặt khỏi các phiên bản Inventor đã cài
└── tests/InventorFlow.Tests/                      # [net8.0, xUnit] Unit tests độc lập không cần Inventor
    ├── InventorFlow.Tests.csproj
    ├── FakeCadOperations.cs
    ├── FolderScenarioRepositoryTests.cs
    ├── TemplateResolverAndValidatorTests.cs
    └── WorkflowAndOrchestratorTests.cs
```

---

## 3. Quy tắc kỹ thuật bắt buộc cho Agent sau này

Khi sửa hoặc mở rộng dự án, **tuyệt đối tuân thủ** các nguyên tắc sau để tránh lỗi biên dịch trên `net48` hoặc lỗi runtime trong `Inventor.exe`:

1. **Giữ 100% hiển thị tiếng Việt có dấu:**
   * Mọi nhãn UI, hộp thoại thông báo, lỗi kiểm tra hợp lệ, nhật ký chạy và báo cáo CSV/TXT phải bằng tiếng Việt.
   * Dùng `VietnameseDisplayNames` trong [Enums.cs](file:///home/trinhxuanquang/Projects/add_in_inventor/src/InventorFlow.Contracts/Enums.cs) khi hiển thị `DocumentKind`, `ScenarioEngineType`, `LogSeverity`.
   * **Không Việt hóa các chuỗi khóa nội bộ bắt buộc của Inventor COM API** trong [InventorCadOperations.cs](file:///home/trinhxuanquang/Projects/add_in_inventor/src/InventorFlow.Executors/InventorCadOperations.cs), ví dụ: `"Inventor Summary Information"`, `"Inventor Document Summary Information"`, `"Design Tracking Properties"`, `"Inventor User Defined Properties"`, `"Parts Only"`, `"Structured"`, `"kPhantomBOMStructure"`, tên ribbon `"ZeroDoc"`, `"Part"`, `"Assembly"`, `"Drawing"`, `"Presentation"`, `"id_TabTools"`.

2. **Tương thích song song `net48` và `net8.0-windows`:**
   * Giữ `<LangVersion>10.0</LangVersion>`, `<Nullable>disable</Nullable>`, `<ImplicitUsings>disable</ImplicitUsings>` trong [Directory.Build.props](file:///home/trinhxuanquang/Projects/add_in_inventor/Directory.Build.props) và dùng `Newtonsoft.Json` `13.0.3`.
   * Trong `src/`, **không dùng** cú pháp/API chỉ có trên .NET 6/8: `init;`, `required`, `record`, toán tử `^1`/`1..`, `string.Contains(str, StringComparison)` (hãy dùng `IndexOf(..., StringComparison.OrdinalIgnoreCase) >= 0`), `Path.GetRelativePath`, `ProcessStartInfo.ArgumentList`, `System.Text.Json`, `ZipFile.ExtractToDirectory(..., overwriteFiles: true)`.
   * Không thêm NuGet nặng có chuỗi phụ thuộc phức tạp vào bản `net48` để tránh xung đột DLL trong tiến trình `Inventor.exe` (đây là lý do `CSharpScriptExecutor` dùng `CSharpCodeProvider` trên `net48` và chỉ dùng Roslyn trên `net8.0-windows`).

3. **Tránh xung đột kiểu giữa WPF, WinForms và Inventor COM trong `InventorFlow.AddIn`:**
   * Luôn khai báo alias: `using Inv = Inventor;`, `using WinForms = System.Windows.Forms;`, `using Wpf = System.Windows;` — không `using` trần đồng thời `System.Windows` và `System.Windows.Forms`.
   * Các kiểu `MessageBox`, `UserControl`, `Window`, `OpenFileDialog`, `SaveFileDialog`, `FolderBrowserDialog` phải chỉ rõ namespace/alias (`Wpf.MessageBox`, `Microsoft.Win32.OpenFileDialog`, `WinForms.FolderBrowserDialog`, v.v.).
   * Không dùng `AxHost.GetIPictureDispFromPicture` hoặc tham chiếu `stdole` (dễ lỗi trên `.NET 8`). Nếu sau này cần thêm icon cho Ribbon button, dùng P/Invoke `OleCreatePictureIndirect` hoặc giữ `null`.
   * Trong `.xaml`, luôn đặt handler đúng kiểu chữ ký tường minh (ví dụ tách `TextChanged` và `SelectionChanged` thành hai method riêng trong `MainControl.xaml.cs` để trình biên dịch BAML trên `net48` không lỗi).

4. **Đồng bộ GUID cố định của Add-in:**
   * GUID duy nhất của Add-in là `E7A4C8B2-6F19-4D3A-9C52-8B1E4F20A6D1`.
   * Phải khớp chính xác tại: `AddInConstants.AddInGuid`, `[Guid(...)]` trên `StandardAddInServer`, `<ClassId>` và `<ClientId>` trong `InventorFlow.Net48.addin` và `InventorFlow.Net8.addin`.

5. **Mã hóa UTF-8 BOM cho tập lệnh PowerShell:**
   * Các tệp `.ps1` có tiếng Việt trong `installer/` **bắt buộc phải lưu dạng UTF-8 có BOM** (`0xEF 0xBB 0xBF`) và giữ `[Console]::OutputEncoding = [System.Text.Encoding]::UTF8` để Windows PowerShell 5.1 đọc không bị vỡ dấu.

6. **An toàn luồng & tài nguyên COM Inventor:**
   * Mọi lệnh gọi COM tới Inventor phải chạy trên STA/UI thread. Khi chạy hàng loạt (`BatchFolder`), luôn dùng `InventorDocumentSession` để bật `SilentOperation = true`, mở ẩn và đóng riêng những tài liệu do phiên chạy tự mở.
   * Khi quét thư mục CAD (`DiscoverBatchFiles`), luôn loại trừ thư mục `OldVersions` của Inventor.
   * `Contracts`, `Core`, và `Tests` tuyệt đối không tham chiếu `Autodesk.Inventor.Interop.dll` để test logic chạy được trên mọi máy (kể cả Linux hoặc máy Windows chưa cài Inventor).

---

## 4. Những gì đã hoàn thành & Trạng thái kiểm chứng

### Đã hoàn thành
* **Giai đoạn 1 — Khung Solution & Core:**
  * Đã thiết lập multi-targeting (`net48;net8.0-windows`) và cơ chế tự dò `Autodesk.Inventor.Interop.dll` trong `Directory.Build.props`.
  * Đã hoàn thiện `Contracts` + `Core`: lưu trữ kịch bản theo thư mục, CRUD đầy đủ, trình nhập đa định dạng (`.json`, `.iLogicVb`, `.vb`, `.txt`, `.cs`, `.csx`, `.dll`, `.ps1`, `.bat`, `.cmd`, `.py`, `.exe`, `.zip`, thư mục), kiểm tra hợp lệ, phân giải biến đường dẫn an toàn, thực thi quy trình JSON + lồng kịch bản con + `DryRun` + xuất báo cáo CSV/TXT.
* **Giai đoạn 2 — Bộ thực thi Inventor API (`Executors`):**
  * Đã cài đặt 20 hành động CAD trong `InventorCadOperations` cho `.ipt` (STEP/IGES/STL/Flat Pattern DXF), `.iam` (BOM CSV, đồng bộ iProperties cha→con, Suppress), `.idw`/`.dwg` (PDF/DWG, cập nhật sheet, thay TitleBlock), `.ipn` (xuất ảnh), và `HealthCheck`.
  * Đã hoàn thiện đủ 5 executor (`JsonWorkflowExecutor`, `ILogicExecutor`, `CSharpScriptExecutor`, `DllPluginExecutor`, `ExternalProcessExecutor`) và `InventorSessionHost`.
* **Giai đoạn 3 — Giao diện Add-in trong Inventor (`AddIn`):**
  * Đã hoàn thiện `StandardAddInServer`, nút Ribbon trên các môi trường `ZeroDoc`, `Part`, `Assembly`, `Drawing`, `Presentation`, `DockablePanelHost` (có cửa sổ nổi dự phòng), `MainControl` 3 tab và `ImportScenarioDialog`.
* **Giai đoạn 4 — Kịch bản mẫu, Bộ cài, Unit Tests & Việt hóa 100%:**
  * Đã tạo 6 kịch bản mẫu (`samples/`), 2 manifest `.addin` phân tách phiên bản `.NET`, script `build-and-install.ps1` / `uninstall.ps1`, bộ unit test (`tests/InventorFlow.Tests/`), `README.md` và đã Việt hóa toàn bộ giao diện, thông báo, log, manifest và kịch bản mẫu.

### Trạng thái kiểm chứng hiện tại
* **Đã kiểm tra trên Fedora Linux (0 lỗi):**
  * Kiểm tra cấu trúc XML hợp lệ bằng `xmllint --noout` trên toàn bộ **10** tệp `.props`, `.csproj`, `.xaml`, `.addin`.
  * Kiểm tra JSON hợp lệ trên **4** tệp JSON mẫu.
  * Kiểm tra tĩnh toàn bộ **28** tệp C# (`src/` + `tests/`), đối chiếu `x:Class` và event handler XAML ↔ code-behind, kiểm tra nhất quán GUID, phát hiện từ khóa/API không tương thích `net48`, tránh xung đột tên lớp WPF/WinForms/Inventor, và xác nhận **2** tệp `.ps1` đều có UTF-8 BOM + cân bằng ngoặc.
* **Chưa thể kiểm tra trên máy Linux này:**
  * Máy Linux hiện tại không có `dotnet` SDK và không có Autodesk Inventor nên **chưa chạy thực tế** `dotnet build`, `dotnet test`, cũng như chưa chạy kiểm thử trực tiếp trên giao diện Inventor Windows.

---

## 5. Bảng tiến độ & Kế hoạch tiếp theo

| Hạng mục | Trạng thái | Ghi chú |
| :--- | :---: | :--- |
| Thiết kế kiến trúc & Multi-target `net48` / `net8.0-windows` | Hoàn thành | Sẵn sàng biên dịch cả 2 bản |
| Lõi CRUD thư mục, Importer đa định dạng, Validator, Orchestrator | Hoàn thành | Đã có unit test trong `InventorFlow.Tests` |
| Bộ 5 Executor & `InventorCadOperations` | Hoàn thành | Cần test thực tế với COM Inventor trên Windows |
| Giao diện Add-in Ribbon + Dockable WPF Panel 3 tab | Hoàn thành | Cần kiểm tra hiển thị & DPI trên Windows |
| Bộ 6 kịch bản mẫu & Script cài đặt tự nhận diện phiên bản | Hoàn thành | Đã bọc UTF-8 BOM cho `.ps1` |
| Việt hóa toàn bộ phần mềm & tài liệu | Hoàn thành | Đã kiểm tra tĩnh 0 lỗi |
| **Biên dịch & chạy thử thực tế trên Windows + Inventor** | **Chờ thực hiện** | **Bước ưu tiên số 1 khi chuyển sang Windows** |
| Tính năng nâng cao (Backlog mở rộng) | Kế hoạch | Làm sau khi bản MVP chạy ổn định trên Windows |

### Bước tiếp theo bắt buộc (khi mở project trên Windows)
1. **Chạy Unit Test phần lõi:**
   * Chạy `dotnet test tests\InventorFlow.Tests\InventorFlow.Tests.csproj` và xác nhận tất cả test đều xanh.
2. **Biên dịch & cài đặt tự động vào Inventor:**
   * Chạy `.\installer\build-and-install.ps1` (hoặc thêm `-BuildAll` để test biên dịch cả `net48` và `net8.0-windows`).
   * Sửa ngay mọi cảnh báo/lỗi biên dịch XAML hoặc COM Interop nếu phát sinh ở phiên bản Inventor cụ thể trên máy đích.
3. **Kiểm thử tích hợp trực tiếp trong Autodesk Inventor:**
   * Kiểm tra nút Ribbon `Tools → Tự động hóa → Quản lý Kịch bản` và `DockableWindow` trên nhiều độ phân giải DPI.
   * Test chạy thật các kịch bản mẫu trên `.ipt` (thường và kim loại tấm), `.iam`, `.idw`/`.dwg`, `.ipn`.
   * Xác nhận `ILogicExecutor`, `CSharpScriptExecutor` (cả dạng snippet lẫn class đầy đủ, trên cả `net48` lẫn `net8.0-windows`), `DllPluginExecutor`, và chế độ `BatchFolder` + `Chạy thử`.
   * Kiểm tra `CSharpScriptExecutor` nếu script tham chiếu thêm `System.Drawing` / `System.Xml` / `Newtonsoft.Json` trên `net48` — bổ sung nếu cần.

### Kế hoạch mở rộng sau bản MVP (Backlog)
* **Trình dựng bước JSON trực quan:** Thay thế hoặc bổ sung cho khung soạn JSON thô bằng danh sách các thẻ bước kéo-thả kèm ô nhập tham số, nút chọn thư mục/tệp trực tiếp.
* **Xuất Excel (`.xlsx`) có hình ảnh thu nhỏ (Thumbnail):** Nâng cấp `ExportBomCsv` hỗ trợ xuất bảng BOM `.xlsx` có định dạng mẫu công ty.
* **Gộp bản vẽ PDF:** Hỗ trợ gộp nhiều tệp `.idw`/`.dwg` thành một tệp PDF tổng hợp cho cả cụm lắp ráp.
* **Lưu cấu hình người dùng (`user.settings.json`):** Ghi nhớ thư mục kho kịch bản tùy chỉnh, thứ tự hàng đợi kịch bản và chế độ chạy gần nhất sau khi tắt/mở lại Inventor.
* **Icon chuyên nghiệp cho nút Ribbon:** Bổ sung icon PNG/ICO và chuyển đổi sang `IPictureDisp` qua `OleCreatePictureIndirect` (tương thích cả `.NET 4.8` và `.NET 8`).
* **Đóng gói bộ cài đặt `.msi` / `.exe`:** Tạo trình cài đặt đồ họa (WiX / Inno Setup) cho kỹ sư không dùng PowerShell.

---

## 6. Lệnh thao tác nhanh

### Trên Windows (PowerShell tại thư mục gốc dự án)
```powershell
# 1. Chạy unit tests
dotnet test .\tests\InventorFlow.Tests\InventorFlow.Tests.csproj

# 2. Tự nhận diện Inventor đang cài, build đúng bản .NET và cài Add-in + kịch bản mẫu
powershell -ExecutionPolicy Bypass -File .\installer\build-and-install.ps1

# 3. (Tùy chọn) Build cả net48 và net8.0-windows
powershell -ExecutionPolicy Bypass -File .\installer\build-and-install.ps1 -BuildAll

# 4. Gỡ cài đặt Add-in
powershell -ExecutionPolicy Bypass -File .\installer\uninstall.ps1
```

### Trên Linux (kiểm tra trước khi bàn giao thay đổi)
* Kiểm tra XML toàn bộ `.props`, `.csproj`, `.xaml`, `.addin` bằng `xmllint --noout`.
* Kiểm tra JSON trong `samples/` bằng `python3 -m json.tool`.
* Đảm bảo `installer/*.ps1` giữ nguyên UTF-8 BOM (`0xEF 0xBB 0xBF`) và không lọt API `.NET 8`-only vào `src/`.
