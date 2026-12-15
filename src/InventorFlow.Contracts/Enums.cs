using System;
using System.Collections.Generic;
using System.IO;

namespace InventorFlow.Contracts
{
    public enum DocumentKind
    {
        Any = 0,
        Part = 1,
        Assembly = 2,
        Drawing = 3,
        Presentation = 4,
        Unknown = 5
    }

    public enum ScenarioEngineType
    {
        JsonWorkflow = 0,
        ILogic = 1,
        CSharpScript = 2,
        DllPlugin = 3,
        ExternalProcess = 4
    }

    public enum ExecutionScope
    {
        ActiveDocument = 0,
        AllOpenDocuments = 1,
        BatchFolder = 2,
        AssemblyChildren = 3
    }

    public enum LogSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2,
        Success = 3
    }

    /// <summary>
    /// Helper extensions for mapping Inventor file extensions and filtering DocumentKind values.
    /// </summary>
    public static class DocumentKindExtensions
    {
        public static DocumentKind FromFilePath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return DocumentKind.Unknown;
            }

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            switch (ext)
            {
                case ".ipt":
                    return DocumentKind.Part;
                case ".iam":
                    return DocumentKind.Assembly;
                case ".idw":
                case ".dwg":
                    return DocumentKind.Drawing;
                case ".ipn":
                    return DocumentKind.Presentation;
                default:
                    return DocumentKind.Unknown;
            }
        }

        public static bool IsSupportedInventorFile(string filePath)
        {
            DocumentKind kind = FromFilePath(filePath);
            return kind == DocumentKind.Part
                || kind == DocumentKind.Assembly
                || kind == DocumentKind.Drawing
                || kind == DocumentKind.Presentation;
        }

        public static bool MatchesTargets(DocumentKind actualKind, IList<DocumentKind> targetDocTypes)
        {
            if (targetDocTypes == null || targetDocTypes.Count == 0)
            {
                return true;
            }

            for (int i = 0; i < targetDocTypes.Count; i++)
            {
                DocumentKind target = targetDocTypes[i];
                if (target == DocumentKind.Any || target == actualKind)
                {
                    return true;
                }
            }

            return false;
        }

        public static string ToShortExtensionLabel(DocumentKind kind)
        {
            switch (kind)
            {
                case DocumentKind.Any:
                    return "Mọi loại";
                case DocumentKind.Part:
                    return ".ipt";
                case DocumentKind.Assembly:
                    return ".iam";
                case DocumentKind.Drawing:
                    return ".idw/.dwg";
                case DocumentKind.Presentation:
                    return ".ipn";
                default:
                    return "Không xác định";
            }
        }
    }

    /// <summary>
    /// Tên hiển thị tiếng Việt thống nhất trên toàn bộ giao diện và nhật ký.
    /// </summary>
    public static class VietnameseDisplayNames
    {
        public static string FormatDocumentKind(DocumentKind kind)
        {
            switch (kind)
            {
                case DocumentKind.Any:
                    return "Mọi loại";
                case DocumentKind.Part:
                    return "Chi tiết (.ipt)";
                case DocumentKind.Assembly:
                    return "Cụm lắp ráp (.iam)";
                case DocumentKind.Drawing:
                    return "Bản vẽ (.idw/.dwg)";
                case DocumentKind.Presentation:
                    return "Phân rã (.ipn)";
                default:
                    return "Không xác định";
            }
        }

        public static string FormatEngine(ScenarioEngineType engine)
        {
            switch (engine)
            {
                case ScenarioEngineType.JsonWorkflow:
                    return "Quy trình JSON";
                case ScenarioEngineType.ILogic:
                    return "Quy tắc iLogic";
                case ScenarioEngineType.CSharpScript:
                    return "Mã nguồn C#";
                case ScenarioEngineType.DllPlugin:
                    return "Tiện ích .DLL";
                case ScenarioEngineType.ExternalProcess:
                    return "Tập lệnh ngoài";
                default:
                    return engine.ToString();
            }
        }

        public static string FormatSeverity(LogSeverity severity)
        {
            switch (severity)
            {
                case LogSeverity.Info:
                    return "Thông tin";
                case LogSeverity.Warning:
                    return "Cảnh báo";
                case LogSeverity.Error:
                    return "Lỗi";
                case LogSeverity.Success:
                    return "Thành công";
                default:
                    return severity.ToString();
            }
        }
    }
}
