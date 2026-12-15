using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using InventorFlow.Contracts;

#if !NET48
using System.Runtime.Loader;
#endif

namespace InventorFlow.Executors
{
    /// <summary>
    /// Loads compiled .dll scenario plugins in memory so files remain unlocked for CRUD editing/deletion.
    /// </summary>
    public class DllPluginExecutor : IScenarioExecutor
    {
        public ScenarioEngineType EngineType
        {
            get { return ScenarioEngineType.DllPlugin; }
        }

        public bool CanHandle(ScenarioRecord scenario)
        {
            return scenario != null
                && scenario.Metadata != null
                && scenario.Metadata.Engine == ScenarioEngineType.DllPlugin;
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
                    string dryMsg = "[Chạy thử] Sẽ nạp và chạy tiện ích .dll: " + scenario.EntryFilePath;
                    context.LogInfo(scenario.Metadata.Name, "Tiện ích .DLL", dryMsg);
                    result.Steps.Add(new StepRunResult
                    {
                        StepName = "Chạy tiện ích .DLL",
                        ActionType = "DllPlugin",
                        Succeeded = true,
                        Message = dryMsg
                    });
                    sw.Stop();
                    result.DurationMs = sw.ElapsedMilliseconds;
                    return result;
                }

                byte[] dllBytes = File.ReadAllBytes(scenario.EntryFilePath);
                int executedCount = ExecuteBytes(dllBytes, scenario.FolderPath, context);

                string okMsg = "Đã thực thi " + executedCount + " lớp plugin từ tệp " + scenario.Metadata.EntryFile;
                context.LogSuccess(scenario.Metadata.Name, "Tiện ích .DLL", okMsg);
                result.Steps.Add(new StepRunResult
                {
                    StepName = "Chạy tiện ích .DLL",
                    ActionType = "DllPlugin",
                    Succeeded = true,
                    Message = okMsg,
                    DurationMs = sw.ElapsedMilliseconds
                });
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
                result.ErrorMessage = ex.Message;
                context.LogError(scenario.Metadata.Name, "Tiện ích .DLL", "Lỗi chạy tiện ích .DLL: " + ex.Message);
            }

            sw.Stop();
            result.DurationMs = sw.ElapsedMilliseconds;
            return result;
        }

        private static int ExecuteBytes(byte[] dllBytes, string scenarioFolder, ScenarioExecutionContext context)
        {
#if NET48
            Assembly asm = Assembly.Load(dllBytes);
            return InvokePlugins(asm, context);
#else
            PluginAssemblyLoadContext alc = new PluginAssemblyLoadContext(scenarioFolder);
            try
            {
                using (MemoryStream ms = new MemoryStream(dllBytes))
                {
                    Assembly asm = alc.LoadFromStream(ms);
                    return InvokePlugins(asm, context);
                }
            }
            finally
            {
                alc.Unload();
            }
#endif
        }

        private static int InvokePlugins(Assembly asm, ScenarioExecutionContext context)
        {
            Type pluginInterface = typeof(IInventorScenarioPlugin);
            Type[] types = asm.GetTypes();
            int count = 0;

            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (!t.IsAbstract && !t.IsInterface && pluginInterface.IsAssignableFrom(t))
                {
                    IInventorScenarioPlugin plugin = (IInventorScenarioPlugin)Activator.CreateInstance(t);
                    plugin.Execute(context);
                    count++;
                }
            }

            if (count == 0)
            {
                throw new InvalidOperationException("Không tìm thấy lớp public nào cài đặt IInventorScenarioPlugin trong tệp DLL.");
            }

            return count;
        }

#if !NET48
        private sealed class PluginAssemblyLoadContext : AssemblyLoadContext
        {
            private readonly string _pluginFolder;

            public PluginAssemblyLoadContext(string pluginFolder) : base(isCollectible: true)
            {
                _pluginFolder = pluginFolder ?? string.Empty;
            }

            protected override Assembly Load(AssemblyName assemblyName)
            {
                if (!string.IsNullOrEmpty(_pluginFolder))
                {
                    string candidate = Path.Combine(_pluginFolder, assemblyName.Name + ".dll");
                    if (File.Exists(candidate))
                    {
                        byte[] bytes = File.ReadAllBytes(candidate);
                        using (MemoryStream ms = new MemoryStream(bytes))
                        {
                            return LoadFromStream(ms);
                        }
                    }
                }

                return null;
            }
        }
#endif
    }
}
