using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;

namespace Coursework_Master_Degree.Editor.Manufacturing
{
    /// <summary>
    /// Thin authoring front-end for the external PrusaSlicer bake. It scans
    /// printable objects, exports prefabs to STL, shows the exact CLI command,
    /// can run it, and refreshes the generated profiles. Slicing logic lives
    /// in Tools/Manufacturing/print-bake/bake.py.
    /// </summary>
    public sealed class PrintEstimateBakerWindow : EditorWindow
    {
        private sealed class ObjectEntry
        {
            public ObjectToPrintMetaSO Meta;
            public bool Selected;
        }

        private sealed class MaterialEntry
        {
            public string Name;
            public bool Selected;
        }

        private sealed class PrinterEntry
        {
            public PrintBakePrinterDto Config;
            public bool Selected;
            public List<MaterialEntry> Materials = new List<MaterialEntry>();
        }

        private const string PythonPrefKey = "PrintBake.Python";
        private const string SlicerPrefKey = "PrintBake.PrusaSlicer";
        private const int MaxLogCharacters = 60000;

        private readonly List<ObjectEntry> objects = new List<ObjectEntry>();
        private readonly List<PrinterEntry> printers = new List<PrinterEntry>();
        private readonly List<ObjectToPrintMetaSO> manualObjects =
            new List<ObjectToPrintMetaSO>();
        private readonly List<string> scanErrors = new List<string>();
        private readonly ConcurrentQueue<string> processOutput =
            new ConcurrentQueue<string>();
        private readonly StringBuilder log = new StringBuilder();

        private Vector2 pageScroll;
        private Vector2 objectScroll;
        private Vector2 printerScroll;
        private Vector2 commandScroll;
        private ObjectToPrintMetaSO manualObject;
        private string pythonPath = "python3";
        private string prusaSlicerPath = "prusa-slicer";
        private string scales = "0.25,0.5,1,2";
        private int jobs = 2;
        private bool force;
        private string bakeMode = "calibrated";
        private string workDirectory;
        private string manifestPath;
        private string runScriptPath;
        private string command;
        private string statusText = "Select objects, printers and materials, then Prepare.";
        private Process process;
        private bool running;
        private bool exitSeen;
        private int exitCode;

        [MenuItem("Tools/Manufacturing/Print Estimate Baker")]
        private static void Open()
        {
            GetWindow<PrintEstimateBakerWindow>(
                "Print Estimate Baker");
        }

        private void OnEnable()
        {
            minSize = new Vector2(760.0f, 760.0f);
            pythonPath = EditorPrefs.GetString(PythonPrefKey, "python3");

            string dockerSlicer = Path.Combine(
                PrintBakeCli.PipelineDirectory,
                "prusa-slicer-docker.sh");
            string defaultSlicer = File.Exists(dockerSlicer)
                ? dockerSlicer
                : "prusa-slicer";

            prusaSlicerPath = EditorPrefs.GetString(
                SlicerPrefKey,
                defaultSlicer);
            RefreshObjects();
            RefreshPrinters();
        }

        private void OnDisable()
        {
            EditorApplication.update -= UpdateProcess;
        }

        private void OnGUI()
        {
            pageScroll = EditorGUILayout.BeginScrollView(pageScroll);

            EditorGUILayout.LabelField(
                "Print Estimate Baker",
                EditorStyles.boldLabel);

            EditorGUILayout.HelpBox(
                "PrusaSlicer is an authoring-time tool only. This window " +
                "exports printable prefabs to STL and prepares/runs the " +
                "external Python bake. It never slices inside Unity.",
                MessageType.None);

            DrawPrerequisites();
            DrawObjects();
            DrawPrinters();
            DrawOptions();
            DrawActions();
            DrawCommand();
            DrawLog();

            EditorGUILayout.EndScrollView();
        }

        private void DrawPrerequisites()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Prerequisites", EditorStyles.boldLabel);

            pythonPath = EditorGUILayout.TextField("Python", pythonPath);
            prusaSlicerPath = EditorGUILayout.TextField(
                "PrusaSlicer",
                prusaSlicerPath);

            if (!string.Equals(
                    pythonPath,
                    EditorPrefs.GetString(PythonPrefKey, "python3"),
                    StringComparison.Ordinal))
            {
                EditorPrefs.SetString(PythonPrefKey, pythonPath);
            }

