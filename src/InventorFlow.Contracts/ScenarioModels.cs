using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace InventorFlow.Contracts
{
    /// <summary>
    /// Stored metadata inside each scenario folder (scenario.meta.json).
    /// </summary>
    public class ScenarioMetadata
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = "Chung";
        public List<string> Tags { get; set; } = new List<string>();

        [JsonConverter(typeof(StringEnumConverter))]
        public ScenarioEngineType Engine { get; set; } = ScenarioEngineType.JsonWorkflow;

        public string EntryFile { get; set; } = "workflow.json";

        [JsonProperty(ItemConverterType = typeof(StringEnumConverter), ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<DocumentKind> TargetDocTypes { get; set; } = new List<DocumentKind> { DocumentKind.Any };

        [JsonConverter(typeof(StringEnumConverter))]
        public ExecutionScope DefaultScope { get; set; } = ExecutionScope.ActiveDocument;

        public Dictionary<string, string> Variables { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public bool StopOnError { get; set; } = true;
        public bool Enabled { get; set; } = true;
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// Represents a loaded scenario record on disk.
    /// </summary>
    public class ScenarioRecord
    {
        public const string MetadataFileName = "scenario.meta.json";

        public ScenarioMetadata Metadata { get; set; } = new ScenarioMetadata();
        public string FolderPath { get; set; } = string.Empty;

        [JsonIgnore]
        public string EntryFilePath
        {
            get
            {
                if (string.IsNullOrWhiteSpace(FolderPath) || Metadata == null || string.IsNullOrWhiteSpace(Metadata.EntryFile))
                {
                    return string.Empty;
                }

                return Path.Combine(FolderPath, Metadata.EntryFile);
            }
        }

        public string GetMetaFilePath()
        {
            return string.IsNullOrWhiteSpace(FolderPath)
                ? string.Empty
                : Path.Combine(FolderPath, MetadataFileName);
        }
    }

    /// <summary>
    /// User-specified options when importing files, folders, or zip packages into the repository.
    /// </summary>
    public class ImportOptions
    {
        public string Category { get; set; }
        public List<DocumentKind> TargetDocTypes { get; set; }
        public List<string> Tags { get; set; }
        public bool OverwriteExisting { get; set; }
    }

    /// <summary>
    /// Validation outcome for scenario metadata and entry script/workflow content.
    /// </summary>
    public class ValidationResult
    {
        public List<string> Errors { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();

        public bool IsValid
        {
            get { return Errors.Count == 0; }
        }

        public void AddError(string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                Errors.Add(message);
            }
        }

        public void AddWarning(string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                Warnings.Add(message);
            }
        }
    }
}
