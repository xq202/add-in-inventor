using System;
using System.Collections.Generic;
using InventorFlow.Contracts;

namespace InventorFlow.Tests
{
    public class FakeCadOperations : ICadOperations
    {
        public DocumentInfo Info { get; set; } = new DocumentInfo();
        public List<string> CallLog { get; } = new List<string>();
        public Dictionary<string, string> Properties { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Parameters { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<string> HealthIssues { get; } = new List<string>();
        public bool ThrowOnExportStep { get; set; }

        public DocumentInfo GetDocumentInfo()
        {
            return Info;
        }

        public string GetIProperty(string propertySetName, string propertyName)
        {
            string val;
            return Properties.TryGetValue(propertySetName + "." + propertyName, out val) ? val : string.Empty;
        }

        public void SetIProperty(string propertySetName, string propertyName, string value)
        {
            Properties[propertySetName + "." + propertyName] = value;
            CallLog.Add("SetIProperty:" + propertySetName + "." + propertyName + "=" + value);
        }

        public string GetParameter(string parameterName)
        {
            string val;
            return Parameters.TryGetValue(parameterName, out val) ? val : string.Empty;
        }

        public void SetParameter(string parameterName, string expressionOrValue)
        {
            Parameters[parameterName] = expressionOrValue;
            CallLog.Add("SetParameter:" + parameterName + "=" + expressionOrValue);
        }

        public void RebuildAndUpdate()
        {
            CallLog.Add("RebuildAndUpdate");
        }

        public void SaveDocument()
        {
            CallLog.Add("SaveDocument");
        }

        public void ExportStep(string outputPath)
        {
            if (ThrowOnExportStep)
            {
                throw new InvalidOperationException("Simulated STEP export error.");
            }

            CallLog.Add("ExportStep:" + outputPath);
        }

        public void ExportIges(string outputPath)
        {
            CallLog.Add("ExportIges:" + outputPath);
        }

        public void ExportStl(string outputPath)
        {
            CallLog.Add("ExportStl:" + outputPath);
        }

        public bool ExportFlatPatternDxf(string outputPath, bool onlyIfSheetMetal)
        {
            if (onlyIfSheetMetal && !Info.IsSheetMetal)
            {
                CallLog.Add("SkipDxf");
                return false;
            }

            CallLog.Add("ExportFlatPatternDxf:" + outputPath);
            return true;
        }

        public void ExportPdf(string outputPath, bool allSheets)
        {
            CallLog.Add("ExportPdf:" + outputPath);
        }

        public void ExportDwg(string outputPath, string iniConfigPath)
        {
            CallLog.Add("ExportDwg:" + outputPath);
        }

        public void UpdateDrawingSheets()
        {
            CallLog.Add("UpdateDrawingSheets");
        }

        public void ReplaceTitleBlock(string titleBlockName)
        {
            CallLog.Add("ReplaceTitleBlock:" + titleBlockName);
        }

        public void ExportBomCsv(string outputPath, string bomViewType, bool includePhantom)
        {
            CallLog.Add("ExportBomCsv:" + outputPath);
        }

        public int SyncAssemblyIPropertiesToChildren(IList<string> propertyNames)
        {
            CallLog.Add("SyncAssemblyIPropertiesToChildren:" + string.Join(",", propertyNames));
            return 3;
        }

        public int SetComponentSuppression(string namePattern, bool suppress)
        {
            CallLog.Add("SetComponentSuppression:" + namePattern + ":" + suppress);
            return 2;
        }

        public IList<string> RunHealthCheck()
        {
            CallLog.Add("RunHealthCheck");
            return HealthIssues;
        }

        public void ExportPresentationImage(string outputPath, int width, int height)
        {
            CallLog.Add("ExportPresentationImage:" + outputPath);
        }
    }
}
