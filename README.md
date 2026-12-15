# InventorFlow — Add-in quản lý CRUD, Import & chạy đa kịch bản cho Autodesk Inventor

**InventorFlow** là Add-in dành cho Autodesk Inventor trên Windows, cho phép:
- **Import mọi loại kịch bản** từ bên ngoài (`.json`, `.iLogicVb`/`.vb`, `.cs`/`.csx`, `.dll`, `.ps1`/`.bat`/`.py`, `.zip`, hoặc cả thư mục).
- **Quản lý CRUD đầy đủ** lưu trực tiếp trong thư mục (dễ chia sẻ qua mạng nội bộ, OneDrive, Git) và Export lại thành `.zip`.
- **Chạy một hoặc nhiều kịch bản theo thứ tự** trên file đang mở, tất cả file đang mở, cụm lắp ráp cùng chi tiết con (`.iam`), hoặc hàng loạt thư mục (tự bỏ qua `OldVersions`).
- **Tự động tương thích đa phiên bản Inventor:** Multi-target đồng thời `.NET Framework 4.8` (Inventor 2024 trở xuống) và `.NET 8` (Inventor 2025 trở lên).

---

## 1. Cấu trúc Solution

```text
InventorFlow.sln
├── Directory.Build.props                # Cấu hình multi-target & tự tìm Autodesk.Inventor.Interop.dll
├── src/
│   ├── InventorFlow.Contracts/          # Models, Interfaces (ICadOperations, IInventorScenarioPlugin)
│   ├── InventorFlow.Core/               # CRUD thư mục, Importer đa định dạng, Validator, Pipeline Orchestrator
│   ├── InventorFlow.Executors/          # Engine thực thi: JsonWorkflow, iLogic, C# Script, .DLL Plugin, External
│   └── InventorFlow.AddIn/              # Ribbon + Dockable WPF UI tích hợp vào Autodesk Inventor
├── samples/                             # Bộ 6 kịch bản mẫu thực tế (.ipt, .iam, .idw, iLogic, C#, Pipeline)
├── installer/                           # 2 file .addin tự chọn .NET theo phiên bản + Script build/cài tự động
└── tests/InventorFlow.Tests/            # Unit tests kiểm thử CRUD, Importer, Template & Orchestrator
```

---

## 2. Phát triển trên Linux vs Build & Chạy trên Windows

- **Trên Fedora Linux:** Bạn có thể viết, chỉnh sửa toàn bộ code C#, kịch bản mẫu và chạy `dotnet test tests/InventorFlow.Tests/InventorFlow.Tests.csproj` (nếu máy cài `dotnet-sdk-8.0`).
- **Trên Windows (có cài Autodesk Inventor + Visual Studio 2022 hoặc .NET 8 SDK):**
  Mở **PowerShell** tại thư mục gốc của project và chạy 1 lệnh duy nhất:

  ```powershell
  powershell -ExecutionPolicy Bypass -File .\installer\build-and-install.ps1
  ```

  Script này sẽ tự động:
  1. Quét toàn bộ các phiên bản **Autodesk Inventor** đang cài trên máy Windows (`2020–2026+`).
  2. Tự chọn target framework đúng (`net48` cho Inventor <= 2024, `net8.0-windows` cho Inventor >= 2025).
  3. Tự truyền đường dẫn `Autodesk.Inventor.Interop.dll` vào quá trình build.
  4. Copy bộ file build + file `.addin` tương ứng vào `%AppData%\Autodesk\Inventor <Năm>\Addins\InventorFlow\`.
  5. Nạp sẵn 6 kịch bản mẫu vào `%AppData%\InventorFlow\Scenarios\`.

  *(Thêm `-AllUsers` nếu muốn cài cho toàn bộ user vào `C:\ProgramData\...`, hoặc `-BuildAll` để build cả 2 bản `net48` và `net8.0-windows`).*

---

## 3. Các định dạng kịch bản hỗ trợ Import

| Đuôi file | Engine | Ghi chú |
| :--- | :--- | :--- |
| `.json` | `JsonWorkflow` | Quy trình nhiều bước trực quan, tự nhận diện loại file `.ipt`/`.iam`/`.idw`, hỗ trợ biến `{PartNumber}`, `{Material}`, `{Thickness}`, `{Revision}`, `{FileDir}`, `{Date}`... |
| `.iLogicVb`, `.vb`, `.txt` | `ILogic` | Gọi thẳng qua iLogic Add-in có sẵn của Inventor (`RunExternalRuleWithArguments`). |
| `.cs`, `.csx` | `CSharpScript` | Viết snippet ngắn hoặc class implement `IInventorScenarioPlugin` gọi trực tiếp 100% Autodesk Inventor API (`Inventor.Application`, `Inventor.Document`). |
| `.dll` | `DllPlugin` | Nạp in-memory mọi class implement `IInventorScenarioPlugin` (không khóa file trên đĩa). |
| `.ps1`, `.bat`, `.cmd`, `.py`, `.exe` | `ExternalProcess` | Chạy kịch bản ngoài và tự truyền biến môi trường `INVENTORFLOW_DOC_PATH`, `INVENTORFLOW_DOC_TYPE`... |
| `.zip` hoặc Thư mục | Tự động | Giải nén/quét hàng loạt và import toàn bộ kịch bản bên trong. |
