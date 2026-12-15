using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using InventorFlow.Contracts;
using Newtonsoft.Json;

namespace InventorFlow.Core
{
    /// <summary>
    /// Folder-based CRUD repository, multi-format scenario importer, and zip exporter.
    /// Each scenario is stored in its own subfolder containing scenario.meta.json + entry script/workflow/dll.
    /// </summary>
    public class FolderScenarioRepository
    {
        private string _rootDirectory;

        public FolderScenarioRepository(string rootDirectory)
        {
            SetRootDirectory(rootDirectory);
        }

        public string RootDirectory
        {
            get { return _rootDirectory; }
        }

        public void SetRootDirectory(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                throw new ArgumentException("Thư mục gốc không được để trống.", nameof(rootDirectory));
            }

            _rootDirectory = Path.GetFullPath(rootDirectory);
            Directory.CreateDirectory(_rootDirectory);
        }

        public static ScenarioEngineType? DetectEngineFromExtension(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return null;
            }

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            switch (ext)
            {
                case ".json":
                    return ScenarioEngineType.JsonWorkflow;
                case ".ilogicvb":
                case ".vb":
                case ".txt":
                    return ScenarioEngineType.ILogic;
                case ".cs":
                case ".csx":
                    return ScenarioEngineType.CSharpScript;
                case ".dll":
                    return ScenarioEngineType.DllPlugin;
                case ".ps1":
                case ".bat":
                case ".cmd":
                case ".py":
                case ".exe":
                    return ScenarioEngineType.ExternalProcess;
                default:
                    return null;
            }
        }

        public static string GetDefaultEntryFileName(ScenarioEngineType engine)
        {
            switch (engine)
            {
                case ScenarioEngineType.JsonWorkflow:
                    return "workflow.json";
                case ScenarioEngineType.ILogic:
                    return "rule.iLogicVb";
                case ScenarioEngineType.CSharpScript:
                    return "script.cs";
                case ScenarioEngineType.DllPlugin:
                    return "plugin.dll";
                case ScenarioEngineType.ExternalProcess:
                    return "script.ps1";
                default:
                    return "workflow.json";
            }
        }

        public IList<ScenarioRecord> GetAll()
        {
            List<ScenarioRecord> records = new List<ScenarioRecord>();
            if (!Directory.Exists(_rootDirectory))
            {
                return records;
            }

            string[] subDirs = Directory.GetDirectories(_rootDirectory);
            for (int i = 0; i < subDirs.Length; i++)
            {
                string dir = subDirs[i];
                string metaPath = Path.Combine(dir, ScenarioRecord.MetadataFileName);
                if (!File.Exists(metaPath))
                {
                    continue;
                }

                try
                {
                    string json = File.ReadAllText(metaPath, Encoding.UTF8);
                    ScenarioMetadata meta = JsonConvert.DeserializeObject<ScenarioMetadata>(json);
                    if (meta == null)
                    {
                        continue;
                    }

                    NormalizeMetadataDefaults(meta, Path.GetFileName(dir));
                    records.Add(new ScenarioRecord
                    {
                        Metadata = meta,
                        FolderPath = dir
                    });
                }
                catch
                {
                    // Skip corrupted metadata folders rather than failing the whole catalog load.
                }
            }

            return records
                .OrderBy(r => r.Metadata.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Metadata.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public ScenarioRecord GetById(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            IList<ScenarioRecord> all = GetAll();
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Metadata.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }

            return null;
        }

        public ScenarioRecord FindByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            IList<ScenarioRecord> all = GetAll();
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Metadata.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }

            return null;
        }

        public IList<ScenarioRecord> Search(string query, DocumentKind? docFilter, ScenarioEngineType? engineFilter, string tagFilter)
        {
            IList<ScenarioRecord> all = GetAll();
            List<ScenarioRecord> filtered = new List<ScenarioRecord>();

            for (int i = 0; i < all.Count; i++)
            {
                ScenarioRecord rec = all[i];
                ScenarioMetadata m = rec.Metadata;

                if (docFilter.HasValue && docFilter.Value != DocumentKind.Any)
                {
                    if (!DocumentKindExtensions.MatchesTargets(docFilter.Value, m.TargetDocTypes))
                    {
                        continue;
                    }
                }

                if (engineFilter.HasValue && m.Engine != engineFilter.Value)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(tagFilter))
                {
                    bool hasTag = m.Tags != null && m.Tags.Any(t => string.Equals(t, tagFilter.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (!hasTag)
                    {
                        continue;
                    }
                }

                if (!string.IsNullOrWhiteSpace(query))
                {
                    string q = query.Trim();
                    bool matches = ContainsIgnoreCase(m.Name, q)
                        || ContainsIgnoreCase(m.Description, q)
                        || ContainsIgnoreCase(m.Category, q)
                        || (m.Tags != null && m.Tags.Any(t => ContainsIgnoreCase(t, q)));
                    if (!matches)
                    {
                        continue;
                    }
                }

                filtered.Add(rec);
            }

            return filtered;
        }

        public ScenarioRecord Create(ScenarioMetadata metadata, string entryFileTextContent)
        {
            if (metadata == null)
            {
                throw new ArgumentNullException(nameof(metadata));
            }

            PrepareNewMetadata(metadata);
            ValidationResult metaValidation = ScenarioValidator.ValidateMetadata(metadata);
            if (!metaValidation.IsValid)
            {
                throw new InvalidOperationException(string.Join("; ", metaValidation.Errors));
            }

            string folderPath = AllocateUniqueFolder(metadata.Name);
            Directory.CreateDirectory(folderPath);

            string entryPath = Path.Combine(folderPath, metadata.EntryFile);
            File.WriteAllText(entryPath, entryFileTextContent ?? string.Empty, Encoding.UTF8);

            SaveMetadataFile(folderPath, metadata);

            return new ScenarioRecord
            {
                Metadata = metadata,
                FolderPath = folderPath
            };
        }

        public ScenarioRecord CreateFromBinaryFile(ScenarioMetadata metadata, byte[] entryFileBytes)
        {
            if (metadata == null)
            {
                throw new ArgumentNullException(nameof(metadata));
            }

            if (entryFileBytes == null || entryFileBytes.Length == 0)
            {
                throw new ArgumentException("Dữ liệu tệp nhị phân không được để trống.", nameof(entryFileBytes));
            }

            PrepareNewMetadata(metadata);
            ValidationResult metaValidation = ScenarioValidator.ValidateMetadata(metadata);
            if (!metaValidation.IsValid)
            {
                throw new InvalidOperationException(string.Join("; ", metaValidation.Errors));
            }

            string folderPath = AllocateUniqueFolder(metadata.Name);
            Directory.CreateDirectory(folderPath);

            string entryPath = Path.Combine(folderPath, metadata.EntryFile);
            File.WriteAllBytes(entryPath, entryFileBytes);
            SaveMetadataFile(folderPath, metadata);

            return new ScenarioRecord
            {
                Metadata = metadata,
                FolderPath = folderPath
            };
        }

        public ScenarioRecord Update(string id, ScenarioMetadata updatedMetadata, string updatedEntryTextContent)
        {
            ScenarioRecord existing = GetById(id);
            if (existing == null)
            {
                throw new KeyNotFoundException("Không tìm thấy kịch bản với mã: " + id);
            }

            if (updatedMetadata == null)
            {
                throw new ArgumentNullException(nameof(updatedMetadata));
            }

            updatedMetadata.Id = existing.Metadata.Id;
            updatedMetadata.CreatedUtc = existing.Metadata.CreatedUtc;
            updatedMetadata.UpdatedUtc = DateTime.UtcNow;

            if (string.IsNullOrWhiteSpace(updatedMetadata.EntryFile))
            {
                updatedMetadata.EntryFile = existing.Metadata.EntryFile;
            }

            NormalizeMetadataDefaults(updatedMetadata, existing.Metadata.Id);

            ValidationResult validation = ScenarioValidator.ValidateMetadata(updatedMetadata);
            if (!validation.IsValid)
            {
                throw new InvalidOperationException(string.Join("; ", validation.Errors));
            }

            string newEntryPath = Path.Combine(existing.FolderPath, updatedMetadata.EntryFile);
            if (updatedMetadata.Engine != ScenarioEngineType.DllPlugin && updatedEntryTextContent != null)
            {
                File.WriteAllText(newEntryPath, updatedEntryTextContent, Encoding.UTF8);
            }

            SaveMetadataFile(existing.FolderPath, updatedMetadata);

            return new ScenarioRecord
            {
                Metadata = updatedMetadata,
                FolderPath = existing.FolderPath
            };
        }

        public bool Delete(string id)
        {
            ScenarioRecord existing = GetById(id);
            if (existing == null)
            {
                return false;
            }

            if (Directory.Exists(existing.FolderPath))
            {
                Directory.Delete(existing.FolderPath, recursive: true);
            }

            return true;
        }

        public ScenarioRecord Duplicate(string id, string newName)
        {
            ScenarioRecord existing = GetById(id);
            if (existing == null)
            {
                throw new KeyNotFoundException("Không tìm thấy kịch bản với mã: " + id);
            }

            string targetName = string.IsNullOrWhiteSpace(newName)
                ? existing.Metadata.Name + " (Bản sao)"
                : newName.Trim();

            ScenarioMetadata cloneMeta = JsonConvert.DeserializeObject<ScenarioMetadata>(
                JsonConvert.SerializeObject(existing.Metadata));
            cloneMeta.Id = Guid.NewGuid().ToString("N");
            cloneMeta.Name = targetName;
            cloneMeta.CreatedUtc = DateTime.UtcNow;
            cloneMeta.UpdatedUtc = DateTime.UtcNow;

            string destFolder = AllocateUniqueFolder(targetName);
            CopyDirectoryContents(existing.FolderPath, destFolder);
            SaveMetadataFile(destFolder, cloneMeta);

            return new ScenarioRecord
            {
                Metadata = cloneMeta,
                FolderPath = destFolder
            };
        }

        public string ReadEntryText(ScenarioRecord record)
        {
            if (record == null || record.Metadata == null)
            {
                return string.Empty;
            }

            if (record.Metadata.Engine == ScenarioEngineType.DllPlugin)
            {
                return string.Empty;
            }

            string entryPath = record.EntryFilePath;
            if (string.IsNullOrWhiteSpace(entryPath) || !File.Exists(entryPath))
            {
                return string.Empty;
            }

            return File.ReadAllText(entryPath, Encoding.UTF8);
        }

        public IList<ScenarioRecord> ImportFile(string filePath, ImportOptions options)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                throw new FileNotFoundException("Không tìm thấy tệp cần nhập.", filePath);
            }

            ImportOptions effectiveOptions = options ?? new ImportOptions();
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".zip")
            {
                return ImportZipPackage(filePath, effectiveOptions);
            }

            List<ScenarioRecord> imported = new List<ScenarioRecord>();
            ScenarioRecord single = ImportSingleNonZipFile(filePath, effectiveOptions);
            if (single != null)
            {
                imported.Add(single);
            }

            return imported;
        }

        public IList<ScenarioRecord> ImportFiles(IEnumerable<string> filePaths, ImportOptions options)
        {
            List<ScenarioRecord> imported = new List<ScenarioRecord>();
            if (filePaths == null)
            {
                return imported;
            }

            foreach (string filePath in filePaths)
            {
                if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                {
                    continue;
                }

                IList<ScenarioRecord> batch = ImportFile(filePath, options);
                for (int i = 0; i < batch.Count; i++)
                {
                    imported.Add(batch[i]);
                }
            }

            return imported;
        }

        public IList<ScenarioRecord> ImportDirectory(string directoryPath, bool recursive, ImportOptions options)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                throw new DirectoryNotFoundException("Không tìm thấy thư mục cần nhập: " + directoryPath);
            }

            ImportOptions effectiveOptions = options ?? new ImportOptions();
            List<ScenarioRecord> imported = new List<ScenarioRecord>();

            // If directory itself is an exported scenario folder containing scenario.meta.json
            string rootMeta = Path.Combine(directoryPath, ScenarioRecord.MetadataFileName);
            if (File.Exists(rootMeta))
            {
                ScenarioRecord rec = ImportScenarioFolder(directoryPath, effectiveOptions);
                if (rec != null)
                {
                    imported.Add(rec);
                }
                return imported;
            }

            // Check immediate subdirectories that contain scenario.meta.json
            HashSet<string> handledSubDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] subDirs = Directory.GetDirectories(directoryPath);
            for (int i = 0; i < subDirs.Length; i++)
            {
                string subDir = subDirs[i];
                if (File.Exists(Path.Combine(subDir, ScenarioRecord.MetadataFileName)))
                {
                    ScenarioRecord rec = ImportScenarioFolder(subDir, effectiveOptions);
                    if (rec != null)
                    {
                        imported.Add(rec);
                        handledSubDirs.Add(subDir);
                    }
                }
            }

            SearchOption searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            string[] files = Directory.GetFiles(directoryPath, "*.*", searchOption);
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                string dirOfFile = Path.GetDirectoryName(file) ?? string.Empty;
                if (IsInsideAnyFolder(dirOfFile, handledSubDirs))
                {
                    continue;
                }

                string fileName = Path.GetFileName(file);
                if (string.Equals(fileName, ScenarioRecord.MetadataFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (DetectEngineFromExtension(file).HasValue || string.Equals(Path.GetExtension(file), ".zip", StringComparison.OrdinalIgnoreCase))
                {
                    IList<ScenarioRecord> res = ImportFile(file, effectiveOptions);
                    for (int j = 0; j < res.Count; j++)
                    {
                        imported.Add(res[j]);
                    }
                }
            }

            return imported;
        }

        public void ExportToZip(string scenarioId, string outputZipPath)
        {
            ScenarioRecord record = GetById(scenarioId);
            if (record == null)
            {
                throw new KeyNotFoundException("Không tìm thấy kịch bản với mã: " + scenarioId);
            }

            if (string.IsNullOrWhiteSpace(outputZipPath))
            {
                throw new ArgumentException("Đường dẫn tệp ZIP xuất ra không được để trống.", nameof(outputZipPath));
            }

            string parent = Path.GetDirectoryName(outputZipPath);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
            }

            if (File.Exists(outputZipPath))
            {
                File.Delete(outputZipPath);
            }

            ZipFile.CreateFromDirectory(record.FolderPath, outputZipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
        }

        public void ExportMultipleToZip(IEnumerable<string> scenarioIds, string outputZipPath)
        {
            if (scenarioIds == null)
            {
                throw new ArgumentNullException(nameof(scenarioIds));
            }

            string tempDir = Path.Combine(Path.GetTempPath(), "InventorFlow_Export_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                int count = 0;
                foreach (string id in scenarioIds)
                {
                    ScenarioRecord rec = GetById(id);
                    if (rec == null)
                    {
                        continue;
                    }

                    string folderName = Path.GetFileName(rec.FolderPath);
                    string target = Path.Combine(tempDir, folderName);
                    CopyDirectoryContents(rec.FolderPath, target);
                    count++;
                }

                if (count == 0)
                {
                    throw new InvalidOperationException("Chưa có kịch bản hợp lệ nào được chọn để xuất.");
                }

                string parent = Path.GetDirectoryName(outputZipPath);
                if (!string.IsNullOrWhiteSpace(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                if (File.Exists(outputZipPath))
                {
                    File.Delete(outputZipPath);
                }

                ZipFile.CreateFromDirectory(tempDir, outputZipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
            }
            finally
            {
                TryDeleteDirectory(tempDir);
            }
        }

        private IList<ScenarioRecord> ImportZipPackage(string zipPath, ImportOptions options)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "InventorFlow_Import_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                ZipFile.ExtractToDirectory(zipPath, tempDir);
                return ImportDirectory(tempDir, recursive: true, options: options);
            }
            finally
            {
                TryDeleteDirectory(tempDir);
            }
        }

        private ScenarioRecord ImportScenarioFolder(string sourceFolder, ImportOptions options)
        {
            string metaPath = Path.Combine(sourceFolder, ScenarioRecord.MetadataFileName);
            string json = File.ReadAllText(metaPath, Encoding.UTF8);
            ScenarioMetadata meta = JsonConvert.DeserializeObject<ScenarioMetadata>(json);
            if (meta == null)
            {
                return null;
            }

            NormalizeMetadataDefaults(meta, Path.GetFileName(sourceFolder));
            ApplyImportOptionOverrides(meta, options);

            ScenarioRecord existing = !string.IsNullOrWhiteSpace(meta.Id) ? GetById(meta.Id) : FindByName(meta.Name);
            string targetFolder;

            if (existing != null && options.OverwriteExisting)
            {
                targetFolder = existing.FolderPath;
                meta.Id = existing.Metadata.Id;
                meta.CreatedUtc = existing.Metadata.CreatedUtc;
                meta.UpdatedUtc = DateTime.UtcNow;
                TryDeleteDirectory(targetFolder);
            }
            else
            {
                meta.Id = Guid.NewGuid().ToString("N");
                meta.CreatedUtc = DateTime.UtcNow;
                meta.UpdatedUtc = DateTime.UtcNow;
                targetFolder = AllocateUniqueFolder(meta.Name);
            }

            CopyDirectoryContents(sourceFolder, targetFolder);
            SaveMetadataFile(targetFolder, meta);

            return new ScenarioRecord
            {
                Metadata = meta,
                FolderPath = targetFolder
            };
        }

        private ScenarioRecord ImportSingleNonZipFile(string filePath, ImportOptions options)
        {
            ScenarioEngineType? detected = DetectEngineFromExtension(filePath);
            if (!detected.HasValue)
            {
                throw new NotSupportedException("Không hỗ trợ định dạng tệp kịch bản: " + Path.GetExtension(filePath));
            }

            string baseName = Path.GetFileNameWithoutExtension(filePath);
            string fileName = Path.GetFileName(filePath);
            ScenarioMetadata meta = new ScenarioMetadata
            {
                Name = baseName,
                Engine = detected.Value,
                EntryFile = fileName,
                Category = !string.IsNullOrWhiteSpace(options.Category) ? options.Category : "Đã nhập",
                Tags = options.Tags != null ? new List<string>(options.Tags) : new List<string>()
            };

            if (detected.Value == ScenarioEngineType.JsonWorkflow)
            {
                string json = File.ReadAllText(filePath, Encoding.UTF8);
                PackagedJsonScenario packaged = TryDeserializePackaged(json);
                if (packaged != null && packaged.Workflow != null)
                {
                    if (packaged.Metadata != null)
                    {
                        meta = packaged.Metadata;
                        meta.Engine = ScenarioEngineType.JsonWorkflow;
                        meta.EntryFile = "workflow.json";
                    }
                    else
                    {
                        meta.Description = packaged.Workflow.Description ?? string.Empty;
                        meta.Variables = packaged.Workflow.Variables ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    }

                    ApplyImportOptionOverrides(meta, options);
                    if (options.TargetDocTypes == null || options.TargetDocTypes.Count == 0)
                    {
                        meta.TargetDocTypes = InferTargetDocTypesFromWorkflow(packaged.Workflow);
                    }

                    string workflowJson = JsonConvert.SerializeObject(packaged.Workflow, Formatting.Indented);
                    return SaveImportedTextScenario(meta, workflowJson, options.OverwriteExisting);
                }

                WorkflowDefinition workflow = ScenarioValidator.ParseWorkflowJson(json);
                meta.Description = workflow.Description ?? string.Empty;
                meta.Variables = workflow.Variables ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                ApplyImportOptionOverrides(meta, options);
                if (options.TargetDocTypes == null || options.TargetDocTypes.Count == 0)
                {
                    meta.TargetDocTypes = InferTargetDocTypesFromWorkflow(workflow);
                }

                return SaveImportedTextScenario(meta, json, options.OverwriteExisting);
            }

            ApplyImportOptionOverrides(meta, options);

            if (detected.Value == ScenarioEngineType.DllPlugin)
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                ScenarioRecord existing = FindByName(meta.Name);
                if (existing != null && options.OverwriteExisting)
                {
                    File.WriteAllBytes(Path.Combine(existing.FolderPath, meta.EntryFile), bytes);
                    meta.Id = existing.Metadata.Id;
                    return Update(existing.Metadata.Id, meta, null);
                }

                return CreateFromBinaryFile(meta, bytes);
            }

            string textContent = File.ReadAllText(filePath, Encoding.UTF8);
            return SaveImportedTextScenario(meta, textContent, options.OverwriteExisting);
        }

        private ScenarioRecord SaveImportedTextScenario(ScenarioMetadata meta, string content, bool overwriteExisting)
        {
            ScenarioRecord existing = FindByName(meta.Name);
            if (existing != null && overwriteExisting)
            {
                return Update(existing.Metadata.Id, meta, content);
            }

            return Create(meta, content);
        }

        private static PackagedJsonScenario TryDeserializePackaged(string json)
        {
            try
            {
                return JsonConvert.DeserializeObject<PackagedJsonScenario>(json);
            }
            catch
            {
                return null;
            }
        }

        private static List<DocumentKind> InferTargetDocTypesFromWorkflow(WorkflowDefinition workflow)
        {
            HashSet<DocumentKind> inferred = new HashSet<DocumentKind>();
            if (workflow != null && workflow.Steps != null)
            {
                for (int i = 0; i < workflow.Steps.Count; i++)
                {
                    string action = workflow.Steps[i].ActionType ?? string.Empty;
                    if (string.Equals(action, WorkflowActionTypes.ExportStep, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(action, WorkflowActionTypes.ExportIges, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(action, WorkflowActionTypes.ExportStl, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(action, WorkflowActionTypes.ExportFlatPatternDxf, StringComparison.OrdinalIgnoreCase))
                    {
                        inferred.Add(DocumentKind.Part);
                    }
                    else if (string.Equals(action, WorkflowActionTypes.ExportBomCsv, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(action, WorkflowActionTypes.SyncIPropertiesToChildren, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(action, WorkflowActionTypes.SetComponentSuppression, StringComparison.OrdinalIgnoreCase))
                    {
                        inferred.Add(DocumentKind.Assembly);
                    }
                    else if (string.Equals(action, WorkflowActionTypes.ExportPdf, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(action, WorkflowActionTypes.ExportDwg, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(action, WorkflowActionTypes.UpdateDrawingSheets, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(action, WorkflowActionTypes.ReplaceTitleBlock, StringComparison.OrdinalIgnoreCase))
                    {
                        inferred.Add(DocumentKind.Drawing);
                    }
                    else if (string.Equals(action, WorkflowActionTypes.ExportPresentationImage, StringComparison.OrdinalIgnoreCase))
                    {
                        inferred.Add(DocumentKind.Presentation);
                    }
                }
            }

            if (inferred.Count == 0)
            {
                inferred.Add(DocumentKind.Any);
            }

            return inferred.ToList();
        }

        private static void ApplyImportOptionOverrides(ScenarioMetadata meta, ImportOptions options)
        {
            if (options == null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(options.Category))
            {
                meta.Category = options.Category.Trim();
            }

            if (options.TargetDocTypes != null && options.TargetDocTypes.Count > 0)
            {
                meta.TargetDocTypes = new List<DocumentKind>(options.TargetDocTypes);
            }

            if (options.Tags != null && options.Tags.Count > 0)
            {
                HashSet<string> merged = new HashSet<string>(meta.Tags ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < options.Tags.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(options.Tags[i]))
                    {
                        merged.Add(options.Tags[i].Trim());
                    }
                }
                meta.Tags = merged.ToList();
            }
        }

        private void PrepareNewMetadata(ScenarioMetadata metadata)
        {
            if (string.IsNullOrWhiteSpace(metadata.Id))
            {
                metadata.Id = Guid.NewGuid().ToString("N");
            }

            if (string.IsNullOrWhiteSpace(metadata.EntryFile))
            {
                metadata.EntryFile = GetDefaultEntryFileName(metadata.Engine);
            }

            metadata.CreatedUtc = DateTime.UtcNow;
            metadata.UpdatedUtc = DateTime.UtcNow;
            NormalizeMetadataDefaults(metadata, metadata.Id);
        }

        private static void NormalizeMetadataDefaults(ScenarioMetadata meta, string fallbackId)
        {
            if (string.IsNullOrWhiteSpace(meta.Id))
            {
                meta.Id = fallbackId;
            }

            if (string.IsNullOrWhiteSpace(meta.Category))
            {
                meta.Category = "Chung";
            }

            if (meta.Tags == null)
            {
                meta.Tags = new List<string>();
            }

            if (meta.TargetDocTypes == null || meta.TargetDocTypes.Count == 0)
            {
                meta.TargetDocTypes = new List<DocumentKind> { DocumentKind.Any };
            }

            if (meta.Variables == null)
            {
                meta.Variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private string AllocateUniqueFolder(string scenarioName)
        {
            string slug = MakeSlug(scenarioName);
            string candidate = Path.Combine(_rootDirectory, slug);
            int suffix = 1;
            while (Directory.Exists(candidate))
            {
                suffix++;
                candidate = Path.Combine(_rootDirectory, slug + "-" + suffix);
            }

            return candidate;
        }

        private static string MakeSlug(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "scenario";
            }

            StringBuilder sb = new StringBuilder(name.Length);
            bool lastDash = false;
            for (int i = 0; i < name.Length; i++)
            {
                char ch = char.ToLowerInvariant(name[i]);
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    lastDash = false;
                }
                else if (!lastDash && sb.Length > 0)
                {
                    sb.Append('-');
                    lastDash = true;
                }
            }

            string result = sb.ToString().Trim('-');
            if (result.Length > 48)
            {
                result = result.Substring(0, 48).Trim('-');
            }

            return string.IsNullOrEmpty(result) ? "scenario" : result;
        }

        private static void SaveMetadataFile(string folderPath, ScenarioMetadata metadata)
        {
            string metaPath = Path.Combine(folderPath, ScenarioRecord.MetadataFileName);
            string json = JsonConvert.SerializeObject(metadata, Formatting.Indented);
            File.WriteAllText(metaPath, json, Encoding.UTF8);
        }

        private static void CopyDirectoryContents(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);

            string[] files = Directory.GetFiles(sourceDir);
            for (int i = 0; i < files.Length; i++)
            {
                string destFile = Path.Combine(destDir, Path.GetFileName(files[i]));
                File.Copy(files[i], destFile, overwrite: true);
            }

            string[] subDirs = Directory.GetDirectories(sourceDir);
            for (int i = 0; i < subDirs.Length; i++)
            {
                string destSub = Path.Combine(destDir, Path.GetFileName(subDirs[i]));
                CopyDirectoryContents(subDirs[i], destSub);
            }
        }

        private static bool IsInsideAnyFolder(string path, HashSet<string> parentFolders)
        {
            string normalized = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string parent in parentFolders)
            {
                string normParent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(normalized, normParent, StringComparison.OrdinalIgnoreCase)
                    || normalized.StartsWith(normParent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsIgnoreCase(string source, string term)
        {
            return !string.IsNullOrEmpty(source)
                && source.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup of temp/deleted directories.
            }
        }
    }
}
