using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using InventorFlow.Contracts;

#if NET48
using System.CodeDom.Compiler;
using Microsoft.CSharp;
#else
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
#endif

namespace InventorFlow.Executors
{
    /// <summary>
    /// Compiles and executes imported C# scripts (.cs / .csx) inside Inventor's process
    /// using CSharpCodeProvider on .NET Framework 4.8 and Roslyn + collectible AssemblyLoadContext on .NET 8.
    /// </summary>
    public class CSharpScriptExecutor : IScenarioExecutor
    {
        public ScenarioEngineType EngineType
        {
            get { return ScenarioEngineType.CSharpScript; }
        }

        public bool CanHandle(ScenarioRecord scenario)
        {
            return scenario != null
                && scenario.Metadata != null
                && scenario.Metadata.Engine == ScenarioEngineType.CSharpScript;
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
                string rawSource = File.ReadAllText(scenario.EntryFilePath, Encoding.UTF8);
                if (context.DryRun)
                {
                    string dryMsg = "[Chạy thử] Sẽ biên dịch và chạy mã nguồn C#: " + scenario.EntryFilePath;
                    context.LogInfo(scenario.Metadata.Name, "Mã nguồn C#", dryMsg);
                    result.Steps.Add(new StepRunResult
                    {
                        StepName = "Chạy mã nguồn C#",
                        ActionType = "CSharpScript",
                        Succeeded = true,
                        Message = dryMsg
                    });
                    sw.Stop();
                    result.DurationMs = sw.ElapsedMilliseconds;
                    return result;
                }

                string normalizedSource = WrapSnippetIfNeeded(rawSource, scenario.Metadata.Name);
                CompileAndExecute(normalizedSource, scenario.Metadata.Name, context);

                string okMsg = "Đã chạy thành công mã nguồn C#: " + scenario.Metadata.EntryFile;
                context.LogSuccess(scenario.Metadata.Name, "Mã nguồn C#", okMsg);
                result.Steps.Add(new StepRunResult
                {
                    StepName = "Chạy mã nguồn C#",
                    ActionType = "CSharpScript",
                    Succeeded = true,
                    Message = okMsg,
                    DurationMs = sw.ElapsedMilliseconds
                });
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
                result.ErrorMessage = ex.Message;
                context.LogError(scenario.Metadata.Name, "Mã nguồn C#", "Lỗi chạy mã nguồn C#: " + ex.Message);
            }

            sw.Stop();
            result.DurationMs = sw.ElapsedMilliseconds;
            return result;
        }

        private static string WrapSnippetIfNeeded(string rawSource, string scenarioName)
        {
            if (rawSource.IndexOf("IInventorScenarioPlugin", StringComparison.Ordinal) >= 0)
            {
                return rawSource;
            }

            string safeName = (scenarioName ?? "Script").Replace("\"", "\\\"");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("using System;");
            sb.AppendLine("using System.Collections.Generic;");
            sb.AppendLine("using System.IO;");
            sb.AppendLine("using System.Linq;");
            sb.AppendLine("using Inventor;");
            sb.AppendLine("using InventorFlow.Contracts;");
            sb.AppendLine();
            sb.AppendLine("namespace InventorFlow.DynamicScripts");
            sb.AppendLine("{");
            sb.AppendLine("    public class DynamicScenarioPlugin : IInventorScenarioPlugin");
            sb.AppendLine("    {");
            sb.AppendLine("        public string Name { get { return \"" + safeName + "\"; } }");
            sb.AppendLine("        public void Execute(ScenarioExecutionContext context)");
            sb.AppendLine("        {");
            sb.AppendLine("            var app = context.InventorAppObject as Inventor.Application;");
            sb.AppendLine("            var doc = context.TargetDocumentObject as Inventor.Document;");
            sb.AppendLine("            var cad = context.CadOperations;");
            sb.AppendLine(rawSource);
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

#if NET48
        private static void CompileAndExecute(string sourceCode, string scenarioName, ScenarioExecutionContext context)
        {
            using (CSharpCodeProvider provider = new CSharpCodeProvider())
            {
                CompilerParameters options = new CompilerParameters
                {
                    GenerateInMemory = true,
                    GenerateExecutable = false,
                    TreatWarningsAsErrors = false
                };

                HashSet<string> addedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                AddRefIfValid(options.ReferencedAssemblies, addedPaths, typeof(object).Assembly.Location);
                AddRefIfValid(options.ReferencedAssemblies, addedPaths, typeof(System.Linq.Enumerable).Assembly.Location);
                AddRefIfValid(options.ReferencedAssemblies, addedPaths, typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly.Location);
                AddRefIfValid(options.ReferencedAssemblies, addedPaths, typeof(ScenarioExecutionContext).Assembly.Location);
                AddRefIfValid(options.ReferencedAssemblies, addedPaths, typeof(Inventor.Application).Assembly.Location);

                Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loaded.Length; i++)
                {
                    try
                    {
                        if (!loaded[i].IsDynamic && !string.IsNullOrWhiteSpace(loaded[i].Location))
                        {
                            string fileName = Path.GetFileName(loaded[i].Location);
                            if (fileName.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
                                || fileName.StartsWith("InventorFlow.", StringComparison.OrdinalIgnoreCase)
                                || fileName.Equals("Autodesk.Inventor.Interop.dll", StringComparison.OrdinalIgnoreCase))
                            {
                                AddRefIfValid(options.ReferencedAssemblies, addedPaths, loaded[i].Location);
                            }
                        }
                    }
                    catch
                    {
                        // Ignore dynamic or resource-only assemblies.
                    }
                }

                CompilerResults compiled = provider.CompileAssemblyFromSource(options, sourceCode);
                if (compiled.Errors.HasErrors)
                {
                    StringBuilder errors = new StringBuilder();
                    foreach (CompilerError err in compiled.Errors)
                    {
                        if (!err.IsWarning)
                        {
                            errors.AppendLine(string.Format("Dòng {0}: [{1}] {2}", err.Line, err.ErrorNumber, err.ErrorText));
                        }
                    }
                    throw new InvalidOperationException("Lỗi biên dịch C#:\n" + errors.ToString());
                }

                ExecutePluginsInAssembly(compiled.CompiledAssembly, scenarioName, context);
            }
        }

