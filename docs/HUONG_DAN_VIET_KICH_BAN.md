# Hướng dẫn viết kịch bản cho InventorFlow

Tài liệu này hướng dẫn đầy đủ cách tạo, chỉnh sửa và nhập (Import) cả 5 loại kịch bản được **InventorFlow** hỗ trợ trong Autodesk Inventor.

---

## 1. Các loại kịch bản & phần mở rộng hỗ trợ

| Loại kịch bản (`Engine`) | Đuôi tệp nhận diện khi Import | Mục đích sử dụng |
| :--- | :--- | :--- |
| **Quy trình JSON** (`JsonWorkflow`) | `.json` | Chuỗi thao tác CAD không cần viết code (xuất STEP/DXF/PDF/DWG/BOM, gán iProperties, gọi lồng kịch bản con...). |
| **Quy tắc iLogic** (`ILogic`) | `.iLogicVb`, `.vb`, `.txt` | Chạy các rule iLogic quen thuộc bằng engine iLogic tích hợp sẵn của Inventor. |
| **Mã nguồn C#** (`CSharpScript`) | `.cs`, `.csx` | Viết snippet ngắn hoặc class đầy đủ gọi trực tiếp 100% Autodesk Inventor API. |
| **Tiện ích .DLL** (`DllPlugin`) | `.dll` | Nạp thư viện đã biên dịch cài đặt `IInventorScenarioPlugin` (nạp trong bộ nhớ, không khóa tệp). |
| **Tập lệnh ngoài** (`ExternalProcess`) | `.ps1`, `.bat`, `.cmd`, `.py`, `.exe` | Chạy công cụ/script bên ngoài kèm thông tin tài liệu CAD qua biến môi trường. |

Ngoài ra, bạn có thể nhập cả **gói `.zip`** hoặc **cả thư mục** chứa nhiều kịch bản cùng lúc.

---

## 2. Cấu trúc lưu trữ & Metadata (`scenario.meta.json`)

Mỗi kịch bản được lưu tại `%AppData%\InventorFlow\Scenarios\<ten-kich-ban>\` (hoặc thư mục dùng chung do bạn chọn) gồm tệp thực thi chính và tệp `scenario.meta.json`:

```json
{
  "Id": "xuat-step-part",
  "Name": "Xuất STEP chi tiết",
  "Description": "Chuẩn hóa iProperties và xuất file STEP",
  "Category": "Phát hành",
  "Tags": ["step", "ipt"],
  "Engine": "JsonWorkflow",
  "EntryFile": "workflow.json",
  "TargetDocTypes": ["Part"],
  "DefaultScope": "ActiveDocument",
  "Variables": {
    "outputDir": "{FileDir}\\Release"
  },
  "StopOnError": true,
  "Enabled": true
}
```

### Giá trị hợp lệ của `TargetDocTypes` và `DefaultScope`
* **`TargetDocTypes`:** `Any` (Mọi loại), `Part` (`.ipt`), `Assembly` (`.iam`), `Drawing` (`.idw`/`.dwg`), `Presentation` (`.ipn`).
* **`DefaultScope`:**
  * `ActiveDocument` — Chỉ tài liệu đang mở hiện tại.
  * `AllOpenDocuments` — Toàn bộ tài liệu đang mở.
  * `AssemblyChildren` — Cụm lắp ráp đang mở và các chi tiết tham chiếu bên trong.
  * `BatchFolder` — Quét hàng loạt theo thư mục (tự động bỏ qua `OldVersions`).

---

## 3. Biến hệ thống (Template Tokens)

Trong **Quy trình JSON** (các tham số chuỗi, đường dẫn xuất, `LogMessage`, `SetIProperty`, `SetVariable`...), bạn có thể dùng các token sau:

| Token | Ý nghĩa |
| :--- | :--- |
| `{FileName}` | Tên tệp không kèm phần mở rộng (ví dụ `Bracket01`) |
| `{FileNameWithExt}` | Tên tệp đầy đủ (ví dụ `Bracket01.ipt`) |
| `{FileDir}` | Đường dẫn thư mục chứa tệp CAD đang chạy |
| `{FilePath}` | Đường dẫn đầy đủ của tệp CAD |
| `{PartNumber}` | Giá trị iProperty `Part Number` (nếu trống tự lấy `{FileName}`) |
| `{Material}` | Tên vật liệu của chi tiết |
| `{Revision}` | Giá trị iProperty `Revision Number` |
| `{Project}` | Giá trị iProperty `Project` |
| `{Thickness}` | Chiều dày kim loại tấm theo mm (nếu là Sheet Metal, định dạng `0.###`) |
| `{DocType}` | Loại tài liệu (`Part`, `Assembly`, `Drawing`, `Presentation`) |
| `{Date}` | Ngày hiện tại (`yyyy-MM-dd`) |
| `{DateTime}` | Ngày giờ hiện tại (`yyyyMMdd_HHmmss`) |