            if (!string.Equals(
                    prusaSlicerPath,
                    EditorPrefs.GetString(SlicerPrefKey, "prusa-slicer"),
                    StringComparison.Ordinal))
            {
                EditorPrefs.SetString(SlicerPrefKey, prusaSlicerPath);
            }

            string bakePy = Path.Combine(
                PrintBakeCli.PipelineDirectory,
                "bake.py");

            DrawPathStatus("bake.py", File.Exists(bakePy), bakePy);
            DrawPathStatus(
                "printer configs",
                Directory.Exists(PrintBakeCli.PrintersDirectory),
                PrintBakeCli.PrintersDirectory);

            if (scanErrors.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    string.Join("\n", scanErrors),
                    MessageType.Warning);
            }

            EditorGUILayout.EndVertical();
        }

        private static void DrawPathStatus(
            string label,
            bool exists,
            string path)
        {
            EditorGUILayout.LabelField(
                label,
                (exists ? "✓ " : "✗ ") + path,
                EditorStyles.miniLabel);
        }

        private void DrawObjects()
        {
            EditorGUILayout.BeginVertical("box");

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(
                    $"Objects ({CountSelectedObjects()}/{objects.Count})",
                    EditorStyles.boldLabel);

                if (GUILayout.Button("Rescan", GUILayout.Width(80.0f)))
                {
                    RefreshObjects();
                    MarkDirty();
                }

                if (GUILayout.Button("All", GUILayout.Width(50.0f)))
                {
                    SetAllObjects(true);
                    MarkDirty();
                }

                if (GUILayout.Button("None", GUILayout.Width(50.0f)))
                {
                    SetAllObjects(false);
                    MarkDirty();
                }
            }

            objectScroll = EditorGUILayout.BeginScrollView(
                objectScroll,
                GUILayout.Height(150.0f));

            for (int i = 0; i < objects.Count; i++)
            {
                ObjectEntry entry = objects[i];

                if (entry.Meta == null)
                {
                    continue;
                }

                string label = entry.Meta.Name;

                if (string.IsNullOrWhiteSpace(label))
                {
                    label = entry.Meta.name;
                }

                bool selected = EditorGUILayout.ToggleLeft(
                    label,
                    entry.Selected);

                if (selected != entry.Selected)
                {
                    entry.Selected = selected;
                    MarkDirty();
                }

                if (entry.Meta.Prefab == null)
                {
                    EditorGUILayout.HelpBox(
                        $"{label} has no prefab and cannot be baked.",
                        MessageType.Warning);
                }

                EditorGUILayout.LabelField(
                    entry.Meta.Id,
                    EditorStyles.miniLabel);
            }

            EditorGUILayout.EndScrollView();

            using (new EditorGUILayout.HorizontalScope())
            {
                manualObject = (ObjectToPrintMetaSO)EditorGUILayout.ObjectField(
                    manualObject,
                    typeof(ObjectToPrintMetaSO),
                    false);

                if (GUILayout.Button("Add", GUILayout.Width(60.0f)) &&
                    manualObject != null)
                {
                    AddManualObject(manualObject);
                    manualObject = null;
                }
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawPrinters()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField(
                "Printers and materials",
                EditorStyles.boldLabel);

            printerScroll = EditorGUILayout.BeginScrollView(
                printerScroll,
                GUILayout.Height(150.0f));

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (printer.Config == null)
                {
                    continue;
                }

                bool selected = EditorGUILayout.ToggleLeft(
                    string.IsNullOrWhiteSpace(printer.Config.displayName)
                        ? printer.Config.id
                        : $"{printer.Config.displayName} ({printer.Config.id})",
                    printer.Selected);

                if (selected != printer.Selected)
                {
                    printer.Selected = selected;
                    MarkDirty();
                }

                EditorGUI.indentLevel++;

                for (int m = 0; m < printer.Materials.Count; m++)
                {
                    MaterialEntry material = printer.Materials[m];
                    bool materialSelected = EditorGUILayout.ToggleLeft(
                        material.Name,
                        material.Selected);

                    if (materialSelected != material.Selected)
                    {
                        material.Selected = materialSelected;
                        MarkDirty();
                    }
                }

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawOptions()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Bake options", EditorStyles.boldLabel);

            string[] modes =
            {
                "Full matrix (measure every cell)",
                "Calibrated (bunny reference + anchors)"
            };
            int modeIndex = bakeMode == "full" ? 0 : 1;
            int newModeIndex = EditorGUILayout.Popup(
                "Mode",
                modeIndex,
                modes);

            if (newModeIndex != modeIndex)
            {
                bakeMode = newModeIndex == 0 ? "full" : "calibrated";
                MarkDirty();
            }

            if (bakeMode == "calibrated")
            {
                EditorGUILayout.HelpBox(
                    "Requires the full bunny profile already imported. " +
                    "Measures one-factor anchors and the base setting at " +
                    "each scale, then derives the rest from the bunny.",
                    MessageType.None);
            }

            string newScales = EditorGUILayout.TextField(
                new GUIContent(
                    "Scale points",
                    "Comma-separated, positive, must include 1.0."),
                scales);

            if (newScales != scales)
            {
                scales = newScales;
                MarkDirty();
            }

            int newJobs = EditorGUILayout.IntSlider(
                new GUIContent(
                    "Parallel jobs",
                    "Number of concurrent PrusaSlicer processes."),
                jobs,
                1,
                16);

            if (newJobs != jobs)
            {
                jobs = newJobs;
                MarkDirty();
            }

            bool newForce = EditorGUILayout.Toggle(
                new GUIContent(
                    "Force re-bake",
                    "Ignore the cache and re-slice every selected cell."),
                force);

            if (newForce != force)
            {
                force = newForce;
                MarkDirty();
            }

            EditorGUILayout.LabelField(
                "Estimated jobs",
                (EstimateJobCount()).ToString("N0"),
                EditorStyles.miniLabel);

            EditorGUILayout.LabelField(statusText, EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
        }

        private void DrawActions()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUI.enabled = !running;

                if (GUILayout.Button("Prepare", GUILayout.Height(30.0f)))
                {
                    Prepare();
                }

                GUI.enabled = !running;

                if (GUILayout.Button(
                        running ? "Running..." : "Run in Editor",
                        GUILayout.Height(30.0f)))
                {
                    RunInEditor();
                }

                GUI.enabled = !running && !string.IsNullOrEmpty(runScriptPath);

                if (GUILayout.Button("Open Terminal", GUILayout.Height(30.0f)))
                {
                    OpenTerminal();
                }

                GUI.enabled = !string.IsNullOrEmpty(command);

                if (GUILayout.Button("Copy Command", GUILayout.Height(30.0f)))
                {
                    EditorGUIUtility.systemCopyBuffer = command;
                    statusText = "Command copied.";
                }

                GUI.enabled = running;

                if (GUILayout.Button("Cancel", GUILayout.Height(30.0f)))
                {
                    CancelBake();
                }

                GUI.enabled = !string.IsNullOrEmpty(workDirectory);

                if (GUILayout.Button("Open Work Folder", GUILayout.Height(30.0f)))
                {
                    EditorUtility.RevealInFinder(workDirectory);
                }

                GUI.enabled = true;
            }
        }

        private void DrawCommand()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Command", EditorStyles.boldLabel);
            commandScroll = EditorGUILayout.BeginScrollView(
                commandScroll,
                GUILayout.Height(54.0f));
            EditorGUILayout.TextArea(
                string.IsNullOrEmpty(command) ? "(prepare first)" : command);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawLog()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Log", EditorStyles.boldLabel);
            EditorGUILayout.TextArea(
                log.ToString(),
                GUILayout.Height(180.0f),
                GUILayout.ExpandWidth(true));
            EditorGUILayout.EndVertical();
        }

        private void RefreshObjects()
        {
            scanErrors.Clear();

            Dictionary<string, bool> previous = new Dictionary<string, bool>();

            for (int i = 0; i < objects.Count; i++)
            {
                if (objects[i].Meta != null)
                {
                    previous[objects[i].Meta.Id] = objects[i].Selected;
                }
            }

            objects.Clear();

            HashSet<string> seen = new HashSet<string>();
            string[] guids = AssetDatabase.FindAssets("t:ObjectToPrintMetaSO");

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                ObjectToPrintMetaSO meta =
                    AssetDatabase.LoadAssetAtPath<ObjectToPrintMetaSO>(path);

                if (meta == null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(meta.Id))
                {
                    scanErrors.Add($"{path} has no stable Id.");
                    continue;
                }

                if (!seen.Add(meta.Id))
                {
                    scanErrors.Add($"Duplicate ObjectToPrintMetaSO.Id '{meta.Id}'.");
                    continue;
                }

                AddObject(meta, previous);
            }

            for (int i = 0; i < manualObjects.Count; i++)
            {
                ObjectToPrintMetaSO meta = manualObjects[i];

                if (meta != null && seen.Add(meta.Id))
                {
                    AddObject(meta, previous);
                }
            }

            objects.Sort((a, b) => string.Compare(
                a.Meta != null ? a.Meta.Name : string.Empty,
                b.Meta != null ? b.Meta.Name : string.Empty,
                StringComparison.OrdinalIgnoreCase));

            Repaint();
        }

        private void AddObject(
            ObjectToPrintMetaSO meta,
            Dictionary<string, bool> previous)
        {
            bool selected = !previous.TryGetValue(
                meta.Id,
                out bool wasSelected) || wasSelected;

            objects.Add(new ObjectEntry
            {
                Meta = meta,
                Selected = selected
            });
        }

        private void AddManualObject(ObjectToPrintMetaSO meta)
        {
            for (int i = 0; i < manualObjects.Count; i++)
            {
                if (manualObjects[i] == meta)
                {
                    return;
                }
            }

            manualObjects.Add(meta);
            RefreshObjects();
        }

        private void RefreshPrinters()
        {
            List<PrintBakePrinterDto> loaded =
                PrintBakeCli.LoadPrinters(out List<string> errors);
            scanErrors.AddRange(errors);

            Dictionary<string, PrinterEntry> previous =
                new Dictionary<string, PrinterEntry>();

            for (int i = 0; i < printers.Count; i++)
            {
                if (printers[i].Config != null)
                {
                    previous[printers[i].Config.id] = printers[i];
                }
            }

            printers.Clear();

            for (int i = 0; i < loaded.Count; i++)
            {
                PrintBakePrinterDto config = loaded[i];
                previous.TryGetValue(config.id, out PrinterEntry old);

                PrinterEntry entry = new PrinterEntry
                {
                    Config = config,
                    Selected = old == null || old.Selected
                };

                HashSet<string> materialNames = new HashSet<string>();

                if (config.profiles != null)
                {
                    for (int p = 0; p < config.profiles.Length; p++)
                    {
                        if (!string.IsNullOrWhiteSpace(
                                config.profiles[p].material))
                        {
                            materialNames.Add(config.profiles[p].material);
                        }
                    }
                }

                List<string> sorted = new List<string>(materialNames);
                sorted.Sort(StringComparer.OrdinalIgnoreCase);

                for (int m = 0; m < sorted.Count; m++)
                {
                    bool selected = true;

                    if (old != null)
                    {
                        for (int o = 0; o < old.Materials.Count; o++)
                        {
                            if (string.Equals(
                                    old.Materials[o].Name,
                                    sorted[m],
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                selected = old.Materials[o].Selected;
                                break;
                            }
                        }
                    }

                    entry.Materials.Add(new MaterialEntry
                    {
                        Name = sorted[m],
                        Selected = selected
                    });
                }

                printers.Add(entry);
            }

            Repaint();
        }

        private void SetAllObjects(bool selected)
        {
            for (int i = 0; i < objects.Count; i++)
            {
                objects[i].Selected = selected;
            }
        }

        private int CountSelectedObjects()
        {
            int count = 0;

            for (int i = 0; i < objects.Count; i++)
            {
                if (objects[i].Selected && objects[i].Meta != null)
                {
                    count++;
                }
            }

            return count;
        }

        private List<ObjectToPrintMetaSO> SelectedObjects()
        {
            List<ObjectToPrintMetaSO> result =
                new List<ObjectToPrintMetaSO>();

            for (int i = 0; i < objects.Count; i++)
            {
                if (objects[i].Selected && objects[i].Meta != null)
                {
                    result.Add(objects[i].Meta);
                }
            }

            return result;
        }

        private List<string> SelectedPrinterIds()
        {
            List<string> result = new List<string>();

            for (int i = 0; i < printers.Count; i++)
            {
                if (printers[i].Selected && printers[i].Config != null)
                {
                    result.Add(printers[i].Config.id);
                }
            }

            return result;
        }

        private List<string> SelectedMaterials()
        {
            HashSet<string> result = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected)
                {
                    continue;
                }

                for (int m = 0; m < printer.Materials.Count; m++)
                {
                    if (printer.Materials[m].Selected)
                    {
                        result.Add(printer.Materials[m].Name);
                    }
                }
            }

            List<string> sorted = new List<string>(result);
            sorted.Sort(StringComparer.OrdinalIgnoreCase);
            return sorted;
        }

        private List<string> SelectedScales()
        {
            List<string> result = new List<string>();
            string[] parts = (scales ?? string.Empty).Split(
                new[] { ',', ';', ' ' },
                StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < parts.Length; i++)
            {
                if (float.TryParse(
                        parts[i],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out float value) &&
                    value > 0.0f)
                {
                    result.Add(value.ToString(
                        CultureInfo.InvariantCulture));
                }
            }

            return result;
        }

        private int EstimateJobCount()
        {
            int objectCount = CountSelectedObjects();
            List<string> scalesList = SelectedScales();
            int jobCount = 0;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected)
                {
                    continue;
                }

                int materials = 0;

                for (int m = 0; m < printer.Materials.Count; m++)
                {
                    if (printer.Materials[m].Selected)
                    {
                        materials++;
                    }
                }

                int cellsPerMaterial;

                if (bakeMode == "full")
                {
                    cellsPerMaterial = 54 * scalesList.Count;
                }
                else if (printer.Config.calibrationAnchors != null &&
                    printer.Config.calibrationAnchors.Length > 0)
                {
                    cellsPerMaterial =
                        printer.Config.calibrationAnchors.Length;
                }
                else
                {
                    cellsPerMaterial = 8 + Math.Max(0, scalesList.Count - 1);
                }

                jobCount += objectCount * materials * cellsPerMaterial;
            }

            return jobCount;
        }

        private void Prepare()
        {
            List<ObjectToPrintMetaSO> selectedObjects = SelectedObjects();
            List<string> printerIds = SelectedPrinterIds();
            List<string> materials = SelectedMaterials();
            List<string> scaleList = SelectedScales();

            if (selectedObjects.Count == 0)
            {
                statusText = "Select at least one object.";
                return;
            }

            if (printerIds.Count == 0)
            {
                statusText = "Select at least one printer.";
                return;
            }

            if (materials.Count == 0)
            {
                statusText = "Select at least one material.";
                return;
            }

            if (scaleList.Count < 2)
            {
                statusText = "Enter at least two positive scale points.";
                return;
            }

            workDirectory = Path.Combine(
                Path.GetTempPath(),
                "DiplomaPrintBake",
                DateTime.Now.ToString("yyyyMMdd_HHmmss"));

            try
            {
                Directory.CreateDirectory(workDirectory);

                PrintBakeManifest manifest = null;

                try
                {
                    manifest = PrintModelExporter.Export(
                        selectedObjects,
                        workDirectory,
                        (progress, message) =>
                        {
                            EditorUtility.DisplayProgressBar(
                                "Print Estimate Baker",
                                message,
                                progress);
                        });
                }
                finally
                {
                    EditorUtility.ClearProgressBar();
                }

                manifestPath = Path.Combine(
                    workDirectory,
                    "manifest.json");
                PrintModelExporter.WriteManifest(manifest, manifestPath);

                runScriptPath = PrintBakeCli.BuildRunScript(
                    workDirectory,
                    manifestPath,
                    printerIds,
                    materials,
                    scaleList,
                    jobs,
                    force,
                    bakeMode,
                    pythonPath,
                    prusaSlicerPath);

                command = PrintBakeCli.BuildCommand(runScriptPath);
                statusText =
                    $"Prepared {selectedObjects.Count} object(s), " +
                    $"{printerIds.Count} printer(s), {materials.Count} " +
                    $"material(s), {scaleList.Count} scale(s), " +
                    $"{bakeMode} mode.";
                AppendLog($"[Prepare] {statusText}");
                AppendLog(command);
            }
            catch (Exception exception)
            {
                statusText = "Prepare failed: " + exception.Message;
                AppendLog("[Prepare] " + exception);
            }

            Repaint();
        }

        private void RunInEditor()
        {
            if (running)
            {
                return;
            }

            if (string.IsNullOrEmpty(command) ||
                string.IsNullOrEmpty(runScriptPath))
            {
                Prepare();
            }

            if (string.IsNullOrEmpty(runScriptPath) ||
                !File.Exists(runScriptPath))
            {
                statusText = "Prepare the bake first.";
                return;
            }

            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = "/bin/bash",
                    Arguments = PrintBakeCli.Quote(runScriptPath),
                    WorkingDirectory = PrintBakeCli.ProjectRoot,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                process = new Process
                {
                    StartInfo = startInfo,
                    EnableRaisingEvents = true
                };

                process.OutputDataReceived += OnProcessOutput;
                process.ErrorDataReceived += OnProcessOutput;
                process.Exited += OnProcessExited;

                exitSeen = false;
                exitCode = -1;
                running = true;
                statusText = "Baking...";
                AppendLog("[Run] " + command);
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                EditorApplication.update -= UpdateProcess;
                EditorApplication.update += UpdateProcess;
            }
            catch (Exception exception)
            {
                running = false;
                statusText = "Could not start bake: " + exception.Message;
                AppendLog("[Run] " + exception);
            }

            Repaint();
        }

        private void OnProcessOutput(object sender, DataReceivedEventArgs args)
        {
            if (args.Data != null)
            {
                processOutput.Enqueue(args.Data);
            }
        }

        private void OnProcessExited(object sender, EventArgs args)
        {
            exitSeen = true;

            try
            {
                exitCode = process != null ? process.ExitCode : -1;
            }
            catch
            {
                exitCode = -1;
            }
        }

        private void UpdateProcess()
        {
            if (!running && processOutput.IsEmpty)
            {
                EditorApplication.update -= UpdateProcess;
                return;
            }

            while (processOutput.TryDequeue(out string line))
            {
                AppendLog(line);
            }

            if (!exitSeen)
            {
                if (running)
                {
                    Repaint();
                }

                return;
            }

            exitSeen = false;
            running = false;

            if (process != null)
            {
                process.OutputDataReceived -= OnProcessOutput;
                process.ErrorDataReceived -= OnProcessOutput;
                process.Exited -= OnProcessExited;
                process.Dispose();
                process = null;
            }

            EditorApplication.update -= UpdateProcess;
            AssetDatabase.Refresh();

            statusText = exitCode == 0
                ? "Bake complete. Profiles refreshed."
                : $"Bake failed (exit {exitCode}). Check the log.";
            AppendLog("[Run] " + statusText);
            Repaint();
        }

        private void OpenTerminal()
        {
            if (string.IsNullOrEmpty(command) ||
                string.IsNullOrEmpty(runScriptPath) ||
                !File.Exists(runScriptPath))
            {
                Prepare();
            }

            if (string.IsNullOrEmpty(runScriptPath))
            {
                return;
            }

            string[] terminals =
            {
                "/usr/bin/x-terminal-emulator",
                "/usr/bin/gnome-terminal",
                "/usr/bin/konsole",
                "/usr/bin/xterm"
            };

            for (int i = 0; i < terminals.Length; i++)
            {
                if (!File.Exists(terminals[i]))
                {
                    continue;
                }

                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = terminals[i],
                        Arguments = "-e bash " +
                            PrintBakeCli.Quote(runScriptPath),
                        WorkingDirectory = PrintBakeCli.ProjectRoot,
                        UseShellExecute = false
                    });
                    statusText = "Opened bake in terminal.";
                    return;
                }
                catch (Exception exception)
                {
                    AppendLog(
                        $"[Terminal] {terminals[i]} failed: " +
                        exception.Message);
                }
            }

            AppendLog(
                "[Terminal] No terminal emulator found; using the " +
                "in-editor runner.");
            RunInEditor();
        }

        private void CancelBake()
        {
            if (workDirectory != null)
            {
                try
                {
                    File.WriteAllText(
                        Path.Combine(workDirectory, "cancel"),
                        "cancel");
                }
                catch
                {
                    // Best effort; the process kill below is the fallback.
                }
            }

            try
            {
                process?.Kill();
            }
            catch (Exception exception)
            {
                AppendLog("[Cancel] " + exception.Message);
            }

            statusText = "Cancel requested.";
            Repaint();
        }

        private void AppendLog(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return;
            }

            log.AppendLine(line);

            if (log.Length > MaxLogCharacters)
            {
                log.Remove(0, log.Length - MaxLogCharacters);
            }
        }

        private void MarkDirty()
        {
            command = string.Empty;
            statusText = "Selection changed. Press Prepare.";
        }
    }
}