        private static void AddRefIfValid(System.Collections.Specialized.StringCollection list, HashSet<string> seen, string path)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) && seen.Add(path))
            {
                list.Add(path);
            }
        }
#else
        private static void CompileAndExecute(string sourceCode, string scenarioName, ScenarioExecutionContext context)
        {
            SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText(sourceCode);
            List<MetadataReference> references = CollectMetadataReferences();

            string assemblyName = "InventorFlowScript_" + Guid.NewGuid().ToString("N");
            CSharpCompilation compilation = CSharpCompilation.Create(
                assemblyName,
                new[] { syntaxTree },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            using (MemoryStream ms = new MemoryStream())
            {
                EmitResult emitResult = compilation.Emit(ms);
                if (!emitResult.Success)
                {
                    StringBuilder errors = new StringBuilder();
                    for (int i = 0; i < emitResult.Diagnostics.Length; i++)
                    {
                        Diagnostic diag = emitResult.Diagnostics[i];
                        if (diag.Severity == DiagnosticSeverity.Error)
                        {
                            FileLinePositionSpan lineSpan = diag.Location.GetLineSpan();
                            int line = lineSpan.StartLinePosition.Line + 1;
                            errors.AppendLine(string.Format("Dòng {0}: [{1}] {2}", line, diag.Id, diag.GetMessage()));
                        }
                    }
                    throw new InvalidOperationException("Lỗi biên dịch C#:\n" + errors.ToString());
                }

                ms.Seek(0, SeekOrigin.Begin);
                ScriptCollectibleLoadContext alc = new ScriptCollectibleLoadContext();
                try
                {
                    Assembly asm = alc.LoadFromStream(ms);
                    ExecutePluginsInAssembly(asm, scenarioName, context);
                }
                finally
                {
                    alc.Unload();
                }
            }
        }

        private static List<MetadataReference> CollectMetadataReferences()
        {
            List<MetadataReference> refs = new List<MetadataReference>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
            if (!string.IsNullOrWhiteSpace(tpa))
            {
                string[] tpaPaths = tpa.Split(Path.PathSeparator);
                for (int i = 0; i < tpaPaths.Length; i++)
                {
                    AddMetadataRef(refs, seen, tpaPaths[i]);
                }
            }

            AddMetadataRef(refs, seen, typeof(ScenarioExecutionContext).Assembly.Location);
            AddMetadataRef(refs, seen, typeof(Inventor.Application).Assembly.Location);
            AddMetadataRef(refs, seen, typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly.Location);

            return refs;
        }

        private static void AddMetadataRef(List<MetadataReference> refs, HashSet<string> seen, string path)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) && seen.Add(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        private sealed class ScriptCollectibleLoadContext : AssemblyLoadContext
        {
            public ScriptCollectibleLoadContext() : base(isCollectible: true)
            {
            }

            protected override Assembly Load(AssemblyName assemblyName)
            {
                // Delegate host types (InventorFlow.Contracts, Autodesk.Inventor.Interop, etc.) to Default ALC.
                return null;
            }
        }
#endif

        private static void ExecutePluginsInAssembly(Assembly asm, string scenarioName, ScenarioExecutionContext context)
        {
            Type pluginInterface = typeof(IInventorScenarioPlugin);
            Type[] types = asm.GetTypes();
            int executed = 0;

            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (!t.IsAbstract && !t.IsInterface && pluginInterface.IsAssignableFrom(t))
                {
                    IInventorScenarioPlugin instance = (IInventorScenarioPlugin)Activator.CreateInstance(t);
                    instance.Execute(context);
                    executed++;
                }
            }

            if (executed == 0)
            {
                throw new InvalidOperationException("Không tìm thấy lớp public nào cài đặt IInventorScenarioPlugin trong mã nguồn '" + scenarioName + "'.");
            }
        }
    }
}
