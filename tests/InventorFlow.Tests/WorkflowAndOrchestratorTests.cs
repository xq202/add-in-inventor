using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using InventorFlow.Contracts;
using InventorFlow.Core;
using Xunit;

namespace InventorFlow.Tests
{
    public class WorkflowAndOrchestratorTests : IDisposable
    {
        private readonly string _tempRoot;
        private readonly FolderScenarioRepository _repo;
        private readonly ScenarioExecutionOrchestrator _orchestrator;

        public WorkflowAndOrchestratorTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "InventorFlow_ExecTests_" + Guid.NewGuid().ToString("N"));
            _repo = new FolderScenarioRepository(Path.Combine(_tempRoot, "Repo"));
            _orchestrator = new ScenarioExecutionOrchestrator(_repo, new IScenarioExecutor[] { new JsonWorkflowExecutor() });
        }

        public void Dispose()
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }

        [Fact]
        public void ExecuteQueue_FiltersByDocKind_AndRunsMultiScenarioInOrder()
        {
            ScenarioRecord partScenario = _repo.Create(
                new ScenarioMetadata
                {
                    Name = "Part Step Export",
                    Engine = ScenarioEngineType.JsonWorkflow,
                    TargetDocTypes = new List<DocumentKind> { DocumentKind.Part }
                },
                "{\"Steps\":[{\"Order\":1,\"Name\":\"STEP\",\"ActionType\":\"ExportStep\",\"Parameters\":{\"outputPath\":\"C:\\\\Out\\\\{PartNumber}.stp\"}}]}");

            ScenarioRecord drawingScenario = _repo.Create(
                new ScenarioMetadata
                {
                    Name = "Drawing PDF Export",
                    Engine = ScenarioEngineType.JsonWorkflow,
                    TargetDocTypes = new List<DocumentKind> { DocumentKind.Drawing }
                },
                "{\"Steps\":[{\"Order\":1,\"Name\":\"PDF\",\"ActionType\":\"ExportPdf\",\"Parameters\":{\"outputPath\":\"C:\\\\Out\\\\{FileName}.pdf\"}}]}");

            FakeCadOperations partCad = new FakeCadOperations
            {
                Info = new DocumentInfo { FilePath = "C:\\Work\\PartA.ipt", DocumentKind = DocumentKind.Part, PartNumber = "PA-01" }
            };
            FakeCadOperations drawingCad = new FakeCadOperations
            {
                Info = new DocumentInfo { FilePath = "C:\\Work\\PartA.idw", DocumentKind = DocumentKind.Drawing }
            };

            List<Func<ScenarioExecutionContext>> docFactories = new List<Func<ScenarioExecutionContext>>
            {
                () => new ScenarioExecutionContext { DocumentInfo = partCad.Info, CadOperations = partCad },
                () => new ScenarioExecutionContext { DocumentInfo = drawingCad.Info, CadOperations = drawingCad }
            };

            BatchRunReport report = _orchestrator.ExecuteQueueOnPreparedContexts(
                new List<ScenarioRecord> { partScenario, drawingScenario },
                docFactories,
                dryRun: false,
                externalLogCallback: null,
                progressCallback: null,
                cancellationToken: CancellationToken.None);

            Assert.Equal(4, report.TotalCount);
            Assert.Equal(2, report.SucceededCount);
            Assert.Equal(2, report.SkippedCount);
            Assert.Equal(0, report.FailedCount);
            Assert.Contains("ExportStep:C:\\Out\\PA-01.stp", partCad.CallLog);
            Assert.Contains("ExportPdf:C:\\Out\\PartA.pdf", drawingCad.CallLog);
        }

        [Fact]
        public void ExecuteSingle_DryRun_DoesNotInvokeCadMutations()
        {
            ScenarioRecord scenario = _repo.Create(
                new ScenarioMetadata { Name = "DryRun Test", Engine = ScenarioEngineType.JsonWorkflow },
                "{\"Steps\":[{\"Order\":1,\"Name\":\"STEP\",\"ActionType\":\"ExportStep\",\"Parameters\":{\"outputPath\":\"C:\\\\Out\\\\{PartNumber}.stp\"}}]}");

            FakeCadOperations cad = new FakeCadOperations
            {
                Info = new DocumentInfo { FilePath = "C:\\Work\\PartA.ipt", DocumentKind = DocumentKind.Part, PartNumber = "PA-01" }
            };

            ScenarioRunResult res = _orchestrator.ExecuteSingle(scenario, new ScenarioExecutionContext
            {
                DocumentInfo = cad.Info,
                CadOperations = cad,
                DryRun = true
            });

            Assert.True(res.Succeeded);
            Assert.Empty(cad.CallLog);
            Assert.Contains("[Chạy thử]", res.Steps[0].Message);
        }

        [Fact]
        public void ExecuteSingle_RunScenarioCycle_StopsSafelyAtMaxDepth()
        {
            ScenarioRecord recursiveScenario = _repo.Create(
                new ScenarioMetadata { Name = "LoopSelf", Engine = ScenarioEngineType.JsonWorkflow },
                "{\"Steps\":[{\"Order\":1,\"Name\":\"SelfCall\",\"ActionType\":\"RunScenario\",\"Parameters\":{\"scenario\":\"LoopSelf\"}}]}");

            FakeCadOperations cad = new FakeCadOperations
            {
                Info = new DocumentInfo { FilePath = "C:\\Work\\PartA.ipt", DocumentKind = DocumentKind.Part }
            };

            ScenarioRunResult res = _orchestrator.ExecuteSingle(recursiveScenario, new ScenarioExecutionContext
            {
                DocumentInfo = cad.Info,
                CadOperations = cad
            });

            Assert.False(res.Succeeded);
            Assert.Contains("độ sâu", res.ErrorMessage);
        }

        [Fact]
        public void DiscoverBatchFiles_ExcludesOldVersionsFolder()
        {
            string cadDir = Path.Combine(_tempRoot, "CadProject");
            string oldDir = Path.Combine(cadDir, "OldVersions");
            Directory.CreateDirectory(cadDir);
            Directory.CreateDirectory(oldDir);

            File.WriteAllText(Path.Combine(cadDir, "Bracket.ipt"), string.Empty);
            File.WriteAllText(Path.Combine(cadDir, "Frame.iam"), string.Empty);
            File.WriteAllText(Path.Combine(oldDir, "Bracket.0001.ipt"), string.Empty);

            IList<string> discovered = ScenarioExecutionOrchestrator.DiscoverBatchFiles(cadDir, recursive: true, selectedScenarios: null);

            Assert.Equal(2, discovered.Count);
            Assert.DoesNotContain(discovered, p => p.Contains("OldVersions"));
        }
    }
}
