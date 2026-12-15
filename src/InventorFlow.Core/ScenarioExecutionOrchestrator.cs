using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using InventorFlow.Contracts;

namespace InventorFlow.Core
{
    /// <summary>
    /// Coordinates multi-scenario execution across one or multiple Inventor documents,
    /// handles document-type matching, batch file discovery (excluding OldVersions), and report export.
    /// </summary>
    public class ScenarioExecutionOrchestrator
    {
        private readonly FolderScenarioRepository _repository;
        private readonly Dictionary<ScenarioEngineType, IScenarioExecutor> _executors;

        public ScenarioExecutionOrchestrator(
            FolderScenarioRepository repository,
            IEnumerable<IScenarioExecutor> executors)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _executors = new Dictionary<ScenarioEngineType, IScenarioExecutor>();

            if (executors != null)
            {
                foreach (IScenarioExecutor executor in executors)
                {
                    if (executor != null)
                    {
                        _executors[executor.EngineType] = executor;
                    }
                }
            }
        }

        public ScenarioRunResult ExecuteSingle(ScenarioRecord scenario, ScenarioExecutionContext context)
        {
            if (scenario == null || scenario.Metadata == null)
            {
                throw new ArgumentNullException(nameof(scenario));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            DocumentKind actualKind = context.DocumentInfo != null
                ? context.DocumentInfo.DocumentKind
                : DocumentKind.Unknown;

            if (!DocumentKindExtensions.MatchesTargets(actualKind, scenario.Metadata.TargetDocTypes))
            {
                string skipMsg = "Bỏ qua '" + scenario.Metadata.Name + "' vì loại tài liệu '" + VietnameseDisplayNames.FormatDocumentKind(actualKind) + "' không khớp phạm vi áp dụng.";
                context.LogInfo(scenario.Metadata.Name, string.Empty, skipMsg);
                return new ScenarioRunResult
                {
                    ScenarioId = scenario.Metadata.Id,
                    ScenarioName = scenario.Metadata.Name,
                    DocumentPath = context.DocumentInfo != null ? context.DocumentInfo.FilePath : string.Empty,
                    Succeeded = true,
                    Skipped = true,
                    ErrorMessage = skipMsg
                };
            }

            IScenarioExecutor executor;
            if (!_executors.TryGetValue(scenario.Metadata.Engine, out executor) || !executor.CanHandle(scenario))
            {
                string err = "Chưa đăng ký bộ thực thi cho loại kịch bản: " + VietnameseDisplayNames.FormatEngine(scenario.Metadata.Engine);
                context.LogError(scenario.Metadata.Name, string.Empty, err);
                return new ScenarioRunResult
                {
                    ScenarioId = scenario.Metadata.Id,
                    ScenarioName = scenario.Metadata.Name,
                    DocumentPath = context.DocumentInfo != null ? context.DocumentInfo.FilePath : string.Empty,
                    Succeeded = false,
                    ErrorMessage = err
                };
            }

            context.ScenarioFolderPath = scenario.FolderPath;
            if (context.SubScenarioRunner == null)
            {
                context.SubScenarioRunner = (idOrName, subContext) => RunSubScenarioByIdOrName(idOrName, subContext);
            }

            context.LogInfo(scenario.Metadata.Name, string.Empty, "Bắt đầu chạy kịch bản (" + VietnameseDisplayNames.FormatEngine(scenario.Metadata.Engine) + ")");
            return executor.Execute(scenario, context);
        }

        public BatchRunReport ExecuteQueueOnPreparedContexts(
            IList<ScenarioRecord> scenarios,
            IList<Func<ScenarioExecutionContext>> documentContextFactories,
            bool dryRun,
            Action<LogEntry> externalLogCallback,
            Action<int, int, string> progressCallback,
            CancellationToken cancellationToken)
        {
            BatchRunReport report = new BatchRunReport
            {
                StartedUtc = DateTime.UtcNow,
                DryRun = dryRun
            };

            if (scenarios == null || scenarios.Count == 0 || documentContextFactories == null || documentContextFactories.Count == 0)
            {
                report.FinishedUtc = DateTime.UtcNow;
                return report;
            }

            Action<LogEntry> combinedLog = entry =>
            {
                report.Logs.Add(entry);
                if (externalLogCallback != null)
                {
                    externalLogCallback(entry);
                }
            };

            int totalPairs = documentContextFactories.Count * scenarios.Count;
            int completed = 0;

            for (int d = 0; d < documentContextFactories.Count; d++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                ScenarioExecutionContext baseCtx = documentContextFactories[d]();
                if (baseCtx == null)
                {
                    continue;
                }

                for (int s = 0; s < scenarios.Count; s++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    ScenarioRecord scenario = scenarios[s];
                    string docLabel = baseCtx.DocumentInfo != null
                        ? Path.GetFileName(baseCtx.DocumentInfo.FilePath)
                        : "Tài liệu";
                    if (progressCallback != null)
                    {
                        progressCallback(completed + 1, totalPairs, scenario.Metadata.Name + " -> " + docLabel);
                    }

                    ScenarioExecutionContext runCtx = new ScenarioExecutionContext
                    {
                        InventorAppObject = baseCtx.InventorAppObject,
                        TargetDocumentObject = baseCtx.TargetDocumentObject,
                        DocumentInfo = baseCtx.DocumentInfo,
                        CadOperations = baseCtx.CadOperations,
                        ScenarioFolderPath = scenario.FolderPath,
                        Variables = new Dictionary<string, string>(scenario.Metadata.Variables ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase),
                        DryRun = dryRun,
                        RecursionDepth = 0,
                        CancellationToken = cancellationToken,
                        LogAction = combinedLog,
                        SubScenarioRunner = (idOrName, subCtx) => RunSubScenarioByIdOrName(idOrName, subCtx)
                    };

                    if (baseCtx.Variables != null)
                    {
                        foreach (KeyValuePair<string, string> kvp in baseCtx.Variables)
                        {
                            runCtx.Variables[kvp.Key] = kvp.Value;
                        }
                    }

                    ScenarioRunResult res = ExecuteSingle(scenario, runCtx);
                    report.Results.Add(res);
                    completed++;
                }
            }

            report.FinishedUtc = DateTime.UtcNow;
            return report;
        }

        public static IList<string> DiscoverBatchFiles(string rootFolder, bool recursive, IEnumerable<ScenarioRecord> selectedScenarios)
        {
            if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
            {
                return new List<string>();
            }

            List<DocumentKind> targetKinds = new List<DocumentKind>();
            if (selectedScenarios != null)
            {
                foreach (ScenarioRecord scenario in selectedScenarios)
                {
                    if (scenario != null && scenario.Metadata != null && scenario.Metadata.TargetDocTypes != null)
                    {
                        for (int i = 0; i < scenario.Metadata.TargetDocTypes.Count; i++)
                        {
                            targetKinds.Add(scenario.Metadata.TargetDocTypes[i]);
                        }
                    }
                }
            }

            SearchOption option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            string[] allFiles = Directory.GetFiles(rootFolder, "*.*", option);
            List<string> matched = new List<string>();

            for (int i = 0; i < allFiles.Length; i++)
            {
                string file = allFiles[i];
                if (IsInInventorBackupFolder(file))
                {
                    continue;
                }

                if (!DocumentKindExtensions.IsSupportedInventorFile(file))
                {
                    continue;
                }

                DocumentKind kind = DocumentKindExtensions.FromFilePath(file);
                if (targetKinds.Count == 0 || DocumentKindExtensions.MatchesTargets(kind, targetKinds))
                {
                    matched.Add(file);
                }
            }

            return matched.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static void ExportReportCsv(BatchRunReport report, string outputPath)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Thời gian,Mức độ,Kịch bản,Tài liệu,Bước,Nội dung");
            for (int i = 0; i < report.Logs.Count; i++)
            {
                LogEntry log = report.Logs[i];
                sb.Append(CsvEscape(log.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"))).Append(',');
                sb.Append(CsvEscape(VietnameseDisplayNames.FormatSeverity(log.Severity))).Append(',');
                sb.Append(CsvEscape(log.ScenarioName)).Append(',');
                sb.Append(CsvEscape(log.DocumentPath)).Append(',');
                sb.Append(CsvEscape(log.StepName)).Append(',');
                sb.AppendLine(CsvEscape(log.Message));
            }

            File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        public static void ExportReportText(BatchRunReport report, string outputPath)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Báo cáo thực thi InventorFlow");
            sb.AppendLine("Bắt đầu (UTC):   " + report.StartedUtc.ToString("u"));
            sb.AppendLine("Kết thúc (UTC):  " + report.FinishedUtc.ToString("u"));
            sb.AppendLine("Chế độ chạy thử: " + (report.DryRun ? "Có" : "Không"));
            sb.AppendLine(string.Format("Tổng kết: Tổng={0}, Thành công={1}, Bỏ qua={2}, Lỗi={3}",
                report.TotalCount, report.SucceededCount, report.SkippedCount, report.FailedCount));
            sb.AppendLine(new string('-', 72));

            for (int i = 0; i < report.Logs.Count; i++)
            {
                LogEntry log = report.Logs[i];
                sb.AppendLine(string.Format("[{0:HH:mm:ss}] [{1}] [{2}] {3} {4}",
                    log.Timestamp,
                    VietnameseDisplayNames.FormatSeverity(log.Severity),
                    log.ScenarioName,
                    string.IsNullOrWhiteSpace(log.StepName) ? string.Empty : "(" + log.StepName + ")",
                    log.Message));
            }

            File.WriteAllText(outputPath, sb.ToString(), Encoding.UTF8);
        }

        private ScenarioRunResult RunSubScenarioByIdOrName(string idOrName, ScenarioExecutionContext context)
        {
            ScenarioRecord target = _repository.GetById(idOrName) ?? _repository.FindByName(idOrName);
            if (target == null)
            {
                string err = "Không tìm thấy kịch bản con được gọi: " + idOrName;
                context.LogError(idOrName, string.Empty, err);
                return new ScenarioRunResult
                {
                    ScenarioId = idOrName,
                    ScenarioName = idOrName,
                    Succeeded = false,
                    ErrorMessage = err
                };
            }

            return ExecuteSingle(target, context);
        }

        private static bool IsInInventorBackupFolder(string filePath)
        {
            string normalized = filePath.Replace('/', Path.DirectorySeparatorChar);
            string marker = Path.DirectorySeparatorChar + "OldVersions" + Path.DirectorySeparatorChar;
            return normalized.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string CsvEscape(string value)
        {
            if (value == null)
            {
                return "\"\"";
            }

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
