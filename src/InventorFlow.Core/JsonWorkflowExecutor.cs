using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using InventorFlow.Contracts;

namespace InventorFlow.Core
{
    /// <summary>
    /// Executes declarative JSON workflows against ICadOperations, supporting dry-run, variables, and sub-scenarios.
    /// </summary>
    public class JsonWorkflowExecutor : IScenarioExecutor
    {
        private const int MaxSubScenarioDepth = 8;

        public ScenarioEngineType EngineType
        {
            get { return ScenarioEngineType.JsonWorkflow; }
        }

        public bool CanHandle(ScenarioRecord scenario)
        {
            return scenario != null
                && scenario.Metadata != null
                && scenario.Metadata.Engine == ScenarioEngineType.JsonWorkflow;
        }

        public ScenarioRunResult Execute(ScenarioRecord scenario, ScenarioExecutionContext context)
        {
            Stopwatch sw = Stopwatch.StartNew();
            ScenarioRunResult result = new ScenarioRunResult
            {
                ScenarioId = scenario.Metadata.Id,
                ScenarioName = scenario.Metadata.Name,
                DocumentPath = context.DocumentInfo != null ? context.DocumentInfo.FilePath : string.Empty,
                Succeeded = true
            };

            try
            {
                string json = File.ReadAllText(scenario.EntryFilePath, Encoding.UTF8);
                WorkflowDefinition workflow = ScenarioValidator.ParseWorkflowJson(json);

                Dictionary<string, string> workingVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                MergeVariables(workingVars, workflow.Variables);
                MergeVariables(workingVars, scenario.Metadata.Variables);
                MergeVariables(workingVars, context.Variables);

                List<WorkflowStep> orderedSteps = (workflow.Steps ?? new List<WorkflowStep>())
                    .Where(s => s != null && s.Enabled)
                    .OrderBy(s => s.Order)
                    .ToList();

                for (int i = 0; i < orderedSteps.Count; i++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();

                    WorkflowStep step = orderedSteps[i];
                    StepRunResult stepResult = ExecuteSingleStep(scenario, step, workingVars, context);
                    result.Steps.Add(stepResult);

                    if (!stepResult.Succeeded && !stepResult.Skipped)
                    {
                        if (!step.ContinueOnError && scenario.Metadata.StopOnError)
                        {
                            result.Succeeded = false;
                            result.ErrorMessage = stepResult.Message;
                            break;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                result.Succeeded = false;
                result.ErrorMessage = "Người dùng đã dừng tiến trình.";
                context.LogWarning(scenario.Metadata.Name, string.Empty, result.ErrorMessage);
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
                result.ErrorMessage = ex.Message;
                context.LogError(scenario.Metadata.Name, string.Empty, "Lỗi quy trình: " + ex.Message);
            }

            sw.Stop();
            result.DurationMs = sw.ElapsedMilliseconds;
            return result;
        }

        private StepRunResult ExecuteSingleStep(
            ScenarioRecord scenario,
            WorkflowStep step,
            Dictionary<string, string> workingVars,
            ScenarioExecutionContext context)
        {
            Stopwatch stepSw = Stopwatch.StartNew();
            string stepName = string.IsNullOrWhiteSpace(step.Name) ? step.ActionType : step.Name;
            StepRunResult stepResult = new StepRunResult
            {
                StepName = stepName,
                ActionType = step.ActionType,
                Succeeded = true
            };

            try
            {
                IDictionary<string, string> rawParams = step.Parameters ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.SetVariable))
                {
                    string varName = GetRequiredParam(rawParams, "name");
                    string varValue = TemplateResolver.ResolveText(GetRequiredParam(rawParams, "value"), context.DocumentInfo, workingVars);
                    workingVars[varName] = varValue;
                    stepResult.Message = "Đã đặt biến '" + varName + "' = '" + varValue + "'";
                    context.LogInfo(scenario.Metadata.Name, stepName, stepResult.Message);
                    return FinalizeStep(stepSw, stepResult);
                }

                if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.LogMessage))
                {
                    string msg = TemplateResolver.ResolveText(GetParam(rawParams, "message", string.Empty), context.DocumentInfo, workingVars);
                    stepResult.Message = msg;
                    context.LogInfo(scenario.Metadata.Name, stepName, msg);
                    return FinalizeStep(stepSw, stepResult);
                }

                if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.RunScenario))
                {
                    string subTarget = TemplateResolver.ResolveText(GetRequiredParam(rawParams, "scenario"), context.DocumentInfo, workingVars);
                    if (context.RecursionDepth >= MaxSubScenarioDepth)
                    {
                        throw new InvalidOperationException("Vượt quá giới hạn độ sâu lồng kịch bản (tối đa " + MaxSubScenarioDepth + " cấp).");
                    }

                    if (context.SubScenarioRunner == null)
                    {
                        throw new InvalidOperationException("Chưa cấu hình bộ gọi kịch bản con (SubScenarioRunner) trong ngữ cảnh chạy.");
                    }

                    if (context.DryRun)
                    {
                        stepResult.Message = "[Chạy thử] Sẽ gọi kịch bản con: " + subTarget;
                        context.LogInfo(scenario.Metadata.Name, stepName, stepResult.Message);
                        return FinalizeStep(stepSw, stepResult);
                    }

                    ScenarioExecutionContext subCtx = new ScenarioExecutionContext
                    {
                        InventorAppObject = context.InventorAppObject,
                        TargetDocumentObject = context.TargetDocumentObject,
                        DocumentInfo = context.DocumentInfo,
                        CadOperations = context.CadOperations,
                        ScenarioFolderPath = context.ScenarioFolderPath,
                        Variables = new Dictionary<string, string>(workingVars, StringComparer.OrdinalIgnoreCase),
                        DryRun = context.DryRun,
                        RecursionDepth = context.RecursionDepth + 1,
                        CancellationToken = context.CancellationToken,
                        SubScenarioRunner = context.SubScenarioRunner,
                        LogAction = context.LogAction
                    };

                    ScenarioRunResult subResult = context.SubScenarioRunner(subTarget, subCtx);
                    if (!subResult.Succeeded && !subResult.Skipped)
                    {
                        throw new InvalidOperationException("Kịch bản con '" + subTarget + "' thất bại: " + subResult.ErrorMessage);
                    }

                    stepResult.Message = subResult.Skipped
                        ? "Đã bỏ qua kịch bản con '" + subTarget + "' do không khớp loại tệp."
                        : "Đã hoàn thành kịch bản con '" + subTarget + "'.";
                    context.LogSuccess(scenario.Metadata.Name, stepName, stepResult.Message);
                    return FinalizeStep(stepSw, stepResult);
                }