> **Lưu ý an toàn đường dẫn:** Các token thư mục như `{FileDir}`, `{FilePath}`, `{outputDir}` hoặc tên biến kết thúc bằng `Dir` / `Path` được giữ nguyên dấu `\`; các token dùng cho phần tên tệp (như `{PartNumber}`, `{Material}`) tự động đổi ký tự không hợp lệ thành `_`.

---

## 4. Viết Quy trình JSON (`.json`)

### Cấu trúc chuẩn
```json
{
  "SchemaVersion": "1.0",
  "Description": "Mô tả quy trình",
  "Variables": {
    "outputDir": "{FileDir}\\Release",
    "revision": "R01"
  },
  "Steps": [
    {
      "Order": 1,
      "Name": "Tên bước hiển thị trong nhật ký",
      "ActionType": "ExportStep",
      "Enabled": true,
      "ContinueOnError": false,
      "Parameters": {
        "outputPath": "{outputDir}\\{PartNumber}_{revision}.stp"
      }
    }
  ]
}
```

*(Tùy chọn: Bạn cũng có thể bọc metadata cùng workflow trong một tệp `.json` theo cấu trúc `{ "Metadata": { ... }, "Workflow": { ... } }` để khi Import tự nạp luôn thông số metadata.)*

### Danh sách đầy đủ 20 `ActionType` và tham số

#### A. Hành động chung (mọi loại tệp)
| `ActionType` | Tham số (`Parameters`) | Ghi chú |
| :--- | :--- | :--- |
| `SetVariable` | `name` *(bắt buộc)*, `value` *(bắt buộc)* | Gán hoặc cập nhật biến động trong lúc chạy. |
| `LogMessage` | `message` | Ghi một dòng thông báo vào tab Nhật ký. |
| `SetIProperty` | `set` *(mặc định `"Custom"`)*, `name` *(bắt buộc)*, `value` | `set` hỗ trợ: `"Summary"`, `"DocumentSummary"`, `"DesignTracking"`, `"Custom"` hoặc tên PropertySet gốc. |
| `SetParameter` | `name` *(bắt buộc)*, `value` *(bắt buộc)* | Gán giá trị/biểu thức cho Parameter (ví dụ `"12 mm"`, `"45 deg"`). |
| `Rebuild` | *(không có)* | Dựng lại (Rebuild) và cập nhật mô hình. |
| `Save` | *(không có)* | Lưu tài liệu hiện tại. |
| `HealthCheck` | `failOnIssues` (`"true"`/`"false"`, mặc định `"false"`) | Kiểm tra lỗi mô hình/ràng buộc/view/vật liệu Generic. |
| `RunScenario` | `scenario` *(bắt buộc)* | Gọi lồng kịch bản con theo tên hoặc Id (tối đa **8 cấp** lồng nhau). |

#### B. Chi tiết (`.ipt`)
| `ActionType` | Tham số (`Parameters`) | Ghi chú |
| :--- | :--- | :--- |
| `ExportStep` | `outputPath` *(bắt buộc)* | Xuất mô hình 3D STEP (`.stp` / `.step`). |
| `ExportIges` | `outputPath` *(bắt buộc)* | Xuất mô hình 3D IGES (`.igs` / `.iges`). |
| `ExportStl` | `outputPath` *(bắt buộc)* | Xuất lưới STL (`.stl`). |
| `ExportFlatPatternDxf` | `outputPath` *(bắt buộc)*, `onlyIfSheetMetal` (`"true"`/`"false"`, mặc định `"true"`) | Xuất khai triển kim loại tấm DXF; tự bỏ qua nếu không phải Sheet Metal khi `onlyIfSheetMetal` = `"true"`. |

#### C. Cụm lắp ráp (`.iam`)
| `ActionType` | Tham số (`Parameters`) | Ghi chú |
| :--- | :--- | :--- |
| `ExportBomCsv` | `outputPath` *(bắt buộc)*, `bomViewType` (`"Structured"` hoặc `"Parts Only"`, mặc định `"Structured"`), `includePhantom` (`"true"`/`"false"`, mặc định `"false"`) | Xuất bảng kê vật tư BOM ra tệp CSV UTF-8. |
| `SyncIPropertiesToChildren` | `properties` *(mặc định `"Project,Designer,Revision Number"`)* | Đồng bộ danh sách iProperties (ngăn cách bằng `,` hoặc `;`) từ `.iam` xuống toàn bộ tệp con. |
| `SetComponentSuppression` | `pattern` *(bắt buộc)*, `suppress` (`"true"`/`"false"`, mặc định `"true"`) | Ẩn (`Suppress`) hoặc bật lại các component có tên chứa `pattern`. |

#### D. Bản vẽ (`.idw` / `.dwg`)
| `ActionType` | Tham số (`Parameters`) | Ghi chú |
| :--- | :--- | :--- |
| `ExportPdf` | `outputPath` *(bắt buộc)*, `allSheets` (`"true"`/`"false"`, mặc định `"true"`) | Xuất bản vẽ PDF. |
| `ExportDwg` | `outputPath` *(bắt buộc)*, `iniConfigPath` *(tùy chọn)* | Xuất bản vẽ AutoCAD DWG (có thể trỏ tới file `.ini` cấu hình xuất). |
| `UpdateDrawingSheets` | *(không có)* | Cập nhật toàn bộ sheet của bản vẽ. |
| `ReplaceTitleBlock` | `titleBlockName` *(bắt buộc)* | Thay khung tên (Title Block) trên bản vẽ bằng mẫu có tên tương ứng trong tài liệu. |

#### E. Phân rã (`.ipn`)
| `ActionType` | Tham số (`Parameters`) | Ghi chú |
| :--- | :--- | :--- |
| `ExportPresentationImage` | `outputPath` *(bắt buộc)*, `width` *(mặc định `"1920"`)*, `height` *(mặc định `"1080"`)* | Xuất ảnh PNG/JPG độ phân giải tùy chọn. |

> Tham khảo thêm các tệp mẫu có sẵn trong thư mục `samples/`:
> `01_ipt_sheetmetal_dxf_step.json`, `02_iam_bom_and_sync_iprops.json`, `03_idw_publish_pdf_dwg.json`, `06_multi_pipeline_release.json`.

---

## 5. Viết Quy tắc iLogic (`.iLogicVb` / `.vb` / `.txt`)

Quy tắc iLogic được chạy qua iLogic Add-in tích hợp sẵn của Inventor bằng `RunExternalRuleWithArguments`.

* Dùng đầy đủ cú pháp iLogic chuẩn (`ThisDoc.Document`, `iProperties`, `Parameter`, `Logger`...).
* Các biến khai báo trong `Variables` của kịch bản sẽ được truyền qua `RuleArguments`:

```vb
Dim outDir As String = ""
If RuleArguments.Exists("outputDir") Then
    outDir = CStr(RuleArguments("outputDir"))
