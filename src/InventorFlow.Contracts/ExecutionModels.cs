using System;
using System.Collections.Generic;
using System.Threading;

namespace InventorFlow.Contracts
{
    public class DocumentInfo
    {
        public string FilePath { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public DocumentKind DocumentKind { get; set; } = DocumentKind.Unknown;
        public bool IsSheetMetal { get; set; }
        public string PartNumber { get; set; } = string.Empty;
        public string Material { get; set; } = string.Empty;
        public string Revision { get; set; } = string.Empty;
        public string Project { get; set; } = string.Empty;
        public double ThicknessMm { get; set; }
    }

    public class LogEntry
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public LogSeverity Severity { get; set; } = LogSeverity.Info;
        public string ScenarioName { get; set; } = string.Empty;
        public string DocumentPath { get; set; } = string.Empty;
        public string StepName { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public class StepRunResult
    {
        public string StepName { get; set; } = string.Empty;
        public string ActionType { get; set; } = string.Empty;
        public bool Succeeded { get; set; }
        public bool Skipped { get; set; }
        public string Message { get; set; } = string.Empty;
        public long DurationMs { get; set; }
    }

    public class ScenarioRunResult
    {
        public string ScenarioId { get; set; } = string.Empty;
        public string ScenarioName { get; set; } = string.Empty;
        public string DocumentPath { get; set; } = string.Empty;
        public bool Succeeded { get; set; }
        public bool Skipped { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
        public long DurationMs { get; set; }
        public List<StepRunResult> Steps { get; set; } = new List<StepRunResult>();
    }

    public class BatchRunReport
    {
        public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
        public DateTime FinishedUtc { get; set; } = DateTime.UtcNow;
        public bool DryRun { get; set; }
        public List<ScenarioRunResult> Results { get; set; } = new List<ScenarioRunResult>();
        public List<LogEntry> Logs { get; set; } = new List<LogEntry>();

        public int TotalCount
        {
            get { return Results.Count; }
        }

        public int SucceededCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Results.Count; i++)
                {
                    if (Results[i].Succeeded && !Results[i].Skipped)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        public int SkippedCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Results.Count; i++)
                {
                    if (Results[i].Skipped)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        public int FailedCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Results.Count; i++)
                {
                    if (!Results[i].Succeeded && !Results[i].Skipped)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
    }

    /// <summary>
    /// Execution context passed to every scenario engine, C# script, and .dll plugin.
    /// </summary>
    public class ScenarioExecutionContext
    {
        public object InventorAppObject { get; set; }
        public object TargetDocumentObject { get; set; }
        public DocumentInfo DocumentInfo { get; set; } = new DocumentInfo();
        public ICadOperations CadOperations { get; set; }
        public string ScenarioFolderPath { get; set; } = string.Empty;
        public Dictionary<string, string> Variables { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public bool DryRun { get; set; }
        public int RecursionDepth { get; set; }
        public CancellationToken CancellationToken { get; set; }
        public Func<string, ScenarioExecutionContext, ScenarioRunResult> SubScenarioRunner { get; set; }
        public Action<LogEntry> LogAction { get; set; }

        public void LogInfo(string scenarioName, string stepName, string message)
        {
            EmitLog(LogSeverity.Info, scenarioName, stepName, message);
        }

        public void LogSuccess(string scenarioName, string stepName, string message)
        {
            EmitLog(LogSeverity.Success, scenarioName, stepName, message);
        }

        public void LogWarning(string scenarioName, string stepName, string message)
        {
            EmitLog(LogSeverity.Warning, scenarioName, stepName, message);
        }

        public void LogError(string scenarioName, string stepName, string message)
        {
            EmitLog(LogSeverity.Error, scenarioName, stepName, message);
        }

        private void EmitLog(LogSeverity severity, string scenarioName, string stepName, string message)
        {
            Action<LogEntry> handler = LogAction;
            if (handler != null)
            {
                handler(new LogEntry
                {
                    Timestamp = DateTime.Now,
                    Severity = severity,
                    ScenarioName = scenarioName ?? string.Empty,
                    DocumentPath = DocumentInfo != null ? (DocumentInfo.FilePath ?? string.Empty) : string.Empty,
                    StepName = stepName ?? string.Empty,
                    Message = message ?? string.Empty
                });
            }
        }
    }
}
