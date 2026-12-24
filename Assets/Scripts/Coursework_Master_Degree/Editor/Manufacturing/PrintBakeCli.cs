using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEditor;
using UnityEngine;

#pragma warning disable 0649

namespace Coursework_Master_Degree.Editor.Manufacturing
{
    [Serializable]
    public sealed class PrintBakeProfileDto
    {
        public string material;
        public string speed;
        public string ini;
    }

    [Serializable]
    public sealed class PrintBakeAnchorDto
    {
        public string layer;
        public string speed;
        public string infill;
        public string supports;
        public float scale;
    }

    [Serializable]
    public sealed class PrintBakePrinterDto
    {
        public string id;
        public string displayName;
        public string output;
        public string referenceObjectId;
        public float[] layerHeightsMm;
        public float[] scalePoints;
        public PrintBakeAnchorDto[] calibrationAnchors;
        public PrintBakeProfileDto[] profiles;
    }

    [Serializable]
    internal sealed class ExistingPrintProfileDto
    {
        public float[] scalePoints;
        public string[] materials;
        public ExistingPrintProfileObjectDto[] objects;
    }

    [Serializable]
    internal sealed class ExistingPrintProfileObjectDto
    {
        public string objectId;
        public string source;
    }

#pragma warning restore 0649

    public sealed class PrintProfileSummary
    {
        public bool Exists;
        public List<string> FullBakedObjectIds = new List<string>();
        public Dictionary<string, string> ObjectSources =
            new Dictionary<string, string>(StringComparer.Ordinal);
        public float[] ScalePoints = Array.Empty<float>();
        public string[] Materials = Array.Empty<string>();
        public string Error;

        public string SourceOf(string objectId)
        {
            if (string.IsNullOrWhiteSpace(objectId) ||
                !ObjectSources.TryGetValue(objectId, out string source))
            {
                return string.Empty;
            }

            return source;
        }
    }

    /// <summary>
    /// Thin bridge between the editor window and the external Python CLI.
    /// All slicing logic lives in Tools/Manufacturing/print-bake/bake.py.
    /// </summary>
    public static class PrintBakeCli
    {
        public static string ProjectRoot =>
            Directory.GetParent(Application.dataPath).FullName;

        public static string PipelineDirectory => Path.Combine(
            ProjectRoot,
            "Tools",
            "Manufacturing",
            "print-bake");

        public static string PrintersDirectory =>
            Path.Combine(PipelineDirectory, "printers");

        public static List<PrintBakePrinterDto> LoadPrinters(
            out List<string> errors)
        {
            errors = new List<string>();
            List<PrintBakePrinterDto> printers =
                new List<PrintBakePrinterDto>();

            if (!Directory.Exists(PrintersDirectory))
            {
                errors.Add(
                    $"Missing bake config directory: {PrintersDirectory}");
                return printers;
            }

            string[] files = Directory.GetFiles(
                PrintersDirectory,
                "*.json",
                SearchOption.TopDirectoryOnly);

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    string text = File.ReadAllText(files[i]);
                    PrintBakePrinterDto printer =
                        JsonUtility.FromJson<PrintBakePrinterDto>(text);

                    if (printer == null ||
                        string.IsNullOrWhiteSpace(printer.id))
                    {
                        errors.Add(
                            $"Printer config has no id: {files[i]}");
                        continue;
                    }

                    printers.Add(printer);
                }
                catch (Exception exception)
                {
                    errors.Add(
                        $"Could not read {Path.GetFileName(files[i])}: " +
                        exception.Message);
                }
            }

            if (printers.Count == 0)
            {
                errors.Add("No printer bake configs were found.");
            }

