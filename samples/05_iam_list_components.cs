using System;
using System.Collections.Generic;
using Inventor;
using InventorFlow.Contracts;

namespace InventorFlow.SampleScripts
{
    /// <summary>
    /// Mã nguồn C# mẫu gọi trực tiếp Autodesk Inventor API trên Cụm lắp ráp (.iam).
    /// Đếm số lượng chi tiết và thống kê các tệp tham chiếu theo vật liệu vào nhật ký InventorFlow.
    /// </summary>
    public class AssemblyMaterialSummaryPlugin : IInventorScenarioPlugin
    {
        public string Name
        {
            get { return "Thống kê vật liệu cụm lắp ráp (C# API)"; }
        }

        public void Execute(ScenarioExecutionContext context)
        {
            AssemblyDocument asmDoc = context.TargetDocumentObject as AssemblyDocument;
            if (asmDoc == null)
            {
                context.LogWarning(Name, "Kiểm tra tệp", "Tài liệu hiện tại không phải Cụm lắp ráp (.iam); đã bỏ qua.");
                return;
            }

            Dictionary<string, int> byMaterial = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int totalOccurrences = asmDoc.ComponentDefinition.Occurrences.Count;

            foreach (Document refDoc in asmDoc.AllReferencedDocuments)
            {
                if (refDoc == null)
                {
                    continue;
                }

                string mat = "Chưa xác định";
                if (refDoc is PartDocument partDoc && partDoc.ComponentDefinition != null && partDoc.ComponentDefinition.Material != null)
                {
                    mat = partDoc.ComponentDefinition.Material.Name ?? "Chưa xác định";
                }

                int currentCount;
                byMaterial.TryGetValue(mat, out currentCount);
                byMaterial[mat] = currentCount + 1;
            }

            context.LogInfo(Name, "Số chi tiết", "Tổng số cụm/chi tiết cấp 1: " + totalOccurrences);
            foreach (KeyValuePair<string, int> kvp in byMaterial)
            {
                context.LogSuccess(Name, "Thống kê vật liệu", kvp.Key + ": " + kvp.Value + " tệp tham chiếu");
            }
        }
    }
}
