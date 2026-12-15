using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using InventorFlow.Contracts;

namespace InventorFlow.Core
{
    /// <summary>
    /// Resolves {Token} placeholders from DocumentInfo and scenario variables safely for text and file paths.
    /// </summary>
    public static class TemplateResolver
    {
        private static readonly Regex TokenRegex = new Regex(@"\{([A-Za-z0-9_.\-]+)\}", RegexOptions.Compiled);

        public static Dictionary<string, string> BuildTokenMap(DocumentInfo docInfo, IDictionary<string, string> variables)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (docInfo != null)
            {
                string filePath = docInfo.FilePath ?? string.Empty;
                string fileNameNoExt = string.IsNullOrWhiteSpace(filePath)
                    ? SanitizeFallback(docInfo.DisplayName)
                    : Path.GetFileNameWithoutExtension(filePath);
                string fileNameWithExt = string.IsNullOrWhiteSpace(filePath)
                    ? SanitizeFallback(docInfo.DisplayName)
                    : Path.GetFileName(filePath);
                string fileDir = string.IsNullOrWhiteSpace(filePath)
                    ? string.Empty
                    : (Path.GetDirectoryName(filePath) ?? string.Empty);

                map["FileName"] = fileNameNoExt ?? string.Empty;
                map["FileNameWithExt"] = fileNameWithExt ?? string.Empty;
                map["FileDir"] = fileDir;
                map["FilePath"] = filePath;
                map["PartNumber"] = !string.IsNullOrWhiteSpace(docInfo.PartNumber) ? docInfo.PartNumber : (fileNameNoExt ?? string.Empty);
                map["Material"] = docInfo.Material ?? string.Empty;
                map["Revision"] = docInfo.Revision ?? string.Empty;
                map["Project"] = docInfo.Project ?? string.Empty;
                map["Thickness"] = docInfo.ThicknessMm.ToString("0.###", CultureInfo.InvariantCulture);
                map["DocType"] = docInfo.DocumentKind.ToString();
            }

            map["Date"] = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            map["DateTime"] = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

            if (variables != null)
            {
                foreach (KeyValuePair<string, string> kvp in variables)
                {
                    if (!string.IsNullOrWhiteSpace(kvp.Key))
                    {
                        map[kvp.Key] = kvp.Value ?? string.Empty;
                    }
                }
            }

            return map;
        }

        public static string ResolveText(string template, DocumentInfo docInfo, IDictionary<string, string> variables)
        {
            if (string.IsNullOrEmpty(template))
            {
                return template ?? string.Empty;
            }

            Dictionary<string, string> map = BuildTokenMap(docInfo, variables);
            return ResolveWithMap(template, map, sanitizeForFileNamePart: false);
        }

        public static string ResolvePath(string pathTemplate, DocumentInfo docInfo, IDictionary<string, string> variables)
        {
            if (string.IsNullOrWhiteSpace(pathTemplate))
            {
                return string.Empty;
            }

            Dictionary<string, string> map = BuildTokenMap(docInfo, variables);
            // Resolve in up to two passes so a variable like outputDir="{FileDir}\\Export\\{Project}" expands cleanly.
            string pass1 = ResolveWithMap(pathTemplate, map, sanitizeForFileNamePart: false);
            string resolved = ResolveWithMap(pass1, map, sanitizeForFileNamePart: false);

            // Re-run with path-part sanitization only on substituted values when tokens were directly replaced.
            // To avoid stripping ':' or '\' inside variables like {outputDir}, only sanitize doc-derived tokens that sit in filenames.
            return resolved;
        }

        public static string ResolveSafeOutputPath(string pathTemplate, DocumentInfo docInfo, IDictionary<string, string> variables)
        {
            if (string.IsNullOrWhiteSpace(pathTemplate))
            {
                return string.Empty;
            }

            Dictionary<string, string> map = BuildTokenMap(docInfo, variables);

            // First expand variable references that themselves represent directories (e.g. {outputDir}, {FileDir})
            Dictionary<string, string> expandedVars = new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase);
            if (variables != null)
            {
                foreach (KeyValuePair<string, string> kvp in variables)
                {
                    if (!string.IsNullOrWhiteSpace(kvp.Key))
                    {
                        expandedVars[kvp.Key] = ResolveWithMap(kvp.Value ?? string.Empty, map, sanitizeForFileNamePart: false);
                    }
                }
            }

            string withVars = TokenRegex.Replace(pathTemplate, match =>
            {
                string key = match.Groups[1].Value;
                string val;
                if (!expandedVars.TryGetValue(key, out val))
                {
                    return match.Value;
                }

                // Do not strip path separators from directory tokens
                if (string.Equals(key, "FileDir", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, "FilePath", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, "outputDir", StringComparison.OrdinalIgnoreCase)
                    || key.EndsWith("Dir", StringComparison.OrdinalIgnoreCase)
                    || key.EndsWith("Path", StringComparison.OrdinalIgnoreCase))
                {
                    return val;
                }

                return SanitizeFileNameSegment(val);
            });

            return withVars;
        }

        public static string SanitizeFileNameSegment(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                bool isBad = false;
                for (int j = 0; j < invalid.Length; j++)
                {
                    if (ch == invalid[j])
                    {
                        isBad = true;
                        break;
                    }
                }

                sb.Append(isBad ? '_' : ch);
            }

            return sb.ToString().Trim();
        }

        private static string ResolveWithMap(string template, IDictionary<string, string> map, bool sanitizeForFileNamePart)
        {
            return TokenRegex.Replace(template, match =>
            {
                string key = match.Groups[1].Value;
                string val;
                if (!map.TryGetValue(key, out val))
                {
                    return match.Value;
                }

                return sanitizeForFileNamePart ? SanitizeFileNameSegment(val) : val;
            });
        }

        private static string SanitizeFallback(string displayName)
        {
            return string.IsNullOrWhiteSpace(displayName)
                ? "Document"
                : Path.GetFileNameWithoutExtension(displayName);
        }
    }
}