End If

Dim doc As PartDocument = TryCast(ThisDoc.Document, PartDocument)
If doc Is Nothing Then Return

iProperties.Value("Custom", "CheckedBy") = Environment.UserName
```

> Xem mẫu thực tế: `samples/04_ipt_health_check.iLogicVb`.

---

## 6. Viết Mã nguồn C# (`.cs` / `.csx`)

InventorFlow biên dịch trực tiếp tệp C# (bằng Roslyn trên Inventor 2025+ / `.NET 8`, hoặc `CSharpCodeProvider` trên Inventor ≤ 2024 / `.NET Framework 4.8`). Bạn có **2 cách viết**:

### Cách 1: Viết snippet ngắn gọn (không cần khai báo class)
Nếu tệp **không** chứa từ khóa `IInventorScenarioPlugin`, InventorFlow tự bọc đoạn mã vào một plugin và cung cấp sẵn các biến:
* `app` (`Inventor.Application`)
* `doc` (`Inventor.Document`)
* `cad` (`ICadOperations`)
* `context` (`ScenarioExecutionContext`)

```csharp
if (doc == null) return;

context.LogInfo("Kiểm tra nhanh", "Tài liệu", "Đang xử lý: " + doc.DisplayName);
cad.SetIProperty("Custom", "ProcessedDate", DateTime.Now.ToString("yyyy-MM-dd"));
cad.SaveDocument();
context.LogSuccess("Kiểm tra nhanh", "Hoàn tất", "Đã lưu xong.");
```

### Cách 2: Viết class đầy đủ triển khai `IInventorScenarioPlugin`
```csharp
using System;
using Inventor;
using InventorFlow.Contracts;

