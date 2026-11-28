using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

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

        public static string BuildRunScript(
            string workDirectory,
            string manifestPath,
            IReadOnlyList<string> printerIds,
            IReadOnlyList<string> materials,
            IReadOnlyList<string> scales,
            int jobs,
            bool force,
            string mode,
            string pythonPath,
            string prusaSlicerPath)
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
            command.Append("  --printers ");
            command.Append(Quote(Join(printerIds)));
            command.Append(" \\\n");

            if (materials != null && materials.Count > 0)
            {
                command.Append("  --materials ");
                command.Append(Quote(Join(materials)));
                command.Append(" \\\n");
            }

            command.Append("  --scales ");
            command.Append(Quote(Join(scales)));
            command.Append(" \\\n");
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

        public static string BuildCommand(string scriptPath)
        {
            return "bash " + Quote(scriptPath);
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
