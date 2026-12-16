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
├── installer/                           # Bộ cài tối giản 1-click (CaiDat.bat, GoBo.bat)
└── tests/InventorFlow.Tests/            # Unit tests kiểm thử CRUD, Importer, Template & Orchestrator
```

---

## 2. Cài đặt nhanh 1-Click trên Windows

1. Mở thư mục `installer\` và **nhấp đúp chuột** vào `CaiDat.bat` (không cần mở PowerShell hay gõ lệnh).
2. Tệp `CaiDat.bat` sẽ tự động:
   - Tìm hoặc tự cài `.NET 8 SDK` cục bộ (nếu máy chưa có).
   - Quét toàn bộ phiên bản **Autodesk Inventor** đang cài (`2020–2026+`) và tự chọn bản `.NET` phù hợp (`net48` cho Inventor ≤ 2024, `net8.0-windows` cho Inventor ≥ 2025).
   - Tự biên dịch, sinh tệp `.addin` tương ứng và cài vào `%AppData%\Autodesk\Inventor <Năm>\Addins\InventorFlow\`.
   - Nạp sẵn 6 kịch bản mẫu vào `%AppData%\InventorFlow\Scenarios\`.
3. Mở Autodesk Inventor → tab **Tools** → **Tự động hóa** → **Quản lý Kịch bản**.

*(Khi cần gỡ cài đặt, nhấp đúp vào `installer\GoBo.bat`. Tùy chọn dòng lệnh nâng cao: `CaiDat.bat --all-users` cài cho mọi user; `CaiDat.bat --check` kiểm tra môi trường không ghi file.)*

- **Phát triển / Chạy test thủ công:** Chạy `dotnet test tests/InventorFlow.Tests/InventorFlow.Tests.csproj`.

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

Xem hướng dẫn chi tiết cách viết cho cả 5 loại kịch bản (kèm bảng 20 `ActionType`, biến hệ thống `{...}`, biến môi trường và ví dụ) tại [docs/HUONG_DAN_VIET_KICH_BAN.md](docs/HUONG_DAN_VIET_KICH_BAN.md).