namespace MyCompany.InventorScripts
{
    public class CustomPartPlugin : IInventorScenarioPlugin
    {
        public string Name => "Chuẩn hóa chi tiết";

        public void Execute(ScenarioExecutionContext context)
        {
            PartDocument partDoc = context.TargetDocumentObject as PartDocument;
            if (partDoc == null)
            {
                context.LogWarning(Name, "Bỏ qua", "Không phải tệp .ipt");
                return;
            }

            context.CadOperations.RebuildAndUpdate();
            context.LogSuccess(Name, "Rebuild", "Đã cập nhật: " + partDoc.DisplayName);
        }
    }
}
```

> **Lưu ý nếu dùng cho cả Inventor 2024 trở xuống:** Trên `.NET Framework 4.8`, trình biên dịch mặc định là C# 5 (`CSharpCodeProvider`), nên hãy viết thuộc tính dạng `get { return "..."; }` thay vì `=>` nếu muốn tương thích cả bản Inventor cũ. Xem mẫu tại `samples/05_iam_list_components.cs`.

---

## 7. Viết Tiện ích `.DLL` (`.dll`)

1. Tạo một **Class Library** trong Visual Studio / .NET SDK:
   * Chọn `net8.0-windows` nếu chạy trên Inventor 2025+.
   * Chọn `net48` nếu chạy trên Inventor 2024 trở xuống (hoặc multi-target `net48;net8.0-windows`).
2. Thêm tham chiếu tới `InventorFlow.Contracts.dll` (và `Autodesk.Inventor.Interop.dll` nếu gọi COM API trực tiếp, đặt `CopyLocal = false` / `Private = false`).
3. Tạo class `public` có constructor không tham số triển khai `InventorFlow.Contracts.IInventorScenarioPlugin`.
4. Biên dịch lấy tệp `.dll` và Import vào InventorFlow. Các tệp `.dll` phụ thuộc đặt cùng thư mục kịch bản sẽ được nạp tự động trong bộ nhớ (không gây khóa tệp).

---

## 8. Viết Tập lệnh ngoài (`.ps1`, `.bat`, `.cmd`, `.py`, `.exe`)

Kịch bản ngoài chạy với thư mục làm việc (`WorkingDirectory`) là thư mục chứa kịch bản. InventorFlow tự động truyền thông tin sang tiến trình con qua các biến môi trường:

| Biến môi trường | Nội dung |
| :--- | :--- |
| `INVENTORFLOW_DOC_PATH` | Đường dẫn tệp CAD đang xử lý |
| `INVENTORFLOW_DOC_TYPE` | `Part`, `Assembly`, `Drawing`, `Presentation` |
| `INVENTORFLOW_PART_NUMBER` | Giá trị `Part Number` |
| `INVENTORFLOW_MATERIAL` | Vật liệu |
| `INVENTORFLOW_SCENARIO_DIR` | Thư mục của kịch bản hiện tại |
| `INVENTORFLOW_DRY_RUN` | `"true"` hoặc `"false"` |
| `INVENTORFLOW_VAR_<TEN_BIEN>` | Giá trị của từng biến trong `Variables` |

Ví dụ PowerShell (`.ps1`):
```powershell
$docPath = $env:INVENTORFLOW_DOC_PATH
$partNo  = $env:INVENTORFLOW_PART_NUMBER
Write-Output "Đã nhận tệp: $docPath (PartNumber: $partNo)"
```

* Kết quả in ra `stdout` sẽ hiển thị trong tab **Nhật ký**.
* Mã thoát khác `0` sẽ được ghi nhận là thất bại.

---

## 9. Quy trình khuyên dùng khi tạo kịch bản mới

1. Trong tab **Kịch bản & Chạy** hoặc **Trình biên tập**, tạo mới hoặc Import tệp kịch bản mẫu gần nhất để chỉnh sửa.
2. Luôn bật **Chạy thử (Dry-Run)** lần đầu để kiểm tra đường dẫn đầu ra và thứ tự bước trong tab **Nhật ký** trước khi ghi đè hoặc xuất tệp thật.
3. Khi chạy chế độ **Hàng loạt thư mục (`BatchFolder`)**, thử trước trên một thư mục bản sao nhỏ; thư mục `OldVersions` của Inventor sẽ luôn được bỏ qua tự động.
