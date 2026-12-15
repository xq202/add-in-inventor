using System;
using System.Collections.Generic;

namespace InventorFlow.Contracts
{
    /// <summary>
    /// Declarative JSON workflow definition containing variables and sequential CAD steps.
    /// </summary>
    public class WorkflowDefinition
    {
        public string SchemaVersion { get; set; } = "1.0";
        public string Description { get; set; } = string.Empty;
        public Dictionary<string, string> Variables { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<WorkflowStep> Steps { get; set; } = new List<WorkflowStep>();
    }

    /// <summary>
    /// Optional wrapper if an exported/imported JSON file embeds metadata alongside a workflow.
    /// </summary>
    public class PackagedJsonScenario
    {
        public ScenarioMetadata Metadata { get; set; }
        public WorkflowDefinition Workflow { get; set; }
    }

    /// <summary>
    /// Single step inside a JSON workflow.
    /// </summary>
    public class WorkflowStep
    {
        public int Order { get; set; }
        public string Name { get; set; } = string.Empty;
        public string ActionType { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public bool ContinueOnError { get; set; }
        public Dictionary<string, string> Parameters { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Built-in action names supported by JsonWorkflowExecutor.
    /// </summary>
    public static class WorkflowActionTypes
    {
        // Common actions
        public const string SetIProperty = "SetIProperty";
        public const string SetParameter = "SetParameter";
        public const string SetVariable = "SetVariable";
        public const string Rebuild = "Rebuild";
        public const string Save = "Save";
        public const string RunScenario = "RunScenario";
        public const string HealthCheck = "HealthCheck";
        public const string LogMessage = "LogMessage";

        // Part (.ipt) actions
        public const string ExportStep = "ExportStep";
        public const string ExportIges = "ExportIges";
        public const string ExportStl = "ExportStl";
        public const string ExportFlatPatternDxf = "ExportFlatPatternDxf";

        // Assembly (.iam) actions
        public const string ExportBomCsv = "ExportBomCsv";
        public const string SyncIPropertiesToChildren = "SyncIPropertiesToChildren";
        public const string SetComponentSuppression = "SetComponentSuppression";

        // Drawing (.idw / .dwg) actions
        public const string ExportPdf = "ExportPdf";
        public const string ExportDwg = "ExportDwg";
        public const string UpdateDrawingSheets = "UpdateDrawingSheets";
        public const string ReplaceTitleBlock = "ReplaceTitleBlock";

        // Presentation (.ipn) actions
        public const string ExportPresentationImage = "ExportPresentationImage";

        private static readonly HashSet<string> AllSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            SetIProperty,
            SetParameter,
            SetVariable,
            Rebuild,
            Save,
            RunScenario,
            HealthCheck,
            LogMessage,
            ExportStep,
            ExportIges,
            ExportStl,
            ExportFlatPatternDxf,
            ExportBomCsv,
            SyncIPropertiesToChildren,
            SetComponentSuppression,
            ExportPdf,
            ExportDwg,
            UpdateDrawingSheets,
            ReplaceTitleBlock,
            ExportPresentationImage
        };

        public static bool IsKnown(string actionType)
        {
            return !string.IsNullOrWhiteSpace(actionType) && AllSet.Contains(actionType);
        }

        public static ICollection<string> GetAllNames()
        {
            return AllSet;
        }
    }
}
