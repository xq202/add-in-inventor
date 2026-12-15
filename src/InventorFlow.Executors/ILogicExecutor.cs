using System;
using System.Collections.Generic;
using System.Diagnostics;
using InventorFlow.Contracts;
using Inv = Inventor;

namespace InventorFlow.Executors
{
    /// <summary>
    /// Executes imported iLogic (.iLogicVb / .vb / .txt) external rules via Autodesk Inventor's built-in iLogic Add-in.
    /// </summary>
    public class ILogicExecutor : IScenarioExecutor
    {
        private const string ILogicAddInGuid = "{3BDD8D79-2179-4B11-8A5A-257B1C0263AC}";

        public ScenarioEngineType EngineType
        {
            get { return ScenarioEngineType.ILogic; }
        }

        public bool CanHandle(ScenarioRecord scenario)
        {
            return scenario != null
                && scenario.Metadata != null
                && scenario.Metadata.Engine == ScenarioEngineType.ILogic;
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
                if (context.DryRun)
                {
                    string msg = "[Chạy thử] Sẽ chạy quy tắc iLogic ngoài: " + scenario.EntryFilePath;
                    context.LogInfo(scenario.Metadata.Name, "iLogic", msg);
                    result.Steps.Add(new StepRunResult
                    {
                        StepName = "Chạy quy tắc iLogic",
                        ActionType = "ILogic",
                        Succeeded = true,
                        Message = msg
                    });
                    sw.Stop();
                    result.DurationMs = sw.ElapsedMilliseconds;
                    return result;
                }

                Inv.Application app = context.InventorAppObject as Inv.Application;
                Inv.Document doc = context.TargetDocumentObject as Inv.Document;
                if (app == null || doc == null)
                {
                    throw new InvalidOperationException("Cần có đối tượng Inventor Application và Document đích để chạy quy tắc iLogic.");
                }

                Inv.ApplicationAddIn iLogicAddIn = app.ApplicationAddIns.ItemById[ILogicAddInGuid];
                if (iLogicAddIn == null)
                {
                    throw new InvalidOperationException("Không tìm thấy Add-in iLogic của Autodesk Inventor.");
                }

                if (!iLogicAddIn.Activated)
                {
                    iLogicAddIn.Activate();
                }

                dynamic automation = iLogicAddIn.Automation;
                if (automation == null)
                {
                    throw new InvalidOperationException("Đối tượng Automation của iLogic hiện không khả dụng.");
                }

                Inv.NameValueMap arguments = app.TransientObjects.CreateNameValueMap();
                if (context.Variables != null)
                {
                    foreach (KeyValuePair<string, string> kvp in context.Variables)
                    {
                        arguments.Value[kvp.Key] = kvp.Value ?? string.Empty;
                    }
                }

                automation.RunExternalRuleWithArguments(doc, scenario.EntryFilePath, arguments);

                string successMsg = "Đã chạy thành công quy tắc iLogic: " + scenario.Metadata.EntryFile;
                context.LogSuccess(scenario.Metadata.Name, "iLogic", successMsg);
                result.Steps.Add(new StepRunResult
                {
                    StepName = "Chạy quy tắc iLogic",
                    ActionType = "ILogic",
                    Succeeded = true,
                    Message = successMsg,
                    DurationMs = sw.ElapsedMilliseconds
                });
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
                result.ErrorMessage = ex.Message;
                context.LogError(scenario.Metadata.Name, "iLogic", "Lỗi thực thi iLogic: " + ex.Message);
            }

            sw.Stop();
            result.DurationMs = sw.ElapsedMilliseconds;
            return result;
        }
    }
}
