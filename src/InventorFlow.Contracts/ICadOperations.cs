using System.Collections.Generic;

namespace InventorFlow.Contracts
{
    /// <summary>
    /// Abstraction over Autodesk Inventor document operations so workflows can run and be unit-tested cleanly.
    /// </summary>
    public interface ICadOperations
    {
        DocumentInfo GetDocumentInfo();
        string GetIProperty(string propertySetName, string propertyName);
        void SetIProperty(string propertySetName, string propertyName, string value);
        string GetParameter(string parameterName);
        void SetParameter(string parameterName, string expressionOrValue);
        void RebuildAndUpdate();
        void SaveDocument();

        // Part (.ipt) operations
        void ExportStep(string outputPath);
        void ExportIges(string outputPath);
        void ExportStl(string outputPath);
        bool ExportFlatPatternDxf(string outputPath, bool onlyIfSheetMetal);

        // Drawing (.idw / .dwg) operations
        void ExportPdf(string outputPath, bool allSheets);
        void ExportDwg(string outputPath, string iniConfigPath);
        void UpdateDrawingSheets();
        void ReplaceTitleBlock(string titleBlockName);

        // Assembly (.iam) operations
        void ExportBomCsv(string outputPath, string bomViewType, bool includePhantom);
        int SyncAssemblyIPropertiesToChildren(IList<string> propertyNames);
        int SetComponentSuppression(string namePattern, bool suppress);

        // Quality & Presentation (.ipn) operations
        IList<string> RunHealthCheck();
        void ExportPresentationImage(string outputPath, int width, int height);
    }
}
