using System;
using System.Collections.Generic;
using System.Threading;
using InventorFlow.Contracts;
using InventorFlow.Core;
using Inv = Inventor;

namespace InventorFlow.Executors
{
    /// <summary>
    /// High-level runtime facade tying FolderScenarioRepository, all 5 scenario executors,
    /// and Autodesk Inventor documents together for execution from the Add-in UI.
    /// </summary>
    public class InventorSessionHost
    {
        private readonly Inv.Application _app;
        private readonly FolderScenarioRepository _repository;
        private readonly ScenarioExecutionOrchestrator _orchestrator;

        public InventorSessionHost(Inv.Application app, string scenariosRootDirectory)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _repository = new FolderScenarioRepository(scenariosRootDirectory);

            IScenarioExecutor[] executors = new IScenarioExecutor[]
            {
                new JsonWorkflowExecutor(),
                new ILogicExecutor(),
                new CSharpScriptExecutor(),
                new DllPluginExecutor(),
                new ExternalProcessExecutor()
            };

            _orchestrator = new ScenarioExecutionOrchestrator(_repository, executors);
        }

        public FolderScenarioRepository Repository
        {
            get { return _repository; }
        }

        public ScenarioExecutionOrchestrator Orchestrator
        {
            get { return _orchestrator; }
        }

        public BatchRunReport RunScenarios(
            IList<ScenarioRecord> scenarios,
            ExecutionScope scope,
            string batchFolder,
            bool batchRecursive,
            bool dryRun,
            Action<int, int, string> progressCallback,
            Action<LogEntry> logCallback,
            CancellationToken cancellationToken)
        {
            using (InventorDocumentSession session = new InventorDocumentSession(_app, enableSilentOperation: true))
            {
                List<Func<ScenarioExecutionContext>> factories = BuildDocumentContextFactories(
                    session,
                    scenarios,
                    scope,
                    batchFolder,
                    batchRecursive);

                return _orchestrator.ExecuteQueueOnPreparedContexts(
                    scenarios,
                    factories,
                    dryRun,
                    logCallback,
                    progressCallback,
                    cancellationToken);
            }
        }

        private List<Func<ScenarioExecutionContext>> BuildDocumentContextFactories(
            InventorDocumentSession session,
            IList<ScenarioRecord> scenarios,
            ExecutionScope scope,
            string batchFolder,
            bool batchRecursive)
        {
            List<Func<ScenarioExecutionContext>> factories = new List<Func<ScenarioExecutionContext>>();

            if (scope == ExecutionScope.ActiveDocument)
            {
                Inv.Document active = _app.ActiveDocument;
                if (active == null)
                {
                    throw new InvalidOperationException("Hiện không có tài liệu Inventor nào đang mở.");
                }

                factories.Add(() => CreateContextForDocument(active));
            }
            else if (scope == ExecutionScope.AllOpenDocuments)
            {
                foreach (Inv.Document openDoc in _app.Documents)
                {
                    Inv.Document captured = openDoc;
                    if (captured != null)
                    {
                        factories.Add(() => CreateContextForDocument(captured));
                    }
                }
            }
            else if (scope == ExecutionScope.AssemblyChildren)
            {
                Inv.AssemblyDocument asmDoc = _app.ActiveDocument as Inv.AssemblyDocument;
                if (asmDoc == null)
                {
                    throw new InvalidOperationException("Tài liệu đang mở phải là Cụm lắp ráp (.iam) để chạy chế độ cụm & chi tiết con.");
                }

                factories.Add(() => CreateContextForDocument((Inv.Document)asmDoc));
                foreach (Inv.Document refDoc in asmDoc.AllReferencedDocuments)
                {
                    Inv.Document capturedRef = refDoc;
                    if (capturedRef != null)
                    {
                        factories.Add(() => CreateContextForDocument(capturedRef));
                    }
                }
            }
            else if (scope == ExecutionScope.BatchFolder)
            {
                IList<string> files = ScenarioExecutionOrchestrator.DiscoverBatchFiles(batchFolder, batchRecursive, scenarios);
                for (int i = 0; i < files.Count; i++)
                {
                    string capturedPath = files[i];
                    factories.Add(() =>
                    {
                        Inv.Document doc = session.GetOrOpenDocument(capturedPath);
                        return CreateContextForDocument(doc);
                    });
                }
            }

            return factories;
        }

        private ScenarioExecutionContext CreateContextForDocument(Inv.Document doc)
        {
            InventorCadOperations ops = new InventorCadOperations(_app, doc);
            return new ScenarioExecutionContext
            {
                InventorAppObject = _app,
                TargetDocumentObject = doc,
                DocumentInfo = ops.GetDocumentInfo(),
                CadOperations = ops
            };
        }
    }
}
