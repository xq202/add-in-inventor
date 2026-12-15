using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using InventorFlow.Contracts;
using Inv = Inventor;

namespace InventorFlow.Executors
{
    /// <summary>
    /// Implements ICadOperations using Autodesk Inventor COM API.
    /// </summary>
    public class InventorCadOperations : ICadOperations
    {
        private const string SheetMetalSubTypeId = "{9C464203-9BAE-11D3-8FAD-0080C732ACAF}";
        private const string StepTranslatorId = "{90AF7F40-0C01-11D5-8E83-0010B541CD80}";
        private const string IgesTranslatorId = "{90AF7F44-0C01-11D5-8E83-0010B541CD80}";
        private const string StlTranslatorId = "{533E9A98-FC3B-11D4-8E7E-0010B541CD80}";
        private const string PdfTranslatorId = "{0AC6FD96-2F4D-42CE-8BE0-8AEA580399E4}";
        private const string DwgTranslatorId = "{C24E3AC2-122E-11D5-8E91-0010B541CD80}";

        private readonly Inv.Application _app;
        private readonly Inv.Document _doc;

        public InventorCadOperations(Inv.Application app, Inv.Document doc)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        }

        public DocumentInfo GetDocumentInfo()
        {
            DocumentKind kind = MapDocumentKind(_doc);
            bool isSheetMetal = false;
            string material = string.Empty;
            double thicknessMm = 0;

            if (kind == DocumentKind.Part)
            {
                Inv.PartDocument partDoc = _doc as Inv.PartDocument;
                if (partDoc != null)
                {
                    isSheetMetal = string.Equals(partDoc.SubType, SheetMetalSubTypeId, StringComparison.OrdinalIgnoreCase);
                    try
                    {
                        if (partDoc.ComponentDefinition != null && partDoc.ComponentDefinition.Material != null)
                        {
                            material = partDoc.ComponentDefinition.Material.Name ?? string.Empty;
                        }
                    }
                    catch
                    {
                        // Ignore material lookup issues on legacy/unassigned parts.
                    }

                    if (isSheetMetal)
                    {
                        try
                        {
                            Inv.SheetMetalComponentDefinition smDef = partDoc.ComponentDefinition as Inv.SheetMetalComponentDefinition;
                            if (smDef != null && smDef.Thickness != null)
                            {
                                // Inventor internal length unit is centimeters -> convert to millimeters.
                                thicknessMm = Convert.ToDouble(smDef.Thickness.Value, CultureInfo.InvariantCulture) * 10.0;
                            }
                        }
                        catch
                        {
                            thicknessMm = 0;
                        }
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(material))
            {
                material = GetIProperty("DesignTracking", "Material");
            }

            return new DocumentInfo
            {
                FilePath = _doc.FullFileName ?? string.Empty,
                DisplayName = _doc.DisplayName ?? string.Empty,
                DocumentKind = kind,
                IsSheetMetal = isSheetMetal,
                PartNumber = GetIProperty("DesignTracking", "Part Number"),
                Material = material ?? string.Empty,
                Revision = GetIProperty("Summary", "Revision Number"),
                Project = GetIProperty("DesignTracking", "Project"),
                ThicknessMm = thicknessMm
            };
        }

        public string GetIProperty(string propertySetName, string propertyName)
        {
            try
            {
                Inv.PropertySet propSet = ResolvePropertySet(_doc, propertySetName);
                if (propSet == null)
                {
                    return string.Empty;
                }

                Inv.Property prop = FindProperty(propSet, propertyName);
                return prop != null && prop.Value != null ? Convert.ToString(prop.Value, CultureInfo.InvariantCulture) : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        public void SetIProperty(string propertySetName, string propertyName, string value)
        {
            Inv.PropertySet propSet = ResolvePropertySet(_doc, propertySetName);
            if (propSet == null)
            {
                throw new InvalidOperationException("Không tìm thấy nhóm thuộc tính (PropertySet): " + propertySetName);
            }

            Inv.Property prop = FindProperty(propSet, propertyName);
            if (prop != null)
            {
                prop.Value = value ?? string.Empty;
                return;
            }

            // Custom property set supports creating new properties dynamically.
            propSet.Add(value ?? string.Empty, propertyName);
        }

        public string GetParameter(string parameterName)
        {
            Inv.Parameters parameters = GetParametersCollection(_doc);
            if (parameters == null)
            {
                return string.Empty;
            }

            foreach (Inv.Parameter param in parameters)
            {
                if (string.Equals(param.Name, parameterName, StringComparison.OrdinalIgnoreCase))
                {
                    return param.Expression ?? string.Empty;
                }
            }

            return string.Empty;
        }

        public void SetParameter(string parameterName, string expressionOrValue)
        {
            Inv.Parameters parameters = GetParametersCollection(_doc);
            if (parameters == null)
            {
                throw new InvalidOperationException("Loại tài liệu hiện tại không hỗ trợ tham số mô hình (Parameters).");
            }

            foreach (Inv.Parameter param in parameters)
            {
                if (string.Equals(param.Name, parameterName, StringComparison.OrdinalIgnoreCase))
                {
                    param.Expression = expressionOrValue;
                    return;
                }
            }

            throw new KeyNotFoundException("Không tìm thấy tham số: " + parameterName);
        }

        public void RebuildAndUpdate()
        {
            if (_doc is Inv.PartDocument partDoc)
            {
                partDoc.Rebuild2(true);
            }
            else if (_doc is Inv.AssemblyDocument asmDoc)
            {
                asmDoc.Rebuild2(true);
            }
            else
            {
                _doc.Update2(true);
            }
        }

        public void SaveDocument()
        {
            if (string.IsNullOrWhiteSpace(_doc.FullFileName))
            {
                throw new InvalidOperationException("Tài liệu chưa từng được lưu xuống đĩa; không thể tự động lưu.");
            }

            _doc.Save2(true);
        }

        public void ExportStep(string outputPath)
        {
            RunTranslatorExport(StepTranslatorId, outputPath, null);
        }

        public void ExportIges(string outputPath)
        {
            RunTranslatorExport(IgesTranslatorId, outputPath, null);
        }

        public void ExportStl(string outputPath)
        {
            RunTranslatorExport(StlTranslatorId, outputPath, null);
        }

        public bool ExportFlatPatternDxf(string outputPath, bool onlyIfSheetMetal)
        {
            Inv.PartDocument partDoc = _doc as Inv.PartDocument;
            if (partDoc == null)
            {
                if (onlyIfSheetMetal)
                {
                    return false;
                }
                throw new InvalidOperationException("Xuất Flat Pattern DXF chỉ áp dụng cho tệp Chi tiết (.ipt).");
            }

            bool isSheetMetal = string.Equals(partDoc.SubType, SheetMetalSubTypeId, StringComparison.OrdinalIgnoreCase);
            if (!isSheetMetal)
            {
                if (onlyIfSheetMetal)
                {
                    return false;
                }
                throw new InvalidOperationException("Tệp .ipt hiện tại không phải là chi tiết kim loại tấm (Sheet Metal).");
            }

            EnsureParentDirectory(outputPath);
            Inv.SheetMetalComponentDefinition smDef = (Inv.SheetMetalComponentDefinition)partDoc.ComponentDefinition;
            if (!smDef.HasFlatPattern)
            {
                smDef.Unfold();
            }

            string format = "FLAT PATTERN DXF?AcadVersion=2018&OuterProfileLayer=IV_OUTER_PROFILE&InteriorProfilesLayer=IV_INTERIOR_PROFILES";
            smDef.DataIO.WriteDataToFile(format, outputPath);
            return true;
        }

        public void ExportPdf(string outputPath, bool allSheets)
        {
            RunTranslatorExport(PdfTranslatorId, outputPath, (options, context) =>
            {
                if (options != null)
                {
                    options.Value["All_Color_AS_Black"] = 0;
                    options.Value["Sheet_Range"] = allSheets
                        ? Inv.PrintRangeEnum.kPrintAllSheets
                        : Inv.PrintRangeEnum.kPrintCurrentSheet;
                }
            });
        }

        public void ExportDwg(string outputPath, string iniConfigPath)
        {
            RunTranslatorExport(DwgTranslatorId, outputPath, (options, context) =>
            {
                if (options != null && !string.IsNullOrWhiteSpace(iniConfigPath) && File.Exists(iniConfigPath))
                {
                    options.Value["Export_Acad_IniFile"] = iniConfigPath;
                }
            });
        }

        public void UpdateDrawingSheets()
        {
            Inv.DrawingDocument drawingDoc = _doc as Inv.DrawingDocument;
            if (drawingDoc == null)
            {
                throw new InvalidOperationException("Cập nhật trang bản vẽ chỉ áp dụng cho tệp Bản vẽ (.idw/.dwg).");
            }

            drawingDoc.Update2(true);
            foreach (Inv.Sheet sheet in drawingDoc.Sheets)
            {
                sheet.Update();
            }
        }

        public void ReplaceTitleBlock(string titleBlockName)
        {
            Inv.DrawingDocument drawingDoc = _doc as Inv.DrawingDocument;
            if (drawingDoc == null)
            {
                throw new InvalidOperationException("Thay khung tên chỉ áp dụng cho tệp Bản vẽ (.idw/.dwg).");
            }

            Inv.TitleBlockDefinition targetDef = null;
            foreach (Inv.TitleBlockDefinition def in drawingDoc.TitleBlockDefinitions)
            {
                if (string.Equals(def.Name, titleBlockName, StringComparison.OrdinalIgnoreCase))
                {
                    targetDef = def;
                    break;
                }
            }

            if (targetDef == null)
            {
                throw new KeyNotFoundException("Không tìm thấy mẫu khung tên trong bản vẽ: " + titleBlockName);
            }

            foreach (Inv.Sheet sheet in drawingDoc.Sheets)
            {
                if (sheet.TitleBlock != null)
                {
                    sheet.TitleBlock.Delete();
                }
                sheet.AddTitleBlock(targetDef);
            }
        }

        public void ExportBomCsv(string outputPath, string bomViewType, bool includePhantom)
        {
            Inv.AssemblyDocument asmDoc = _doc as Inv.AssemblyDocument;
            if (asmDoc == null)
            {
                throw new InvalidOperationException("Xuất BOM CSV chỉ áp dụng cho tệp Cụm lắp ráp (.iam).");
            }

            EnsureParentDirectory(outputPath);

            Inv.BOM bom = asmDoc.ComponentDefinition.BOM;
            bool usePartsOnly = string.Equals(bomViewType, "PartsOnly", StringComparison.OrdinalIgnoreCase);

            if (usePartsOnly)
            {
                bom.PartsOnlyViewEnabled = true;
            }
            else
            {
                bom.StructuredViewEnabled = true;
                bom.StructuredViewFirstLevelOnly = false;
            }

            string targetViewName = usePartsOnly ? "Parts Only" : "Structured";
            Inv.BOMView targetView = null;
            foreach (Inv.BOMView view in bom.BOMViews)
            {
                if (string.Equals(view.ViewType.ToString(), targetViewName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(view.Name, targetViewName, StringComparison.OrdinalIgnoreCase))
                {
                    targetView = view;
                    break;
                }
            }

            if (targetView == null && bom.BOMViews.Count > 0)
            {
                targetView = bom.BOMViews[1];
            }

            if (targetView == null)
            {
                throw new InvalidOperationException("Không tìm thấy bảng BOMView trong cụm lắp ráp.");
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("ItemNumber,PartNumber,Description,Material,Quantity,BOMStructure");
            AppendBomRowsCsv(targetView.BOMRows, includePhantom, sb);

            File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        public int SyncAssemblyIPropertiesToChildren(IList<string> propertyNames)
        {
            Inv.AssemblyDocument asmDoc = _doc as Inv.AssemblyDocument;
            if (asmDoc == null)
            {
                throw new InvalidOperationException("Đồng bộ iProperties cha-con chỉ áp dụng cho tệp Cụm lắp ráp (.iam).");
            }

            if (propertyNames == null || propertyNames.Count == 0)
            {
                return 0;
            }

            Dictionary<string, string> parentValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < propertyNames.Count; i++)
            {
                string propName = propertyNames[i];
                parentValues[propName] = FindPropertyAcrossStandardSets(_doc, propName);
            }

            int updatedDocs = 0;
            foreach (Inv.Document refDoc in asmDoc.AllReferencedDocuments)
            {
                if (refDoc == null || !refDoc.IsModifiable)
                {
                    continue;
                }

                bool modifiedAny = false;
                foreach (KeyValuePair<string, string> kvp in parentValues)
                {
                    if (TrySetPropertyAcrossSets(refDoc, kvp.Key, kvp.Value))
                    {
                        modifiedAny = true;
                    }
                }

                if (modifiedAny)
                {
                    updatedDocs++;
                }
            }

            return updatedDocs;
        }

        public int SetComponentSuppression(string namePattern, bool suppress)
        {
            Inv.AssemblyDocument asmDoc = _doc as Inv.AssemblyDocument;
            if (asmDoc == null)
            {
                throw new InvalidOperationException("Ẩn/hiện chi tiết con (Suppress) chỉ áp dụng cho tệp Cụm lắp ráp (.iam).");
            }

            int affected = 0;
            foreach (Inv.ComponentOccurrence occ in asmDoc.ComponentDefinition.Occurrences)
            {
                if (occ.Name != null && occ.Name.IndexOf(namePattern, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (suppress && !occ.Suppressed)
                    {
                        occ.Suppress(true);
                        affected++;
                    }
                    else if (!suppress && occ.Suppressed)
                    {
                        occ.Unsuppress();
                        affected++;
                    }
                }
            }

            return affected;
        }

        public IList<string> RunHealthCheck()
        {
            List<string> issues = new List<string>();
            DocumentKind kind = MapDocumentKind(_doc);

            if (kind == DocumentKind.Part)
            {
                Inv.PartDocument partDoc = (Inv.PartDocument)_doc;
                foreach (Inv.PartFeature feature in partDoc.ComponentDefinition.Features)
                {
                    if (feature.HealthStatus != Inv.HealthStatusEnum.kUpToDateHealth)
                    {
                        issues.Add("Tính năng (Feature) '" + feature.Name + "' đang lỗi trạng thái: " + feature.HealthStatus);
                    }
                }

                string mat = GetIProperty("DesignTracking", "Material");
                if (string.IsNullOrWhiteSpace(mat) || string.Equals(mat, "Generic", StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add("Chưa gán vật liệu hoặc đang để mặc định 'Generic'.");
                }
            }
            else if (kind == DocumentKind.Assembly)
            {
                Inv.AssemblyDocument asmDoc = (Inv.AssemblyDocument)_doc;
                foreach (Inv.AssemblyConstraint constraint in asmDoc.ComponentDefinition.Constraints)
                {
                    if (constraint.HealthStatus != Inv.HealthStatusEnum.kUpToDateHealth)
                    {
                        issues.Add("Ràng buộc lắp ráp '" + constraint.Name + "' đang bị lỗi: " + constraint.HealthStatus);
                    }
                }
            }
            else if (kind == DocumentKind.Drawing)
            {
                Inv.DrawingDocument drawingDoc = (Inv.DrawingDocument)_doc;
                foreach (Inv.Sheet sheet in drawingDoc.Sheets)
                {
                    foreach (Inv.DrawingView view in sheet.DrawingViews)
                    {
                        if (!view.IsUpdateComplete)
                        {
                            issues.Add("Hình chiếu '" + view.Name + "' trên trang '" + sheet.Name + "' chưa được cập nhật.");
                        }
                    }
                }
            }

            return issues;
        }

        public void ExportPresentationImage(string outputPath, int width, int height)
        {
            EnsureParentDirectory(outputPath);
            Inv.View view = _app.ActiveView;
            if (view == null)
            {
                throw new InvalidOperationException("Không có khung nhìn (View) nào đang kích hoạt để chụp ảnh.");
            }

            view.SaveAsBitmap(outputPath, width, height);
        }

        private void RunTranslatorExport(
            string translatorClientId,
            string outputPath,
            Action<Inv.NameValueMap, Inv.TranslationContext> configureOptions)
        {
            EnsureParentDirectory(outputPath);

            Inv.ApplicationAddIn addIn = _app.ApplicationAddIns.ItemById[translatorClientId];
            if (addIn == null)
            {
                throw new InvalidOperationException("Không tìm thấy bộ chuyển đổi định dạng của Inventor: " + translatorClientId);
            }

            if (!addIn.Activated)
            {
                addIn.Activate();
            }

            Inv.TranslatorAddIn translator = addIn as Inv.TranslatorAddIn;
            if (translator == null)
            {
                throw new InvalidOperationException("Add-in không phải là TranslatorAddIn hợp lệ: " + translatorClientId);
            }

            Inv.TranslationContext context = _app.TransientObjects.CreateTranslationContext();
            context.Type = Inv.IOMechanismEnum.kFileBrowseIOMechanism;
            Inv.NameValueMap options = _app.TransientObjects.CreateNameValueMap();
            Inv.DataMedium dataMedium = _app.TransientObjects.CreateDataMedium();
            dataMedium.FileName = outputPath;

            if (translator.HasSaveCopyAsOptions[_doc, context, options])
            {
                configureOptions?.Invoke(options, context);
            }

            translator.SaveCopyAs(_doc, context, options, dataMedium);
        }

        private static DocumentKind MapDocumentKind(Inv.Document doc)
        {
            switch (doc.DocumentType)
            {
                case Inv.DocumentTypeEnum.kPartDocumentObject:
                    return DocumentKind.Part;
                case Inv.DocumentTypeEnum.kAssemblyDocumentObject:
                    return DocumentKind.Assembly;
                case Inv.DocumentTypeEnum.kDrawingDocumentObject:
                    return DocumentKind.Drawing;
                case Inv.DocumentTypeEnum.kPresentationDocumentObject:
                    return DocumentKind.Presentation;
                default:
                    return DocumentKind.Unknown;
            }
        }

        private static Inv.Parameters GetParametersCollection(Inv.Document doc)
        {
            if (doc is Inv.PartDocument partDoc)
            {
                return partDoc.ComponentDefinition.Parameters;
            }

            if (doc is Inv.AssemblyDocument asmDoc)
            {
                return asmDoc.ComponentDefinition.Parameters;
            }

            return null;
        }

        private static Inv.PropertySet ResolvePropertySet(Inv.Document doc, string friendlyName)
        {
            string actualName;
            string key = (friendlyName ?? "Custom").Trim();
            if (string.Equals(key, "Summary", StringComparison.OrdinalIgnoreCase))
            {
                actualName = "Inventor Summary Information";
            }
            else if (string.Equals(key, "DocumentSummary", StringComparison.OrdinalIgnoreCase))
            {
                actualName = "Inventor Document Summary Information";
            }
            else if (string.Equals(key, "DesignTracking", StringComparison.OrdinalIgnoreCase))
            {
                actualName = "Design Tracking Properties";
            }
            else if (string.Equals(key, "Custom", StringComparison.OrdinalIgnoreCase))
            {
                actualName = "Inventor User Defined Properties";
            }
            else
            {
                actualName = key;
            }

            foreach (Inv.PropertySet ps in doc.PropertySets)
            {
                if (string.Equals(ps.Name, actualName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ps.DisplayName, actualName, StringComparison.OrdinalIgnoreCase))
                {
                    return ps;
                }
            }

            return null;
        }

        private static Inv.Property FindProperty(Inv.PropertySet propSet, string propName)
        {
            foreach (Inv.Property prop in propSet)
            {
                if (string.Equals(prop.Name, propName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(prop.DisplayName, propName, StringComparison.OrdinalIgnoreCase))
                {
                    return prop;
                }
            }

            return null;
        }

        private static string FindPropertyAcrossStandardSets(Inv.Document doc, string propName)
        {
            string[] sets = new[]
            {
                "Design Tracking Properties",
                "Inventor Summary Information",
                "Inventor Document Summary Information",
                "Inventor User Defined Properties"
            };

            for (int i = 0; i < sets.Length; i++)
            {
                Inv.PropertySet ps = ResolvePropertySet(doc, sets[i]);
                if (ps == null)
                {
                    continue;
                }

                Inv.Property prop = FindProperty(ps, propName);
                if (prop != null && prop.Value != null)
                {
                    return Convert.ToString(prop.Value, CultureInfo.InvariantCulture);
                }
            }

            return string.Empty;
        }

        private static bool TrySetPropertyAcrossSets(Inv.Document doc, string propName, string value)
        {
            string[] sets = new[]
            {
                "Design Tracking Properties",
                "Inventor Summary Information",
                "Inventor Document Summary Information",
                "Inventor User Defined Properties"
            };

            for (int i = 0; i < sets.Length; i++)
            {
                Inv.PropertySet ps = ResolvePropertySet(doc, sets[i]);
                if (ps == null)
                {
                    continue;
                }

                Inv.Property prop = FindProperty(ps, propName);
                if (prop != null)
                {
                    prop.Value = value ?? string.Empty;
                    return true;
                }
            }

            Inv.PropertySet custom = ResolvePropertySet(doc, "Custom");
            if (custom != null)
            {
                custom.Add(value ?? string.Empty, propName);
                return true;
            }

            return false;
        }

        private static void AppendBomRowsCsv(Inv.BOMRowsEnumerator rows, bool includePhantom, StringBuilder sb)
        {
            if (rows == null)
            {
                return;
            }

            foreach (Inv.BOMRow row in rows)
            {
                string structure = row.BOMStructure.ToString();
                if (!includePhantom && string.Equals(structure, "kPhantomBOMStructure", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string partNumber = string.Empty;
                string description = string.Empty;
                string material = string.Empty;

                if (row.ComponentDefinitions != null && row.ComponentDefinitions.Count > 0)
                {
                    Inv.ComponentDefinition compDef = row.ComponentDefinitions[1];
                    Inv.Document compDoc = compDef.Document as Inv.Document;
                    if (compDoc != null)
                    {
                        partNumber = FindPropertyAcrossStandardSets(compDoc, "Part Number");
                        description = FindPropertyAcrossStandardSets(compDoc, "Description");
                        material = FindPropertyAcrossStandardSets(compDoc, "Material");
                    }
                }

                sb.Append(CsvEscape(row.ItemNumber)).Append(',');
                sb.Append(CsvEscape(partNumber)).Append(',');
                sb.Append(CsvEscape(description)).Append(',');
                sb.Append(CsvEscape(material)).Append(',');
                sb.Append(CsvEscape(row.TotalQuantity.ToString(CultureInfo.InvariantCulture))).Append(',');
                sb.AppendLine(CsvEscape(structure));

                if (row.ChildRows != null && row.ChildRows.Count > 0)
                {
                    AppendBomRowsCsv(row.ChildRows, includePhantom, sb);
                }
            }
        }

        private static string CsvEscape(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return "\"\"";
            }

            return "\"" + raw.Replace("\"", "\"\"") + "\"";
        }

        private static void EnsureParentDirectory(string filePath)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }
    }
}
