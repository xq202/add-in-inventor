using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using InventorFlow.Contracts;
using InventorFlow.Core;
using Xunit;

namespace InventorFlow.Tests
{
    public class FolderScenarioRepositoryTests : IDisposable
    {
        private readonly string _tempRoot;
        private readonly FolderScenarioRepository _repo;

        public FolderScenarioRepositoryTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "InventorFlow_RepoTests_" + Guid.NewGuid().ToString("N"));
            _repo = new FolderScenarioRepository(Path.Combine(_tempRoot, "Repo"));
        }

        public void Dispose()
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }

        [Fact]
        public void CrudLifecycle_CreateReadUpdateDuplicateDelete_WorksCorrectly()
        {
            ScenarioMetadata meta = new ScenarioMetadata
            {
                Name = "Part Export STEP",
                Description = "Export STEP files",
                Category = "Parts",
                Tags = new List<string> { "step", "release" },
                Engine = ScenarioEngineType.JsonWorkflow,
                TargetDocTypes = new List<DocumentKind> { DocumentKind.Part }
            };

            string workflowJson = "{\"SchemaVersion\":\"1.0\",\"Steps\":[{\"Order\":1,\"Name\":\"STEP\",\"ActionType\":\"ExportStep\",\"Parameters\":{\"outputPath\":\"C:\\\\out\\\\{PartNumber}.stp\"}}]}";
            ScenarioRecord created = _repo.Create(meta, workflowJson);

            Assert.True(Directory.Exists(created.FolderPath));
            Assert.True(File.Exists(created.EntryFilePath));

            ScenarioRecord loaded = _repo.GetById(created.Metadata.Id);
            Assert.NotNull(loaded);
            Assert.Equal("Part Export STEP", loaded.Metadata.Name);
            Assert.Contains("ExportStep", _repo.ReadEntryText(loaded));

            // Update
            loaded.Metadata.Name = "Part Export STEP v2";
            _repo.Update(loaded.Metadata.Id, loaded.Metadata, workflowJson.Replace(".stp", ".step"));
            ScenarioRecord updated = _repo.GetById(created.Metadata.Id);
            Assert.Equal("Part Export STEP v2", updated.Metadata.Name);
            Assert.Contains(".step", _repo.ReadEntryText(updated));

            // Search
            IList<ScenarioRecord> byPart = _repo.Search("v2", DocumentKind.Part, ScenarioEngineType.JsonWorkflow, "release");
            Assert.Single(byPart);
            IList<ScenarioRecord> byDrawing = _repo.Search("v2", DocumentKind.Drawing, null, null);
            Assert.Empty(byDrawing);

            // Duplicate
            ScenarioRecord copy = _repo.Duplicate(created.Metadata.Id, "Part Export STEP Copy");
            Assert.NotEqual(created.Metadata.Id, copy.Metadata.Id);
            Assert.Equal(2, _repo.GetAll().Count);

            // Delete
            Assert.True(_repo.Delete(created.Metadata.Id));
            Assert.Single(_repo.GetAll());
        }

        [Fact]
        public void UniversalImporter_ImportsAllSupportedFormats_AndZipRoundTrips()
        {
            string staging = Path.Combine(_tempRoot, "Incoming");
            Directory.CreateDirectory(staging);

            string jsonFile = Path.Combine(staging, "sheet_export.json");
            File.WriteAllText(jsonFile, "{\"Steps\":[{\"Order\":1,\"ActionType\":\"ExportFlatPatternDxf\",\"Parameters\":{\"outputPath\":\"out.dxf\"}}]}");

            string ilogicFile = Path.Combine(staging, "check_part.iLogicVb");
            File.WriteAllText(ilogicFile, "MessageBox.Show(\"Hello\")");

            string csFile = Path.Combine(staging, "inspect_asm.cs");
            File.WriteAllText(csFile, "context.LogInfo(\"Test\", \"Step\", \"Hi\");");

            string dllFile = Path.Combine(staging, "custom_plugin.dll");
            File.WriteAllBytes(dllFile, new byte[] { 0x4D, 0x5A, 0x90, 0x00 });

            string psFile = Path.Combine(staging, "post_sync.ps1");
            File.WriteAllText(psFile, "Write-Output 'Done'");

            IList<ScenarioRecord> imported = _repo.ImportDirectory(staging, recursive: false, options: new ImportOptions { Category = "BatchImport" });
            Assert.Equal(5, imported.Count);

            ScenarioRecord jsonRec = imported.First(r => r.Metadata.Name == "sheet_export");
            Assert.Equal(ScenarioEngineType.JsonWorkflow, jsonRec.Metadata.Engine);
            Assert.Contains(DocumentKind.Part, jsonRec.Metadata.TargetDocTypes);

            Assert.Equal(ScenarioEngineType.ILogic, imported.First(r => r.Metadata.Name == "check_part").Metadata.Engine);
            Assert.Equal(ScenarioEngineType.CSharpScript, imported.First(r => r.Metadata.Name == "inspect_asm").Metadata.Engine);
            Assert.Equal(ScenarioEngineType.DllPlugin, imported.First(r => r.Metadata.Name == "custom_plugin").Metadata.Engine);
            Assert.Equal(ScenarioEngineType.ExternalProcess, imported.First(r => r.Metadata.Name == "post_sync").Metadata.Engine);

            // Export multiple scenarios to ZIP and re-import into a fresh repository
            string zipPath = Path.Combine(_tempRoot, "bundle.zip");
            _repo.ExportMultipleToZip(imported.Select(r => r.Metadata.Id), zipPath);
            Assert.True(File.Exists(zipPath));

            FolderScenarioRepository secondRepo = new FolderScenarioRepository(Path.Combine(_tempRoot, "Repo2"));
            IList<ScenarioRecord> reimported = secondRepo.ImportFile(zipPath, new ImportOptions());
            Assert.Equal(5, reimported.Count);
        }
    }
}
