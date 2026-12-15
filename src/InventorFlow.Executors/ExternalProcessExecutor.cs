using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using InventorFlow.Contracts;

namespace InventorFlow.Executors
{
    /// <summary>
    /// Executes external script/tool scenarios (.ps1, .bat, .cmd, .py, .exe)
    /// while forwarding document metadata and scenario variables via environment variables.
    /// </summary>
    public class ExternalProcessExecutor : IScenarioExecutor
    {
        public ScenarioEngineType EngineType
        {
            get { return ScenarioEngineType.ExternalProcess; }
        }

        public bool CanHandle(ScenarioRecord scenario)
        {
            return scenario != null
                && scenario.Metadata != null
                && scenario.Metadata.Engine == ScenarioEngineType.ExternalProcess;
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
                string entryPath = scenario.EntryFilePath;
                if (context.DryRun)
                {
                    string dryMsg = "[Chạy thử] Sẽ chạy tập lệnh ngoài: " + entryPath;
                    context.LogInfo(scenario.Metadata.Name, "Tập lệnh ngoài", dryMsg);
                    result.Steps.Add(new StepRunResult
                    {
                        StepName = "Tập lệnh ngoài",
                        ActionType = "ExternalProcess",
                        Succeeded = true,
                        Message = dryMsg
                    });
                    sw.Stop();
                    result.DurationMs = sw.ElapsedMilliseconds;
                    return result;
                }

                ProcessStartInfo psi = BuildStartInfo(entryPath, scenario.FolderPath, context);
                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        throw new InvalidOperationException("Không thể khởi chạy tiến trình ngoài.");
                    }

                    string stdout = proc.StandardOutput.ReadToEnd();
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();

                    if (!string.IsNullOrWhiteSpace(stdout))
                    {
                        context.LogInfo(scenario.Metadata.Name, "Kết quả", stdout.Trim());
                    }

                    if (proc.ExitCode != 0)
                    {
                        string errDetail = string.IsNullOrWhiteSpace(stderr)
                            ? "Tiến trình kết thúc với mã lỗi " + proc.ExitCode
                            : stderr.Trim();
                        throw new InvalidOperationException(errDetail);
                    }
                }

                string okMsg = "Đã chạy xong tập lệnh ngoài: " + scenario.Metadata.EntryFile;
                context.LogSuccess(scenario.Metadata.Name, "Tập lệnh ngoài", okMsg);
                result.Steps.Add(new StepRunResult
                {
                    StepName = "Tập lệnh ngoài",
                    ActionType = "ExternalProcess",
                    Succeeded = true,
                    Message = okMsg,
                    DurationMs = sw.ElapsedMilliseconds
                });
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
                result.ErrorMessage = ex.Message;
                context.LogError(scenario.Metadata.Name, "Tập lệnh ngoài", "Lỗi chạy tập lệnh ngoài: " + ex.Message);
            }

            sw.Stop();
            result.DurationMs = sw.ElapsedMilliseconds;
            return result;
        }

        private static ProcessStartInfo BuildStartInfo(string entryPath, string workingDir, ScenarioExecutionContext context)
        {
            string ext = Path.GetExtension(entryPath).ToLowerInvariant();
            string fileName;
            string arguments;

            if (ext == ".ps1")
            {
                fileName = "powershell.exe";
                arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + entryPath + "\"";
            }
            else if (ext == ".bat" || ext == ".cmd")
            {
                fileName = "cmd.exe";
                arguments = "/c \"" + entryPath + "\"";
            }
            else if (ext == ".py")
            {
                fileName = "python";
                arguments = "\"" + entryPath + "\"";
            }
            else
            {
                fileName = entryPath;
                arguments = string.Empty;
            }

            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            if (context.DocumentInfo != null)
            {
                psi.EnvironmentVariables["INVENTORFLOW_DOC_PATH"] = context.DocumentInfo.FilePath ?? string.Empty;
                psi.EnvironmentVariables["INVENTORFLOW_DOC_TYPE"] = context.DocumentInfo.DocumentKind.ToString();
                psi.EnvironmentVariables["INVENTORFLOW_PART_NUMBER"] = context.DocumentInfo.PartNumber ?? string.Empty;
                psi.EnvironmentVariables["INVENTORFLOW_MATERIAL"] = context.DocumentInfo.Material ?? string.Empty;
            }

            psi.EnvironmentVariables["INVENTORFLOW_SCENARIO_DIR"] = workingDir ?? string.Empty;
            psi.EnvironmentVariables["INVENTORFLOW_DRY_RUN"] = context.DryRun ? "true" : "false";

            if (context.Variables != null)
            {
                foreach (KeyValuePair<string, string> kvp in context.Variables)
                {
                    psi.EnvironmentVariables["INVENTORFLOW_VAR_" + kvp.Key] = kvp.Value ?? string.Empty;
                }
            }

            return psi;
        }
    }
}