            return printers;
        }

        public static PrintProfileSummary LoadProfileSummary(
            PrintBakePrinterDto printer)
        {
            PrintProfileSummary summary = new PrintProfileSummary();

            if (printer == null || string.IsNullOrWhiteSpace(printer.output))
            {
                return summary;
            }

            string path = Path.IsPathRooted(printer.output)
                ? printer.output
                : Path.Combine(ProjectRoot, printer.output);

            if (!File.Exists(path))
            {
                return summary;
            }

            try
            {
                string text = File.ReadAllText(path);
                ExistingPrintProfileDto profile =
                    JsonUtility.FromJson<ExistingPrintProfileDto>(text);

                if (profile == null)
                {
                    summary.Error =
                        $"Existing print profile is empty: {path}";
                    return summary;
                }

                summary.Exists = true;
                summary.ScalePoints = profile.scalePoints ??
                    Array.Empty<float>();
                summary.Materials = profile.materials ??
                    Array.Empty<string>();

                if (profile.objects == null)
                {
                    return summary;
                }

                for (int i = 0; i < profile.objects.Length; i++)
                {
                    ExistingPrintProfileObjectDto obj = profile.objects[i];

                    if (obj == null ||
                        string.IsNullOrWhiteSpace(obj.objectId) ||
                        summary.ObjectSources.ContainsKey(obj.objectId))
                    {
                        continue;
                    }

                    string source = string.IsNullOrWhiteSpace(obj.source)
                        ? "full"
                        : obj.source.Trim().ToLowerInvariant();

                    summary.ObjectSources.Add(obj.objectId, source);

                    if (string.Equals(
                            source,
                            "full",
                            StringComparison.Ordinal))
                    {
                        summary.FullBakedObjectIds.Add(obj.objectId);
                    }
                }
            }
            catch (Exception exception)
            {
                summary = new PrintProfileSummary
                {
                    Error =
                        $"Could not read existing print profile {path}: " +
                        exception.Message
                };
            }

            return summary;
        }

        [DllImport("libc", SetLastError = true)]
        private static extern int access(string path, int mode);

        private static bool IsExecutableFile(string path)
        {
            if (!File.Exists(path))
            {
                return false;
            }

            if (Path.DirectorySeparatorChar == '\\')
            {
                return true;
            }

            try
            {
                // X_OK: Python's shutil.which and Process.Start both require
                // the executable permission bit, not just file existence.
                return access(path, 1) == 0;
            }
            catch (Exception)
            {
                // Keep a working fallback if libc interop is unavailable.
                return true;
            }
        }

        public static bool TryResolveExecutable(
            string command,
            out string resolvedPath)
        {
            resolvedPath = null;

            if (string.IsNullOrWhiteSpace(command))
            {
                return false;
            }

            string value = command.Trim();

            if (Path.IsPathRooted(value) ||
                value.IndexOf(Path.DirectorySeparatorChar) >= 0 ||
                value.IndexOf(Path.AltDirectorySeparatorChar) >= 0)
            {
                string candidate = Path.IsPathRooted(value)
                    ? value
                    : Path.Combine(ProjectRoot, value);

                if (!IsExecutableFile(candidate))
                {
                    return false;
                }

                resolvedPath = Path.GetFullPath(candidate);
                return true;
            }

            string pathVariable = Environment.GetEnvironmentVariable("PATH");

            if (string.IsNullOrEmpty(pathVariable))
            {
                return false;
            }

            string[] directories = pathVariable.Split(Path.PathSeparator);

            for (int i = 0; i < directories.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(directories[i]))
                {
                    continue;
                }

                string candidate = Path.Combine(directories[i].Trim(), value);

                if (IsExecutableFile(candidate))
                {
                    resolvedPath = Path.GetFullPath(candidate);
                    return true;
                }
            }

            return false;
        }

        public static string BuildRunScript(
            string workDirectory,
            string manifestPath,
            IReadOnlyList<string> printerIds,
            IReadOnlyList<string> materials,
            IReadOnlyList<string> scales,
            int jobs,
            bool force,
            string mode,
            string referenceObjectId,
            string pythonPath,
            string prusaSlicerPath,
            IReadOnlyDictionary<string, IReadOnlyList<string>>
                printerMaterials = null,
            IReadOnlyDictionary<string, IReadOnlyList<string>>
                printerScales = null)
        {
            Directory.CreateDirectory(workDirectory);

            string scriptPath = Path.Combine(workDirectory, "run.sh");
            string logPath = Path.Combine(workDirectory, "bake.log");
            string bakePy = Path.Combine(PipelineDirectory, "bake.py");

            StringBuilder command = new StringBuilder();
            command.Append("#!/usr/bin/env bash\n");
            command.Append("set -euo pipefail\n");
            command.Append("cd ");
            command.Append(Quote(ProjectRoot));
            command.Append('\n');
            command.Append(Quote(string.IsNullOrWhiteSpace(pythonPath)
                ? "python3"
                : pythonPath));
            command.Append(' ');
            command.Append(Quote(bakePy));
            command.Append(" \\\n");
            command.Append("  --manifest ");
            command.Append(Quote(manifestPath));
            command.Append(" \\\n");
            command.Append("  --mode ");
            command.Append(string.IsNullOrWhiteSpace(mode) ? "full" : mode);
            command.Append(" \\\n");

            if (string.Equals(
                    mode,
                    "calibrated",
                    StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(referenceObjectId))
            {
                command.Append("  --reference-object ");
                command.Append(Quote(referenceObjectId.Trim()));
                command.Append(" \\\n");
            }

            command.Append("  --printers ");
            command.Append(Quote(Join(printerIds)));
            command.Append(" \\\n");

            bool hasPrinterMaterials = AppendPrinterMapOption(
                command,
                "--printer-materials",
                printerMaterials);

            if (!hasPrinterMaterials &&
                materials != null &&
                materials.Count > 0)
            {
                command.Append("  --materials ");
                command.Append(Quote(Join(materials)));
                command.Append(" \\\n");
            }

            bool hasPrinterScales = AppendPrinterMapOption(
                command,
                "--printer-scales",
                printerScales);

            if (!hasPrinterScales &&
                scales != null &&
                scales.Count > 0)
            {
                command.Append("  --scales ");
                command.Append(Quote(Join(scales)));
                command.Append(" \\\n");
            }

            command.Append("  --jobs ");
            command.Append(Mathf.Max(1, jobs));
            command.Append(" \\\n");

            if (force)
            {
                command.Append("  --force \\\n");
            }

            if (!string.IsNullOrWhiteSpace(prusaSlicerPath))
            {
                command.Append("  --prusa-slicer ");
                command.Append(Quote(prusaSlicerPath.Trim()));
                command.Append(" \\\n");
            }

            command.Append("  2>&1 | tee ");
            command.Append(Quote(logPath));
            command.Append('\n');

            File.WriteAllText(
                scriptPath,
                command.ToString(),
                new UTF8Encoding(false));

            return scriptPath;
        }

        public static string BuildCheckScript(
            string workDirectory,
            string manifestPath,
            IReadOnlyList<string> printerIds,
            IReadOnlyList<string> materials,
            IReadOnlyList<string> scales,
            string mode,
            string referenceObjectId,
            string pythonPath,
            string prusaSlicerPath,
            IReadOnlyDictionary<string, IReadOnlyList<string>>
                printerMaterials = null,
            IReadOnlyDictionary<string, IReadOnlyList<string>>
                printerScales = null)
        {
            Directory.CreateDirectory(workDirectory);

            string scriptPath = Path.Combine(workDirectory, "validate.sh");
            string bakePy = Path.Combine(PipelineDirectory, "bake.py");

            StringBuilder command = new StringBuilder();
            command.Append("#!/usr/bin/env bash\n");
            command.Append("set -euo pipefail\n");
            command.Append("cd ");
            command.Append(Quote(ProjectRoot));
            command.Append('\n');
            command.Append(Quote(string.IsNullOrWhiteSpace(pythonPath)
                ? "python3"
                : pythonPath));
            command.Append(' ');
            command.Append(Quote(bakePy));
            command.Append(" --check \\\n");
            command.Append("  --manifest ");
            command.Append(Quote(manifestPath));
            command.Append(" \\\n");
            command.Append("  --mode ");
            command.Append(string.IsNullOrWhiteSpace(mode) ? "full" : mode);
            command.Append(" \\\n");

            if (string.Equals(
                    mode,
                    "calibrated",
                    StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(referenceObjectId))
            {
                command.Append("  --reference-object ");
                command.Append(Quote(referenceObjectId.Trim()));
                command.Append(" \\\n");
            }

            command.Append("  --printers ");
            command.Append(Quote(Join(printerIds)));
            command.Append(" \\\n");

            bool hasPrinterMaterials = AppendPrinterMapOption(
                command,
                "--printer-materials",
                printerMaterials);

            if (!hasPrinterMaterials &&
                materials != null &&
                materials.Count > 0)
            {
                command.Append("  --materials ");
                command.Append(Quote(Join(materials)));
                command.Append(" \\\n");
            }

            bool hasPrinterScales = AppendPrinterMapOption(
                command,
                "--printer-scales",
                printerScales);

            if (!hasPrinterScales &&
                scales != null &&
                scales.Count > 0)
            {
                command.Append("  --scales ");
                command.Append(Quote(Join(scales)));
                command.Append(" \\\n");
            }

            if (!string.IsNullOrWhiteSpace(prusaSlicerPath))
            {
                command.Append("  --prusa-slicer ");
                command.Append(Quote(prusaSlicerPath.Trim()));
                command.Append(" \\\n");
            }

            command.Append("  2>&1");
            command.Append('\n');

            File.WriteAllText(
                scriptPath,
                command.ToString(),
                new UTF8Encoding(false));

            return scriptPath;
        }

        public static string BuildCommand(string scriptPath)
        {
            return "bash " + Quote(scriptPath);
        }

        private static bool AppendPrinterMapOption(
            StringBuilder command,
            string option,
            IReadOnlyDictionary<string, IReadOnlyList<string>> map)
        {
            if (map == null || map.Count == 0)
            {
                return false;
            }

            List<string> keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.Ordinal);
            List<string> entries = new List<string>();

            for (int i = 0; i < keys.Count; i++)
            {
                map.TryGetValue(keys[i], out IReadOnlyList<string> values);
                entries.Add(keys[i].Trim() + "=" + Join(values));
            }

            command.Append("  ");
            command.Append(option);
            command.Append(' ');
            command.Append(Quote(string.Join(";", entries)));
            command.Append(" \\\n");
            return true;
        }

        public static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "''";
            }

            return "'" + value.Replace("'", "'\\''") + "'";
        }

        private static string Join(IReadOnlyList<string> values)
        {
            if (values == null)
            {
                return string.Empty;
            }

            List<string> cleaned = new List<string>();

            for (int i = 0; i < values.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(values[i]))
                {
                    cleaned.Add(values[i].Trim());
                }
            }

            return string.Join(",", cleaned);
        }
    }
}
