using System;
using System.Collections.Generic;
using System.IO;
using InventorFlow.Contracts;
using Newtonsoft.Json;

namespace InventorFlow.Core
{
    /// <summary>
    /// Validates scenario metadata, JSON workflows, and script/plugin files before saving or execution.
    /// </summary>
    public static class ScenarioValidator
    {
        public static ValidationResult ValidateMetadata(ScenarioMetadata metadata)
        {
            ValidationResult result = new ValidationResult();
            if (metadata == null)
            {
                result.AddError("Thông tin kịch bản (metadata) không được để trống.");
                return result;
            }

            if (string.IsNullOrWhiteSpace(metadata.Name))
            {
                result.AddError("Tên kịch bản không được để trống.");
            }

            if (string.IsNullOrWhiteSpace(metadata.EntryFile))
            {
                result.AddError("Tên tệp thực thi (EntryFile) không được để trống.");
            }

            if (metadata.TargetDocTypes == null || metadata.TargetDocTypes.Count == 0)
            {
                result.AddWarning("Chưa chọn loại tệp áp dụng; mặc định sẽ áp dụng cho mọi loại tài liệu.");
            }

            return result;
        }

        public static ValidationResult ValidateRecord(ScenarioRecord record)
        {
            if (record == null)
            {
                ValidationResult nullResult = new ValidationResult();
                nullResult.AddError("Bản ghi kịch bản không được để trống.");
                return nullResult;
            }

            ValidationResult result = ValidateMetadata(record.Metadata);
            if (!result.IsValid)
            {
                return result;
            }

            string entryPath = record.EntryFilePath;
            if (string.IsNullOrWhiteSpace(entryPath) || !File.Exists(entryPath))
            {
                result.AddError("Không tìm thấy tệp thực thi: " + entryPath);
                return result;
            }

            if (record.Metadata.Engine == ScenarioEngineType.DllPlugin)
            {
                string ext = Path.GetExtension(entryPath).ToLowerInvariant();
                if (ext != ".dll")
                {
                    result.AddError("Kịch bản tiện ích .DLL yêu cầu tệp có đuôi .dll.");
                }
                return result;
            }

            if (record.Metadata.Engine == ScenarioEngineType.ExternalProcess)
            {
                string ext = Path.GetExtension(entryPath).ToLowerInvariant();
                if (ext != ".ps1" && ext != ".bat" && ext != ".cmd" && ext != ".py" && ext != ".exe")
                {
                    result.AddWarning("Phần mở rộng không thông dụng cho tập lệnh ngoài: " + ext);
                }
                return result;
            }

            string content = File.ReadAllText(entryPath);
            ValidationResult contentResult = ValidateEntryText(record.Metadata.Engine, content);
            MergeInto(result, contentResult);
            return result;
        }

        public static ValidationResult ValidateEntryText(ScenarioEngineType engine, string content)
        {
            ValidationResult result = new ValidationResult();

            if (engine == ScenarioEngineType.DllPlugin)
            {
                return result;
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                result.AddError("Nội dung kịch bản / quy trình không được để trống.");
                return result;
            }

            switch (engine)
            {
                case ScenarioEngineType.JsonWorkflow:
                    ValidateJsonWorkflowContent(content, result);
                    break;

                case ScenarioEngineType.ILogic:
                    if (content.Trim().Length < 5)
                    {
                        result.AddWarning("Nội dung quy tắc iLogic quá ngắn.");
                    }
                    break;

                case ScenarioEngineType.CSharpScript:
                    if (!content.Contains(";") && !content.Contains("class "))
                    {
                        result.AddWarning("Mã nguồn C# chưa thấy câu lệnh hoặc khai báo lớp hợp lệ.");
                    }
                    break;
            }

            return result;
        }

        public static WorkflowDefinition ParseWorkflowJson(string jsonText)
        {
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                throw new InvalidOperationException("Nội dung JSON quy trình đang trống.");
            }