                if (context.DryRun)
                {
                    string previewOutput = GetParam(rawParams, "outputPath", string.Empty);
                    string resolvedPreview = string.IsNullOrWhiteSpace(previewOutput)
                        ? string.Empty
                        : " -> " + TemplateResolver.ResolveSafeOutputPath(previewOutput, context.DocumentInfo, workingVars);
                    stepResult.Message = "[Chạy thử] " + step.ActionType + resolvedPreview;
                    context.LogInfo(scenario.Metadata.Name, stepName, stepResult.Message);
                    return FinalizeStep(stepSw, stepResult);
                }

                if (context.CadOperations == null)
                {
                    throw new InvalidOperationException("Cần kết nối thao tác CAD (ICadOperations) để chạy bước này.");
                }

                ExecuteCadStep(scenario.Metadata.Name, stepName, step.ActionType, rawParams, workingVars, context, stepResult);
            }
            catch (Exception ex)
            {
                stepResult.Succeeded = false;
                stepResult.Message = ex.Message;
                context.LogError(scenario.Metadata.Name, stepName, "Thất bại: " + ex.Message);
            }

            return FinalizeStep(stepSw, stepResult);
        }

        private void ExecuteCadStep(
            string scenarioName,
            string stepName,
            string actionType,
            IDictionary<string, string> rawParams,
            Dictionary<string, string> workingVars,
            ScenarioExecutionContext context,
            StepRunResult stepResult)
        {
            ICadOperations cad = context.CadOperations;
            DocumentInfo doc = context.DocumentInfo;

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.SetIProperty))
            {
                string set = TemplateResolver.ResolveText(GetParam(rawParams, "set", "Custom"), doc, workingVars);
                string name = TemplateResolver.ResolveText(GetRequiredParam(rawParams, "name"), doc, workingVars);
                string value = TemplateResolver.ResolveText(GetParam(rawParams, "value", string.Empty), doc, workingVars);
                cad.SetIProperty(set, name, value);
                stepResult.Message = "Đã cập nhật iProperty [" + set + "]." + name + " = '" + value + "'";
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.SetParameter))
            {
                string name = TemplateResolver.ResolveText(GetRequiredParam(rawParams, "name"), doc, workingVars);
                string value = TemplateResolver.ResolveText(GetRequiredParam(rawParams, "value"), doc, workingVars);
                cad.SetParameter(name, value);
                stepResult.Message = "Đã đặt tham số " + name + " = " + value;
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.Rebuild))
            {
                cad.RebuildAndUpdate();
                stepResult.Message = "Đã dựng lại (Rebuild) & cập nhật tài liệu.";
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.Save))
            {
                cad.SaveDocument();
                stepResult.Message = "Đã lưu tài liệu.";
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.HealthCheck))
            {
                IList<string> issues = cad.RunHealthCheck() ?? new List<string>();
                if (issues.Count == 0)
                {
                    stepResult.Message = "Kiểm tra mô hình đạt chuẩn (0 cảnh báo).";
                    context.LogSuccess(scenarioName, stepName, stepResult.Message);
                }
                else
                {
                    string joined = string.Join(" | ", issues);
                    stepResult.Message = "Kiểm tra mô hình có " + issues.Count + " cảnh báo: " + joined;
                    context.LogWarning(scenarioName, stepName, stepResult.Message);
                    if (ParseBool(GetParam(rawParams, "failOnIssues", "false"), false))
                    {
                        stepResult.Succeeded = false;
                    }
                }
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.ExportStep))
            {
                string outPath = TemplateResolver.ResolveSafeOutputPath(GetRequiredParam(rawParams, "outputPath"), doc, workingVars);
                cad.ExportStep(outPath);
                stepResult.Message = "Đã xuất STEP: " + outPath;
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.ExportIges))
            {
                string outPath = TemplateResolver.ResolveSafeOutputPath(GetRequiredParam(rawParams, "outputPath"), doc, workingVars);
                cad.ExportIges(outPath);
                stepResult.Message = "Đã xuất IGES: " + outPath;
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.ExportStl))
            {
                string outPath = TemplateResolver.ResolveSafeOutputPath(GetRequiredParam(rawParams, "outputPath"), doc, workingVars);
                cad.ExportStl(outPath);
                stepResult.Message = "Đã xuất STL: " + outPath;
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.ExportFlatPatternDxf))
            {
                string outPath = TemplateResolver.ResolveSafeOutputPath(GetRequiredParam(rawParams, "outputPath"), doc, workingVars);
                bool onlyIfSheetMetal = ParseBool(GetParam(rawParams, "onlyIfSheetMetal", "true"), true);
                bool exported = cad.ExportFlatPatternDxf(outPath, onlyIfSheetMetal);
                if (exported)
                {
                    stepResult.Message = "Đã xuất Flat Pattern DXF: " + outPath;
                    context.LogSuccess(scenarioName, stepName, stepResult.Message);
                }
                else
                {
                    stepResult.Skipped = true;
                    stepResult.Message = "Bỏ qua xuất DXF (không phải chi tiết kim loại tấm).";
                    context.LogInfo(scenarioName, stepName, stepResult.Message);
                }
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.ExportPdf))
            {
                string outPath = TemplateResolver.ResolveSafeOutputPath(GetRequiredParam(rawParams, "outputPath"), doc, workingVars);
                bool allSheets = ParseBool(GetParam(rawParams, "allSheets", "true"), true);
                cad.ExportPdf(outPath, allSheets);
                stepResult.Message = "Đã xuất PDF: " + outPath;
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.ExportDwg))
            {
                string outPath = TemplateResolver.ResolveSafeOutputPath(GetRequiredParam(rawParams, "outputPath"), doc, workingVars);
                string iniPath = TemplateResolver.ResolveText(GetParam(rawParams, "iniConfigPath", string.Empty), doc, workingVars);
                cad.ExportDwg(outPath, iniPath);
                stepResult.Message = "Đã xuất DWG: " + outPath;
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.UpdateDrawingSheets))
            {
                cad.UpdateDrawingSheets();
                stepResult.Message = "Đã cập nhật toàn bộ trang bản vẽ.";
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.ReplaceTitleBlock))
            {
                string titleBlockName = TemplateResolver.ResolveText(GetRequiredParam(rawParams, "titleBlockName"), doc, workingVars);
                cad.ReplaceTitleBlock(titleBlockName);
                stepResult.Message = "Đã thay khung tên bản vẽ bằng: " + titleBlockName;
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.ExportBomCsv))
            {
                string outPath = TemplateResolver.ResolveSafeOutputPath(GetRequiredParam(rawParams, "outputPath"), doc, workingVars);
                string bomView = GetParam(rawParams, "bomViewType", "Structured");
                bool includePhantom = ParseBool(GetParam(rawParams, "includePhantom", "false"), false);
                cad.ExportBomCsv(outPath, bomView, includePhantom);
                stepResult.Message = "Đã xuất BOM CSV: " + outPath;
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.SyncIPropertiesToChildren))
            {
                string propsRaw = GetParam(rawParams, "properties", "Project,Designer,Revision Number");
                List<string> propNames = propsRaw
                    .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToList();
                int updatedCount = cad.SyncAssemblyIPropertiesToChildren(propNames);
                stepResult.Message = "Đã đồng bộ iProperties xuống " + updatedCount + " tệp chi tiết con.";
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.SetComponentSuppression))
            {
                string pattern = TemplateResolver.ResolveText(GetRequiredParam(rawParams, "pattern"), doc, workingVars);
                bool suppress = ParseBool(GetParam(rawParams, "suppress", "true"), true);
                int affected = cad.SetComponentSuppression(pattern, suppress);
                stepResult.Message = (suppress ? "Đã ẩn (Suppress) " : "Đã bật lại (Unsuppress) ") + affected + " chi tiết khớp '" + pattern + "'.";
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            if (EqualsIgnoreCase(actionType, WorkflowActionTypes.ExportPresentationImage))
            {
                string outPath = TemplateResolver.ResolveSafeOutputPath(GetRequiredParam(rawParams, "outputPath"), doc, workingVars);
                int width = ParseInt(GetParam(rawParams, "width", "1920"), 1920);
                int height = ParseInt(GetParam(rawParams, "height", "1080"), 1080);
                cad.ExportPresentationImage(outPath, width, height);
                stepResult.Message = "Đã xuất hình ảnh phân rã: " + outPath;
                context.LogSuccess(scenarioName, stepName, stepResult.Message);
                return;
            }

            throw new NotSupportedException("Chưa hỗ trợ hành động: " + actionType);
        }

        private static StepRunResult FinalizeStep(Stopwatch sw, StepRunResult stepResult)
        {
            sw.Stop();
            stepResult.DurationMs = sw.ElapsedMilliseconds;
            return stepResult;
        }

        private static void MergeVariables(Dictionary<string, string> target, IDictionary<string, string> source)
        {
            if (source == null)
            {
                return;
            }

            foreach (KeyValuePair<string, string> kvp in source)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Key))
                {
                    target[kvp.Key] = kvp.Value ?? string.Empty;
                }
            }
        }

        private static string GetRequiredParam(IDictionary<string, string> parameters, string key)
        {
            string val;
            if (!parameters.TryGetValue(key, out val) || string.IsNullOrWhiteSpace(val))
            {
                throw new InvalidOperationException("Thiếu tham số bắt buộc '" + key + "' trong bước thực hiện.");
            }

            return val;
        }

        private static string GetParam(IDictionary<string, string> parameters, string key, string defaultValue)
        {
            string val;
            return parameters.TryGetValue(key, out val) && val != null ? val : defaultValue;
        }

        private static bool ParseBool(string value, bool fallback)
        {
            bool parsed;
            return bool.TryParse(value, out parsed) ? parsed : fallback;
        }

        private static int ParseInt(string value, int fallback)
        {
            int parsed;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
        }

        private static bool EqualsIgnoreCase(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