            // Support either plain WorkflowDefinition or PackagedJsonScenario wrapper.
            PackagedJsonScenario packaged = null;
            try
            {
                packaged = JsonConvert.DeserializeObject<PackagedJsonScenario>(jsonText);
            }
            catch (JsonException)
            {
                // Will be caught and surfaced properly below.
            }

            if (packaged != null && packaged.Workflow != null)
            {
                return packaged.Workflow;
            }

            WorkflowDefinition workflow = JsonConvert.DeserializeObject<WorkflowDefinition>(jsonText);
            if (workflow == null)
            {
                throw new InvalidOperationException("Không thể đọc cấu trúc JSON thành quy trình hợp lệ.");
            }

            return workflow;
        }

        private static void ValidateJsonWorkflowContent(string jsonText, ValidationResult result)
        {
            WorkflowDefinition workflow;
            try
            {
                workflow = ParseWorkflowJson(jsonText);
            }
            catch (Exception ex)
            {
                result.AddError("JSON quy trình không hợp lệ: " + ex.Message);
                return;
            }

            if (workflow.Steps == null || workflow.Steps.Count == 0)
            {
                result.AddError("Quy trình phải có ít nhất 1 bước thực hiện.");
                return;
            }

            for (int i = 0; i < workflow.Steps.Count; i++)
            {
                WorkflowStep step = workflow.Steps[i];
                if (step == null)
                {
                    result.AddError("Bước thứ " + (i + 1) + " bị rỗng.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(step.ActionType))
                {
                    result.AddError("Bước thứ " + (i + 1) + " đang thiếu loại hành động (ActionType).");
                    continue;
                }

                if (!WorkflowActionTypes.IsKnown(step.ActionType))
                {
                    result.AddError("Không nhận diện được hành động '" + step.ActionType + "' tại bước '" + (step.Name ?? (i + 1).ToString()) + "'.");
                    continue;
                }

                ValidateRequiredStepParameters(step, result);
            }
        }

        private static void ValidateRequiredStepParameters(WorkflowStep step, ValidationResult result)
        {
            IDictionary<string, string> p = step.Parameters ?? new Dictionary<string, string>();
            string stepLabel = string.IsNullOrWhiteSpace(step.Name) ? step.ActionType : step.Name;

            if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.SetIProperty))
            {
                RequireParam(p, "name", stepLabel, result);
            }
            else if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.SetParameter))
            {
                RequireParam(p, "name", stepLabel, result);
                RequireParam(p, "value", stepLabel, result);
            }
            else if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.SetVariable))
            {
                RequireParam(p, "name", stepLabel, result);
                RequireParam(p, "value", stepLabel, result);
            }
            else if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.RunScenario))
            {
                RequireParam(p, "scenario", stepLabel, result);
            }
            else if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.ExportStep)
                  || EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.ExportIges)
                  || EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.ExportStl)
                  || EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.ExportFlatPatternDxf)
                  || EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.ExportBomCsv)
                  || EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.ExportPdf)
                  || EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.ExportDwg)
                  || EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.ExportPresentationImage))
            {
                RequireParam(p, "outputPath", stepLabel, result);
            }
            else if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.ReplaceTitleBlock))
            {
                RequireParam(p, "titleBlockName", stepLabel, result);
            }
            else if (EqualsIgnoreCase(step.ActionType, WorkflowActionTypes.SetComponentSuppression))
            {
                RequireParam(p, "pattern", stepLabel, result);
            }
        }

        private static void RequireParam(IDictionary<string, string> parameters, string key, string stepLabel, ValidationResult result)
        {
            string val;
            if (!parameters.TryGetValue(key, out val) || string.IsNullOrWhiteSpace(val))
            {
                result.AddError("Bước '" + stepLabel + "' thiếu tham số bắt buộc '" + key + "'.");
            }
        }

        private static bool EqualsIgnoreCase(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static void MergeInto(ValidationResult target, ValidationResult source)
        {
            for (int i = 0; i < source.Errors.Count; i++)
            {
                target.AddError(source.Errors[i]);
            }

            for (int i = 0; i < source.Warnings.Count; i++)
            {
                target.AddWarning(source.Warnings[i]);
            }
        }
    }
}
