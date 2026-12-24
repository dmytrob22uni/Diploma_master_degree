using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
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

        private enum DockerDaemonState
        {
            Unknown,
            NotInstalled,
            Running,
            Stopped,
            Error
        }

        private struct DockerProbeResult
        {
            public DockerDaemonState State;
            public string Detail;
        }

        private struct ToolProbeResult
        {
            public string Python;
            public string Slicer;
            public bool UsesDocker;
            public DockerProbeResult Docker;
        }

        private struct ValidationOutcome
        {
            public bool Finished;
            public int ExitCode;
            public string Output;
            public bool TimedOut;
        }

        private enum SlicerChoice
        {
            NativeConsole,
            Native,
            DockerWrapper,
            Custom
        }

        private sealed class PrinterEntry
        {
            public PrintBakePrinterDto Config;
            public bool Selected;
            public List<MaterialEntry> Materials = new List<MaterialEntry>();
            public PrintProfileSummary Profile = new PrintProfileSummary();
            public string ProfilePath = string.Empty;
            public DateTime ProfileWriteTimeUtc = DateTime.MinValue;
        }

        private const string PythonPrefKey = "PrintBake.Python";
        private const string SlicerPrefKey = "PrintBake.PrusaSlicer";
        private const string SlicerMigrationPrefKey =
            "PrintBake.PrusaSlicerNativeDefaultMigrated";
        private const int MaxLogCharacters = 60000;
        private const double CancelGraceSeconds = 3.0;

        private readonly List<ObjectEntry> objects = new List<ObjectEntry>();
        private readonly List<PrinterEntry> printers = new List<PrinterEntry>();
        private readonly List<string> scanErrors = new List<string>();
        private readonly ConcurrentQueue<string> processOutput =
            new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<Action> mainThreadActions =
            new ConcurrentQueue<Action>();
        private readonly StringBuilder log = new StringBuilder();

        private Vector2 pageScroll;
        private Vector2 objectScroll;
        private Vector2 printerScroll;
        private Vector2 commandScroll;
        private Vector2 logScroll;
        private GUIStyle wrappedLogStyle;
        private string pythonPath = "python3";
        private string prusaSlicerPath = "prusa-slicer";
        private SlicerChoice slicerChoice = SlicerChoice.Native;
        private string pythonProbeStatus = string.Empty;
        private string slicerProbeStatus = string.Empty;
        private DockerDaemonState dockerDaemonState = DockerDaemonState.Unknown;
        private string dockerDaemonDetail = string.Empty;
        private string scales = "0.25,0.5,1,2";
        private int jobs = 2;
        private bool force;
        private string bakeMode = "calibrated";
        private string calibrationBaseId = string.Empty;
        private string workDirectory;
        private string manifestPath;
        private string runScriptPath;
        private string command;
        private string statusText = "Select objects, printers and materials, then Prepare.";
        private Process process;
        private readonly object processExitLock = new object();
        private bool running;
        private bool cancelRequested;
        private double cancelForceKillTime;
        private bool exitSeen;
        private int exitCode;
        private bool toolProbeRunning;
        private bool validationRunning;
        private bool dockerProbeRunning;
        private string validationWorkDirectory = string.Empty;
        private string activeRunWorkDirectory = string.Empty;
        private double nextProfilePollTime;

        [MenuItem("Tools/Manufacturing/Print Estimate Baker")]
        private static void Open()
        {
            GetWindow<PrintEstimateBakerWindow>(
                "Print Estimate Baker");
        }

        private static string DockerWrapperPath => Path.Combine(
            PrintBakeCli.PipelineDirectory,
            "prusa-slicer-docker.sh");

        private void OnEnable()
        {
            minSize = new Vector2(760.0f, 760.0f);
            pythonPath = EditorPrefs.GetString(PythonPrefKey, "python3");

            if (!EditorPrefs.HasKey(PythonPrefKey))
            {
                EditorPrefs.SetString(PythonPrefKey, pythonPath);
            }

            string defaultSlicer = ResolveDefaultSlicer();
            prusaSlicerPath = EditorPrefs.GetString(
                SlicerPrefKey,
                defaultSlicer);

            // Older versions auto-saved the Docker wrapper even when a native
            // PrusaSlicer CLI was available. Migrate that stored default once.
            if (EditorPrefs.GetBool(SlicerMigrationPrefKey, false) == false)
            {
                if (SamePath(prusaSlicerPath, DockerWrapperPath) &&
                    HasNativeSlicer())
                {
                    prusaSlicerPath = defaultSlicer;
                    EditorPrefs.SetString(SlicerPrefKey, prusaSlicerPath);
                }

                EditorPrefs.SetBool(SlicerMigrationPrefKey, true);
            }

            if (!EditorPrefs.HasKey(SlicerPrefKey))
            {
                EditorPrefs.SetString(SlicerPrefKey, prusaSlicerPath);
            }

            slicerChoice = DetectSlicerChoice(prusaSlicerPath);

            if (IsDockerWrapperSelected())
            {
                ProbeDockerDaemon();
            }

            RefreshObjects();
            RefreshPrinters();
            EditorApplication.focusChanged += OnEditorFocusChanged;
            EditorApplication.update += PollExternalProfileChanges;
            EditorApplication.update -= PumpMainThread;
            EditorApplication.update += PumpMainThread;
        }

        private void OnDisable()
        {
            EditorApplication.update -= UpdateProcess;
            EditorApplication.update -= PollExternalProfileChanges;
            EditorApplication.update -= PumpMainThread;
            EditorApplication.focusChanged -= OnEditorFocusChanged;
        }

        private void PumpMainThread()
        {
            while (mainThreadActions.TryDequeue(out Action action))
            {
                try
                {
                    action?.Invoke();
                }
                catch (Exception exception)
                {
                    AppendLog("[UI] " + exception.Message);
                }
            }
        }

        private static string ResolveDefaultSlicer()
        {
            if (PrintBakeCli.TryResolveExecutable(
                    "prusa-slicer-console",
                    out _))
            {
                return "prusa-slicer-console";
            }

            if (PrintBakeCli.TryResolveExecutable("prusa-slicer", out _))
            {
                return "prusa-slicer";
            }

            return File.Exists(DockerWrapperPath)
                ? DockerWrapperPath
                : "prusa-slicer";
        }

        private static bool HasNativeSlicer()
        {
            return PrintBakeCli.TryResolveExecutable(
                    "prusa-slicer-console",
                    out _) ||
                PrintBakeCli.TryResolveExecutable("prusa-slicer", out _);
        }

        private bool IsDockerWrapperSelected()
        {
            return IsDockerWrapperPath(prusaSlicerPath);
        }

        private static bool IsDockerWrapperPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            if (SamePath(path, DockerWrapperPath))
            {
                return true;
            }

            return string.Equals(
                Path.GetFileName(path.Trim()),
                Path.GetFileName(DockerWrapperPath),
                StringComparison.Ordinal);
        }

        private static SlicerChoice DetectSlicerChoice(string path)
        {
            if (IsDockerWrapperPath(path))
            {
                return SlicerChoice.DockerWrapper;
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                return SlicerChoice.Custom;
            }

            string value = path.Trim();

            if (IsNativeSlicerCommand(value, "prusa-slicer-console"))
            {
                return SlicerChoice.NativeConsole;
            }

            if (IsNativeSlicerCommand(value, "prusa-slicer"))
            {
                return SlicerChoice.Native;
            }

            return SlicerChoice.Custom;
        }

        private static bool IsNativeSlicerCommand(
            string value,
            string command)
        {
            if (string.Equals(value, command, StringComparison.Ordinal))
            {
                return true;
            }

            return PrintBakeCli.TryResolveExecutable(
                    command,
                    out string resolved) &&
                SamePath(value, resolved);
        }

        private static bool SamePath(string left, string right)
        {
            if (string.IsNullOrWhiteSpace(left) ||
                string.IsNullOrWhiteSpace(right))
            {
                return false;
            }

            try
            {
                return string.Equals(
                    Path.GetFullPath(left.Trim()),
                    Path.GetFullPath(right.Trim()),
                    StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return string.Equals(
                    left.Trim(),
                    right.Trim(),
                    StringComparison.Ordinal);
            }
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

            // Selection changes invalidate the prepared work directory; do
            // not let them replace the active run's prepared state and log
            // status while a bake is in progress.
            using (new EditorGUI.DisabledScope(running))
            {
                DrawObjects();
                DrawPrinters();
                DrawOptions();
            }

            DrawActions();
            DrawCommand();
            DrawLog();

            EditorGUILayout.EndScrollView();
        }

        private void DrawPrerequisites()
        {
            EditorGUILayout.BeginVertical("box");

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(
                    "Prerequisites",
                    EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();

                using (new EditorGUI.DisabledScope(toolProbeRunning))
                {
                    if (GUILayout.Button(
                            toolProbeRunning ? "Checking..." : "Check tools",
                            GUILayout.Width(90.0f)))
                    {
                        ProbeTools();
                    }
                }
            }

            EditorGUILayout.LabelField("Tools", EditorStyles.miniBoldLabel);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUI.DisabledScope(running))
                {
                    pythonPath = EditorGUILayout.TextField(
                        "Python",
                        pythonPath);
                }

                if (!string.Equals(
                        pythonPath,
                        EditorPrefs.GetString(PythonPrefKey, "python3"),
                        StringComparison.Ordinal))
                {
                    pythonProbeStatus = string.Empty;
                    EditorPrefs.SetString(PythonPrefKey, pythonPath);
                    MarkDirty("Tool paths changed. Press Prepare.");
                }

                DrawToolStatus(pythonPath, pythonProbeStatus);
                EditorGUILayout.Space(2.0f);

                using (new EditorGUI.DisabledScope(running))
                {
                    DrawSlicerSelector();
                }

                if (!string.Equals(
                        prusaSlicerPath,
                        EditorPrefs.GetString(SlicerPrefKey, "prusa-slicer"),
                        StringComparison.Ordinal))
                {
                    slicerProbeStatus = string.Empty;
                    dockerDaemonState = DockerDaemonState.Unknown;
                    dockerDaemonDetail = string.Empty;
                    EditorPrefs.SetString(SlicerPrefKey, prusaSlicerPath);
                    MarkDirty("Tool paths changed. Press Prepare.");

                    if (IsDockerWrapperSelected())
                    {
                        ProbeDockerDaemon();
                    }
                }

                DrawToolStatus(prusaSlicerPath, slicerProbeStatus);

                if (IsDockerWrapperSelected())
                {
                    DrawDockerDaemonStatus();
                }
            }

            EditorGUILayout.Space(4.0f);
            EditorGUILayout.LabelField(
                "Pipeline files",
                EditorStyles.miniBoldLabel);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string bakePy = Path.Combine(
                    PrintBakeCli.PipelineDirectory,
                    "bake.py");

                DrawPathStatus("bake.py", File.Exists(bakePy), bakePy);
                DrawPathStatus(
                    "printer configs",
                    Directory.Exists(PrintBakeCli.PrintersDirectory),
                    PrintBakeCli.PrintersDirectory);
            }

            if (scanErrors.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    string.Join("\n", scanErrors),
                    MessageType.Warning);
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawSlicerSelector()
        {
            string[] options =
            {
                SlicerChoiceLabel(SlicerChoice.NativeConsole),
                SlicerChoiceLabel(SlicerChoice.Native),
                SlicerChoiceLabel(SlicerChoice.DockerWrapper),
                SlicerChoiceLabel(SlicerChoice.Custom)
            };

            SlicerChoice newChoice = (SlicerChoice)EditorGUILayout.Popup(
                "PrusaSlicer",
                (int)slicerChoice,
                options);

            if (newChoice != slicerChoice)
            {
                slicerChoice = newChoice;

                switch (slicerChoice)
                {
                    case SlicerChoice.NativeConsole:
                        prusaSlicerPath = "prusa-slicer-console";
                        break;
                    case SlicerChoice.Native:
                        prusaSlicerPath = "prusa-slicer";
                        break;
                    case SlicerChoice.DockerWrapper:
                        prusaSlicerPath = DockerWrapperPath;
                        break;
                }
            }

            if (slicerChoice == SlicerChoice.Custom)
            {
                prusaSlicerPath = EditorGUILayout.TextField(
                    "Custom path",
                    prusaSlicerPath);
            }
        }

        private static string SlicerChoiceLabel(SlicerChoice choice)
        {
            switch (choice)
            {
                case SlicerChoice.NativeConsole:
                    return PrintBakeCli.TryResolveExecutable(
                            "prusa-slicer-console",
                            out _)
                        ? "Native: prusa-slicer-console"
                        : "Native: prusa-slicer-console (not found)";
                case SlicerChoice.Native:
                    return PrintBakeCli.TryResolveExecutable(
                            "prusa-slicer",
                            out _)
                        ? "Native: prusa-slicer"
                        : "Native: prusa-slicer (not found)";
                case SlicerChoice.DockerWrapper:
                    return File.Exists(DockerWrapperPath)
                        ? "Docker wrapper (requires Docker daemon)"
                        : "Docker wrapper (missing script)";
                default:
                    return "Custom path...";
            }
        }

        private static void DrawPathStatus(
            string label,
            bool exists,
            string path)
        {
            EditorGUILayout.LabelField(
                (exists ? "✓ " : "✗ ") + label + ": " + path,
                EditorStyles.wordWrappedMiniLabel);
        }

        private static void DrawToolStatus(
            string command,
            string probeStatus)
        {
            string status;

            if (!string.IsNullOrEmpty(probeStatus))
            {
                status = probeStatus;
            }
            else if (string.IsNullOrWhiteSpace(command))
            {
                status = "✗ no executable configured";
            }
            else if (PrintBakeCli.TryResolveExecutable(
                    command,
                    out string resolved))
            {
                status = "✓ " + resolved;
            }
            else
            {
                status = "✗ not found: " + command;
            }

            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField(
                status,
                EditorStyles.wordWrappedMiniLabel);
            EditorGUI.indentLevel--;
        }

        private void DrawDockerDaemonStatus()
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField(
                "Docker daemon: " + DockerStatusSummary(),
                EditorStyles.miniLabel);
            EditorGUILayout.LabelField(
                DockerDaemonHint(dockerDaemonState),
                EditorStyles.wordWrappedMiniLabel);
            EditorGUI.indentLevel--;
        }

        private string DockerStatusSummary()
        {
            switch (dockerDaemonState)
            {
                case DockerDaemonState.Running:
                    return string.IsNullOrEmpty(dockerDaemonDetail)
                        ? "✓ running"
                        : $"✓ running ({dockerDaemonDetail})";
                case DockerDaemonState.Stopped:
                    return "✗ stopped";
                case DockerDaemonState.NotInstalled:
                    return "— Docker CLI not found (optional)";
                case DockerDaemonState.Error:
                    return string.IsNullOrEmpty(dockerDaemonDetail)
                        ? "⚠ Docker error"
                        : "⚠ Docker error: " + dockerDaemonDetail;
                default:
                    return string.IsNullOrEmpty(dockerDaemonDetail)
                        ? "⚠ status unknown"
                        : "⚠ " + dockerDaemonDetail;
            }
        }

        private static string DockerDaemonHint(DockerDaemonState state)
        {
            switch (state)
            {
                case DockerDaemonState.Running:
                    return "Stop with: sudo systemctl stop docker";
                case DockerDaemonState.Stopped:
                    return "Start with: sudo systemctl start docker " +
                        "(only needed for prusa-slicer-docker.sh).";
                case DockerDaemonState.NotInstalled:
                    return "Optional; install Docker only if you use the " +
                        "Docker wrapper.";
                case DockerDaemonState.Error:
                    return "Check Docker permissions and context with: " +
                        "docker info (or disable the Docker wrapper).";
                default:
                    return "Press Check tools or run: docker info " +
                        "(start: sudo systemctl start docker)";
            }
        }

        private void ProbeDockerDaemon()
        {
            if (dockerProbeRunning)
            {
                return;
            }

            dockerProbeRunning = true;
            dockerDaemonState = DockerDaemonState.Unknown;
            dockerDaemonDetail = "checking...";
            Repaint();

            Task.Run(() => ProbeDockerDaemonResult()).ContinueWith(task =>
            {
                mainThreadActions.Enqueue(() =>
                {
                    dockerProbeRunning = false;

                    if (task.IsFaulted || task.IsCanceled)
                    {
                        dockerDaemonState = DockerDaemonState.Error;
                        dockerDaemonDetail = task.Exception != null
                            ? FirstLine(task.Exception.GetBaseException().Message)
                            : "probe cancelled";
                    }
                    else if (IsDockerWrapperSelected())
                    {
                        dockerDaemonState = task.Result.State;
                        dockerDaemonDetail = task.Result.Detail;
                    }

                    Repaint();
                });
            });
        }

        private static DockerProbeResult ProbeDockerDaemonResult()
        {
            if (!PrintBakeCli.TryResolveExecutable(
                    "docker",
                    out string docker))
            {
                return new DockerProbeResult
                {
                    State = DockerDaemonState.NotInstalled,
                    Detail = string.Empty
                };
            }

            bool finished = RunProcessCapture(
                docker,
                "info --format \"{{.ServerVersion}}\"",
                5000,
                out int exitCode,
                out string output,
                out bool timedOut);

            if (timedOut)
            {
                return new DockerProbeResult
                {
                    State = DockerDaemonState.Unknown,
                    Detail = "check timed out"
                };
            }

            if (!finished)
            {
                return new DockerProbeResult
                {
                    State = DockerDaemonState.Unknown,
                    Detail = FirstLine(output)
                };
            }

            if (exitCode == 0)
            {
                return new DockerProbeResult
                {
                    State = DockerDaemonState.Running,
                    Detail = FirstLine(output)
                };
            }

            string lower = (output ?? string.Empty).ToLowerInvariant();
            bool daemonDown =
                lower.Contains("cannot connect to the docker daemon") ||
                lower.Contains("is the docker daemon running") ||
                lower.Contains("connection refused") ||
                lower.Contains("error during connect");

            return new DockerProbeResult
            {
                State = daemonDown
                    ? DockerDaemonState.Stopped
                    : DockerDaemonState.Error,
                Detail = FirstLine(output)
            };
        }

        private void ProbeTools()
        {
            if (toolProbeRunning)
            {
                return;
            }

            toolProbeRunning = true;
            string pythonCommand = pythonPath;
            string slicerCommand = prusaSlicerPath;
            bool usesDockerWrapper = IsDockerWrapperSelected();
            pythonProbeStatus = "… checking";
            slicerProbeStatus = "… checking";

            if (usesDockerWrapper)
            {
                dockerDaemonState = DockerDaemonState.Unknown;
                dockerDaemonDetail = "checking...";
            }

            Repaint();

            Task.Run(() =>
            {
                ToolProbeResult result = new ToolProbeResult
                {
                    Python = ProbeTool(
                        "Python",
                        pythonCommand,
                        "--version",
                        5000),
                    Slicer = ProbeTool(
                        "PrusaSlicer",
                        slicerCommand,
                        "--help",
                        15000),
                    UsesDocker = usesDockerWrapper
                };

                if (usesDockerWrapper)
                {
                    result.Docker = ProbeDockerDaemonResult();
                }

                return result;
            }).ContinueWith(task =>
            {
                mainThreadActions.Enqueue(() =>
                {
                    toolProbeRunning = false;

                    if (task.IsFaulted || task.IsCanceled)
                    {
                        string message = task.Exception != null
                            ? FirstLine(task.Exception.GetBaseException().Message)
                            : "probe cancelled";
                        AppendLog("[Tools] Probe failed: " + message);
                        Repaint();
                        return;
                    }

                    if (!string.Equals(
                            pythonCommand,
                            pythonPath,
                            StringComparison.Ordinal) ||
                        !string.Equals(
                            slicerCommand,
                            prusaSlicerPath,
                            StringComparison.Ordinal))
                    {
                        AppendLog(
                            "[Tools] Tool paths changed while probing; " +
                            "result discarded.");
                        Repaint();
                        return;
                    }

                    ToolProbeResult result = task.Result;
                    pythonProbeStatus = result.Python;
                    slicerProbeStatus = result.Slicer;
                    string summary = "[Tools] " + pythonProbeStatus + " | " +
                        slicerProbeStatus;

                    if (result.UsesDocker && IsDockerWrapperSelected())
                    {
                        dockerDaemonState = result.Docker.State;
                        dockerDaemonDetail = result.Docker.Detail;
                        summary += " | Docker: " + DockerStatusSummary();
                    }

                    AppendLog(summary);
                    Repaint();
                });
            });
        }

        private static string ProbeTool(
            string label,
            string command,
            string arguments,
            int timeoutMilliseconds)
        {
            if (!PrintBakeCli.TryResolveExecutable(
                    command,
                    out string resolved))
            {
                return $"✗ {label} not found: {command}";
            }

            bool finished = RunProcessCapture(
                resolved,
                arguments,
                timeoutMilliseconds,
                out int exitCode,
                out string output,
                out bool timedOut);

            if (timedOut)
            {
                return $"⚠ {label} check timed out after " +
                    $"{timeoutMilliseconds / 1000}s.";
            }

            if (!finished || exitCode != 0)
            {
                string detail = FirstLine(output);
                return $"✗ {label} failed (exit {exitCode})" +
                    (string.IsNullOrEmpty(detail) ? "." : ": " + detail);
            }

            string line = FirstLine(output);
            return string.IsNullOrEmpty(line)
                ? $"✓ {label} available."
                : $"✓ {line}";
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            string[] lines = text.Split(
                new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();

                if (line.Length > 0)
                {
                    return line;
                }
            }

            return string.Empty;
        }

        private static void CollectChildProcessIds(
            int parentId,
            List<int> result)
        {
            CollectChildProcessIds(
                parentId,
                result,
                new HashSet<int>(result));
        }

        private static void CollectChildProcessIds(
            int parentId,
            List<int> result,
            HashSet<int> seen)
        {
            string taskRoot = "/proc/" +
                parentId.ToString(CultureInfo.InvariantCulture) +
                "/task";
            string[] taskDirectories;

            try
            {
                taskDirectories = Directory.Exists(taskRoot)
                    ? Directory.GetDirectories(taskRoot)
                    : new[] { taskRoot };
            }
            catch (Exception)
            {
                taskDirectories = new[] { taskRoot };
            }

            // A Python worker thread can fork PrusaSlicer; children are listed
            // under the forking thread's /proc/<pid>/task/<tid>/children.
            for (int t = 0; t < taskDirectories.Length; t++)
            {
                string path = Path.Combine(
                    taskDirectories[t],
                    "children");
                string text;

                try
                {
                    if (!File.Exists(path))
                    {
                        continue;
                    }

                    text = File.ReadAllText(path);
                }
                catch (Exception)
                {
                    continue;
                }

                string[] parts = text.Split(
                    new[] { ' ', '\n', '\r', '\t' },
                    StringSplitOptions.RemoveEmptyEntries);

                for (int i = 0; i < parts.Length; i++)
                {
                    if (!int.TryParse(
                            parts[i],
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int childId) ||
                        childId <= 0 ||
                        !seen.Add(childId))
                    {
                        continue;
                    }

                    result.Add(childId);
                    CollectChildProcessIds(childId, result, seen);
                }
            }
        }

        private static void KillProcessTree(Process root)
        {
            if (root == null)
            {
                return;
            }

            List<int> descendants = new List<int>();
            CollectChildProcessIds(root.Id, descendants);

            for (int i = descendants.Count - 1; i >= 0; i--)
            {
                try
                {
                    using (Process child =
                        Process.GetProcessById(descendants[i]))
                    {
                        child.Kill();
                    }
                }
                catch (Exception)
                {
                    // Child may already have exited.
                }
            }

            try
            {
                root.Kill();
            }
            catch (Exception)
            {
                // Best effort cleanup.
            }
        }

        private static bool RunProcessCapture(
            string fileName,
            string arguments,
            int timeoutMilliseconds,
            out int exitCode,
            out string output,
            out bool timedOut)
        {
            exitCode = -1;
            output = string.Empty;
            timedOut = false;

            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process child = new Process { StartInfo = startInfo })
                {
                    child.Start();
                    Task<string> stdoutTask =
                        child.StandardOutput.ReadToEndAsync();
                    Task<string> stderrTask =
                        child.StandardError.ReadToEndAsync();

                    if (!child.WaitForExit(timeoutMilliseconds))
                    {
                        timedOut = true;
                        KillProcessTree(child);
                        try
                        {
                            child.WaitForExit(2000);
                        }
                        catch (Exception)
                        {
                            // Best effort drain.
                        }
                    }
                    else
                    {
                        exitCode = child.ExitCode;
                    }

                    string stdout = string.Empty;
                    string stderr = string.Empty;

                    try
                    {
                        bool drained = Task.WaitAll(
                            new Task[] { stdoutTask, stderrTask },
                            2000);

                        if (drained)
                        {
                            if (stdoutTask.Status ==
                                TaskStatus.RanToCompletion)
                            {
                                stdout = stdoutTask.Result;
                            }

                            if (stderrTask.Status ==
                                TaskStatus.RanToCompletion)
                            {
                                stderr = stderrTask.Result;
                            }
                        }
                        else
                        {
                            try
                            {
                                child.StandardOutput.Close();
                                child.StandardError.Close();
                            }
                            catch (Exception)
                            {
                                // Ignore closed pipe errors.
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Output is diagnostic only.
                    }

                    output = ((stdout ?? string.Empty) + "\n" +
                        (stderr ?? string.Empty)).Trim();
                }
            }
            catch (Exception exception)
            {
                output = exception.Message;
                return false;
            }

            return !timedOut;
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

                string coverage = ObjectCoverageLabel(entry.Meta.Id);
                EditorGUILayout.LabelField(
                    string.IsNullOrEmpty(coverage)
                        ? entry.Meta.Id
                        : entry.Meta.Id + "  ·  " + coverage,
                    EditorStyles.miniLabel);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawPrinters()
        {
            EditorGUILayout.BeginVertical("box");

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(
                    "Printers and materials",
                    EditorStyles.boldLabel);

                if (GUILayout.Button(
                        "Reload",
                        GUILayout.Width(70.0f)))
                {
                    RefreshObjects();
                    RefreshPrinters();
                    MarkDirty();
                    statusText = "Printer configs reloaded.";
                    Repaint();
                }

                if (GUILayout.Button(
                        "Refresh Profiles",
                        GUILayout.Width(120.0f)))
                {
                    RefreshProfiles();
                }
            }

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

                string profileSummary = DescribePrinterProfile(printer);

                if (string.IsNullOrEmpty(profileSummary))
                {
                    EditorGUILayout.LabelField(
                        "No existing profile.",
                        EditorStyles.miniLabel);
                }
                else
                {
                    EditorGUILayout.LabelField(
                        profileSummary,
                        EditorStyles.miniLabel);
                }

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private static string DescribePrinterProfile(PrinterEntry printer)
        {
            PrintProfileSummary profile = printer?.Profile;

            if (profile == null)
            {
                return string.Empty;
            }

            if (!string.IsNullOrEmpty(profile.Error))
            {
                return "Profile error: " + profile.Error;
            }

            if (!profile.Exists)
            {
                return string.Empty;
            }

            int full = 0;
            int calibrated = 0;

            foreach (KeyValuePair<string, string> pair in profile.ObjectSources)
            {
                if (string.Equals(
                        pair.Value,
                        "full",
                        StringComparison.OrdinalIgnoreCase))
                {
                    full++;
                }
                else if (string.Equals(
                        pair.Value,
                        "calibrated",
                        StringComparison.OrdinalIgnoreCase))
                {
                    calibrated++;
                }
            }

            return $"Profile: {full} full, {calibrated} calibrated, " +
                $"{profile.ScalePoints.Length} scale(s).";
        }

        private string ObjectCoverageLabel(string objectId)
        {
            if (!HasSelectedPrinter())
            {
                return string.Empty;
            }

            int full = 0;
            int calibrated = 0;
            int missing = 0;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected || printer.Config == null)
                {
                    continue;
                }

                string source = printer.Profile != null
                    ? printer.Profile.SourceOf(objectId)
                    : string.Empty;

                if (string.Equals(
                        source,
                        "full",
                        StringComparison.Ordinal))
                {
                    full++;
                }
                else if (string.Equals(
                        source,
                        "calibrated",
                        StringComparison.Ordinal))
                {
                    calibrated++;
                }
                else
                {
                    missing++;
                }
            }

            int total = full + calibrated + missing;

            if (total == 0)
            {
                return string.Empty;
            }

            if (full == total)
            {
                return "full matrix";
            }

            if (calibrated == total)
            {
                return "calibrated";
            }

            if (missing == total)
            {
                return "not baked";
            }

            List<string> parts = new List<string>();

            if (full > 0)
            {
                parts.Add($"full ×{full}");
            }

            if (calibrated > 0)
            {
                parts.Add($"calibrated ×{calibrated}");
            }

            if (missing > 0)
            {
                parts.Add($"missing ×{missing}");
            }

            return string.Join(", ", parts);
        }

        private void DrawOptions()
        {
            EditorGUILayout.BeginVertical("box");

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(
                    "Bake options",
                    EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                GUILayout.Label(
                    $"Estimated jobs: {EstimateJobCount():N0}",
                    EditorStyles.miniBoldLabel,
                    GUILayout.ExpandWidth(false));
            }

            EditorGUILayout.LabelField("Recipe", EditorStyles.miniBoldLabel);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string[] modes =
                {
                    "Full matrix (measure every cell)",
                    "Calibrated (base reference + anchors)"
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
                    DrawCalibrationBase();

                    EditorGUILayout.HelpBox(
                        "Requires the calibration base to have a full matrix " +
                        "in the existing profile. Measures one-factor anchors " +
                        "and the base setting at each scale, then derives the " +
                        "rest from that base.",
                        MessageType.None);
                }
            }

            EditorGUILayout.Space(4.0f);
            EditorGUILayout.LabelField(
                "Matrix & execution",
                EditorStyles.miniBoldLabel);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUIContent scalesLabel = new GUIContent(
                    "Scale points",
                    "Comma-separated, positive, must include 1.0.");

                if (TryGetLockedScales(
                        out string lockedScales,
                        out string lockedScalesWarning))
                {
                    using (new EditorGUI.DisabledScope(true))
                    {
                        EditorGUILayout.TextField(
                            new GUIContent(
                                "Scale points",
                                "Locked to the existing printer profile."),
                            lockedScales);
                    }

                    if (!string.IsNullOrEmpty(lockedScalesWarning))
                    {
                        EditorGUILayout.HelpBox(
                            lockedScalesWarning,
                            MessageType.Warning);
                    }
                    else
                    {
                        EditorGUILayout.LabelField(
                            "Locked to the existing printer profile. " +
                            "Re-bake into a new profile to change them.",
                            EditorStyles.wordWrappedMiniLabel);
                    }
                }
                else
                {
                    string newScales = EditorGUILayout.TextField(
                        scalesLabel,
                        scales);

                    if (newScales != scales)
                    {
                        scales = newScales;
                        MarkDirty();
                    }
                }

                EditorGUILayout.Space(2.0f);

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
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawCalibrationBase()
        {
            List<string> candidates = AvailableCalibrationBaseIds();

            if (!string.IsNullOrEmpty(calibrationBaseId) &&
                !candidates.Contains(calibrationBaseId))
            {
                calibrationBaseId = string.Empty;
                MarkDirty();
                statusText =
                    "Calibration base is no longer fully baked for the " +
                    "selected printers; using the printer config default.";
            }

            string[] options = new string[candidates.Count + 1];
            options[0] = DescribeDefaultCalibrationBase();

            int selectedIndex = 0;

            for (int i = 0; i < candidates.Count; i++)
            {
                options[i + 1] = ObjectLabel(candidates[i]);

                if (string.Equals(
                        candidates[i],
                        calibrationBaseId,
                        StringComparison.Ordinal))
                {
                    selectedIndex = i + 1;
                }
            }

            using (new EditorGUI.DisabledScope(candidates.Count == 0))
            {
                int newIndex = EditorGUILayout.Popup(
                    new GUIContent(
                        "Calibration base",
                        "Object whose full matrix is used as the response " +
                        "surface for calibrated derivation."),
                    selectedIndex,
                    options);

                if (newIndex != selectedIndex)
                {
                    calibrationBaseId = newIndex == 0
                        ? string.Empty
                        : candidates[newIndex - 1];
                    MarkDirty();
                }
            }

            if (!HasSelectedPrinter())
            {
                EditorGUILayout.HelpBox(
                    "Select a printer to choose a fully baked calibration " +
                    "base.",
                    MessageType.None);
            }
            else if (!ValidateCalibrationBase(
                    calibrationBaseId,
                    out string error))
            {
                EditorGUILayout.HelpBox(error, MessageType.Warning);
            }
        }

        private bool HasSelectedPrinter()
        {
            for (int i = 0; i < printers.Count; i++)
            {
                if (printers[i].Selected && printers[i].Config != null)
                {
                    return true;
                }
            }

            return false;
        }

        private List<string> AvailableCalibrationBaseIds()
        {
            List<string> result = new List<string>();
            bool first = true;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected || printer.Config == null)
                {
                    continue;
                }

                if (first)
                {
                    result.AddRange(printer.Profile.FullBakedObjectIds);
                    first = false;
                    continue;
                }

                result.RemoveAll(
                    id => !printer.Profile.FullBakedObjectIds.Contains(id));
            }

            result.Sort((a, b) => string.Compare(
                ObjectLabel(a),
                ObjectLabel(b),
                StringComparison.OrdinalIgnoreCase));
            return result;
        }

        private string DescribeDefaultCalibrationBase()
        {
            string commonId = null;
            bool anyPrinter = false;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected || printer.Config == null)
                {
                    continue;
                }

                string referenceId = printer.Config.referenceObjectId ??
                    string.Empty;

                if (!anyPrinter)
                {
                    commonId = referenceId;
                    anyPrinter = true;
                }
                else if (!string.Equals(
                        commonId,
                        referenceId,
                        StringComparison.Ordinal))
                {
                    commonId = null;
                }
            }

            if (!anyPrinter)
            {
                return "Printer config default";
            }

            if (commonId == null)
            {
                return "Printer config default (per printer)";
            }

            return "Printer config default (" +
                ObjectLabel(commonId) + ")";
        }

        private string ObjectLabel(string objectId)
        {
            for (int i = 0; i < objects.Count; i++)
            {
                ObjectToPrintMetaSO meta = objects[i].Meta;

                if (meta == null ||
                    !string.Equals(
                        meta.Id,
                        objectId,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                string name = string.IsNullOrWhiteSpace(meta.Name)
                    ? meta.name
                    : meta.Name;

                return string.IsNullOrWhiteSpace(name)
                    ? objectId
                    : $"{name} ({objectId})";
            }

            return string.IsNullOrEmpty(objectId)
                ? "(not configured)"
                : objectId;
        }

        private void RefreshProfileSummaries()
        {
            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (printer.Config == null)
                {
                    continue;
                }

                printer.Profile =
                    PrintBakeCli.LoadProfileSummary(printer.Config);
                printer.ProfilePath = ResolveProfilePath(printer.Config);
                printer.ProfileWriteTimeUtc =
                    !string.IsNullOrEmpty(printer.ProfilePath) &&
                    File.Exists(printer.ProfilePath)
                        ? File.GetLastWriteTimeUtc(printer.ProfilePath)
                        : DateTime.MinValue;
            }
        }

        private static string ResolveProfilePath(PrintBakePrinterDto config)
        {
            if (config == null || string.IsNullOrWhiteSpace(config.output))
            {
                return string.Empty;
            }

            return Path.IsPathRooted(config.output)
                ? config.output
                : Path.Combine(PrintBakeCli.ProjectRoot, config.output);
        }

        private void OnEditorFocusChanged(bool focused)
        {
            if (focused)
            {
                RefreshProfilesIfChanged();
            }
        }

        private void PollExternalProfileChanges()
        {
            if (running)
            {
                return;
            }

            double now = EditorApplication.timeSinceStartup;

            if (now < nextProfilePollTime)
            {
                return;
            }

            nextProfilePollTime = now + 1.0;
            RefreshProfilesIfChanged();
        }

        private void RefreshProfilesIfChanged()
        {
            if (running || validationRunning)
            {
                return;
            }

            bool changed = false;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (printer.Config == null)
                {
                    continue;
                }

                string path = string.IsNullOrEmpty(printer.ProfilePath)
                    ? ResolveProfilePath(printer.Config)
                    : printer.ProfilePath;
                DateTime writeTime =
                    !string.IsNullOrEmpty(path) && File.Exists(path)
                        ? File.GetLastWriteTimeUtc(path)
                        : DateTime.MinValue;

                if (writeTime != printer.ProfileWriteTimeUtc)
                {
                    changed = true;
                    break;
                }
            }

            if (!changed)
            {
                return;
            }

            AssetDatabase.Refresh();
            RefreshProfileSummaries();
            MarkDirty("Printer profiles changed. Press Prepare.");
            AppendLog(
                "[Profiles] External profile change detected; refreshed.");
            Repaint();
        }

        private void RefreshProfiles()
        {
            AssetDatabase.Refresh();
            RefreshProfileSummaries();
            MarkDirty();
            statusText =
                "Profiles refreshed. Press Prepare if you want to bake again.";
            AppendLog("[Profiles] Refreshed existing printer profiles.");
            Repaint();
        }

        private bool ValidateCalibrationBase(
            string overrideId,
            out string error)
        {
            error = null;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected || printer.Config == null)
                {
                    continue;
                }

                if (printer.Profile != null &&
                    !string.IsNullOrEmpty(printer.Profile.Error))
                {
                    error = printer.Profile.Error;
                    return false;
                }

                string referenceId = string.IsNullOrWhiteSpace(overrideId)
                    ? printer.Config.referenceObjectId
                    : overrideId;

                if (string.IsNullOrWhiteSpace(referenceId))
                {
                    error =
                        $"{printer.Config.id}: calibration mode needs a " +
                        "reference object id.";
                    return false;
                }

                if (!printer.Profile.FullBakedObjectIds.Contains(referenceId))
                {
                    error =
                        $"{printer.Config.id}: calibration base " +
                        $"'{referenceId}' does not have a full matrix in " +
                        "the existing profile. Bake it in Full matrix mode " +
                        "first.";
                    return false;
                }
            }

            return true;
        }

        private void DrawActions()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Run bake", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                statusText,
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(2.0f);

            bool busy = running || validationRunning;

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(busy))
                {
                    if (GUILayout.Button(
                            "Prepare",
                            GUILayout.Height(30.0f)))
                    {
                        Prepare();
                    }

                    if (GUILayout.Button(
                            validationRunning ? "Validating..." : "Validate",
                            GUILayout.Height(30.0f)))
                    {
                        Validate();
                    }

                    if (GUILayout.Button(
                            running ? "Running..." : "Run in Editor",
                            GUILayout.Height(30.0f)))
                    {
                        RunInEditor();
                    }
                }

                using (new EditorGUI.DisabledScope(!running))
                {
                    if (GUILayout.Button(
                            "Cancel",
                            GUILayout.Height(30.0f)))
                    {
                        CancelBake();
                    }
                }
            }

            EditorGUILayout.Space(2.0f);
            using (new EditorGUI.DisabledScope(
                busy ||
                string.IsNullOrEmpty(command) ||
                string.IsNullOrEmpty(runScriptPath)))
            {
                if (GUILayout.Button(
                        "Open Terminal",
                        GUILayout.Height(24.0f)))
                {
                    OpenTerminal();
                }
            }

            EditorGUILayout.EndVertical();
        }

        private void Validate()
        {
            if (running || validationRunning)
            {
                return;
            }

            if (!HasPreparedState())
            {
                Prepare();
            }

            if (!HasPreparedState())
            {
                return;
            }

            if (!TryGetPrinterMaterialSelections(
                    out Dictionary<string, IReadOnlyList<string>>
                        printerMaterials,
                    out string materialError))
            {
                statusText = materialError;
                AppendLog("[Validate] " + materialError);
                Repaint();
                return;
            }

            if (!TryGetPrinterScaleSelections(
                    out Dictionary<string, IReadOnlyList<string>>
                        printerScales,
                    out string scaleError))
            {
                statusText = scaleError;
                AppendLog("[Validate] " + scaleError);
                Repaint();
                return;
            }

            List<string> printerIds = SelectedPrinterIds();
            List<string> materials = SelectedMaterials();
            List<string> scaleList = SelectedScales();
            string referenceObjectId = bakeMode == "calibrated"
                ? calibrationBaseId ?? string.Empty
                : string.Empty;
            string checkScript;

            try
            {
                checkScript = PrintBakeCli.BuildCheckScript(
                    workDirectory,
                    manifestPath,
                    printerIds,
                    materials,
                    scaleList,
                    bakeMode,
                    referenceObjectId,
                    pythonPath,
                    prusaSlicerPath,
                    printerMaterials: printerMaterials,
                    printerScales: printerScales);
            }
            catch (Exception exception)
            {
                statusText = "Validation could not prepare: " +
                    exception.Message;
                AppendLog("[Validate] " + exception);
                Repaint();
                return;
            }

            validationRunning = true;
            validationWorkDirectory = workDirectory;
            statusText = "Validating...";
            AppendLog("[Validate] Running bake plan check...");
            Repaint();

            Task.Run(() =>
            {
                ValidationOutcome captured = new ValidationOutcome();
                captured.Finished = RunProcessCapture(
                    "/bin/bash",
                    PrintBakeCli.Quote(checkScript),
                    60000,
                    out int exitCode,
                    out string capturedOutput,
                    out bool wasTimedOut);
                captured.ExitCode = exitCode;
                captured.Output = capturedOutput;
                captured.TimedOut = wasTimedOut;
                return captured;
            }).ContinueWith(task =>
            {
                mainThreadActions.Enqueue(() => CompleteValidation(task));
            });
        }

        private void CompleteValidation(Task<ValidationOutcome> task)
        {
            validationRunning = false;
            bool stale = !string.Equals(
                    validationWorkDirectory ?? string.Empty,
                    workDirectory ?? string.Empty,
                    StringComparison.Ordinal) ||
                !HasPreparedState();
            validationWorkDirectory = string.Empty;

            if (task.IsFaulted || task.IsCanceled)
            {
                string message = task.Exception != null
                    ? FirstLine(task.Exception.GetBaseException().Message)
                    : "validation cancelled";
                statusText = stale
                    ? "Selection changed during validation; result discarded."
                    : "Validation could not run: " + message;
                AppendLog("[Validate] " + message);
                Repaint();
                return;
            }

            ValidationOutcome outcome = task.Result;

            if (!string.IsNullOrEmpty(outcome.Output))
            {
                AppendLog("[Validate]\n" + outcome.Output);
            }

            if (stale)
            {
                statusText =
                    "Selection changed during validation; result discarded.";
                AppendLog("[Validate] " + statusText);
                Repaint();
                return;
            }

            if (outcome.TimedOut)
            {
                statusText = "Validation timed out.";
            }
            else if (outcome.Finished && outcome.ExitCode == 0)
            {
                statusText = "Validation passed. Ready to run.";
            }
            else
            {
                statusText =
                    $"Validation failed (exit {outcome.ExitCode}). " +
                    "Check the log.";
            }

            Repaint();
        }

        private void DrawCommand()
        {
            EditorGUILayout.BeginVertical("box");

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Command", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();

                using (new EditorGUI.DisabledScope(
                    string.IsNullOrEmpty(command)))
                {
                    if (GUILayout.Button(
                            "Copy Command",
                            GUILayout.Width(110.0f),
                            GUILayout.Height(20.0f)))
                    {
                        EditorGUIUtility.systemCopyBuffer = command;
                        statusText = "Command copied.";
                    }
                }

                using (new EditorGUI.DisabledScope(
                    string.IsNullOrEmpty(workDirectory)))
                {
                    if (GUILayout.Button(
                            "Open Work Folder",
                            GUILayout.Width(120.0f),
                            GUILayout.Height(20.0f)))
                    {
                        EditorUtility.RevealInFinder(workDirectory);
                    }
                }
            }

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

            if (wrappedLogStyle == null ||
                wrappedLogStyle.normal.textColor !=
                EditorStyles.textArea.normal.textColor)
            {
                wrappedLogStyle = new GUIStyle(EditorStyles.textArea)
                {
                    wordWrap = true
                };
            }

            string text = log.ToString();
            float contentWidth = Mathf.Max(100.0f, position.width - 64.0f);
            float contentHeight = Mathf.Max(
                180.0f,
                wrappedLogStyle.CalcHeight(
                    new GUIContent(text),
                    contentWidth));

            logScroll = EditorGUILayout.BeginScrollView(
                logScroll,
                GUILayout.Height(180.0f),
                GUILayout.ExpandWidth(true));
            EditorGUILayout.SelectableLabel(
                text,
                wrappedLogStyle,
                GUILayout.Width(contentWidth),
                GUILayout.Height(contentHeight));
            EditorGUILayout.EndScrollView();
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

            RefreshProfileSummaries();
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

        private bool TryGetPrinterMaterialSelections(
            out Dictionary<string, IReadOnlyList<string>> result,
            out string error)
        {
            result = new Dictionary<string, IReadOnlyList<string>>(
                StringComparer.Ordinal);
            error = null;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected || printer.Config == null)
                {
                    continue;
                }

                List<string> names = new List<string>(
                    SelectedMaterialNames(printer));
                names.Sort(StringComparer.OrdinalIgnoreCase);

                if (names.Count == 0)
                {
                    string label = string.IsNullOrWhiteSpace(
                            printer.Config.displayName)
                        ? printer.Config.id
                        : printer.Config.displayName;
                    error = $"Select at least one material for {label}.";
                    return false;
                }

                result[printer.Config.id] = names;
            }

            if (result.Count == 0)
            {
                error = "Select at least one printer.";
                return false;
            }

            return true;
        }

        private bool TryGetPrinterScaleSelections(
            out Dictionary<string, IReadOnlyList<string>> result,
            out string error)
        {
            result = new Dictionary<string, IReadOnlyList<string>>(
                StringComparer.Ordinal);
            error = null;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected || printer.Config == null)
                {
                    continue;
                }

                List<float> scales =
                    EffectiveScalesForPrinter(printer, out string scaleError);

                if (!string.IsNullOrEmpty(scaleError))
                {
                    string label = string.IsNullOrWhiteSpace(
                            printer.Config.displayName)
                        ? printer.Config.id
                        : printer.Config.displayName;
                    error = $"{label}: {scaleError}";
                    return false;
                }

                string formatted = FormatScales(scales);
                result[printer.Config.id] = new List<string>(
                    formatted.Split(
                        new[] { ',' },
                        StringSplitOptions.RemoveEmptyEntries));
            }

            if (result.Count == 0)
            {
                error = "Select at least one printer.";
                return false;
            }

            return true;
        }

        private bool HasPreparedState()
        {
            return !string.IsNullOrWhiteSpace(command) &&
                !string.IsNullOrWhiteSpace(runScriptPath) &&
                !string.IsNullOrWhiteSpace(manifestPath) &&
                !string.IsNullOrWhiteSpace(workDirectory) &&
                File.Exists(runScriptPath) &&
                File.Exists(manifestPath);
        }

        private bool TryGetLockedScales(
            out string lockedText,
            out string warning)
        {
            lockedText = string.Empty;
            warning = string.Empty;

            float[] locked = null;
            string firstText = string.Empty;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected ||
                    printer.Config == null ||
                    printer.Profile == null ||
                    !printer.Profile.Exists ||
                    printer.Profile.ScalePoints == null ||
                    printer.Profile.ScalePoints.Length < 2)
                {
                    continue;
                }

                float[] scales = printer.Profile.ScalePoints;
                string text = FormatScales(scales);

                if (locked == null)
                {
                    locked = scales;
                    firstText = text;
                }
                else if (!ScalesEqual(locked, scales))
                {
                    warning =
                        "Selected printers have existing profiles with " +
                        "different scale points; each printer will use its " +
                        "own locked scale points.";
                }
            }

            if (locked == null)
            {
                return false;
            }

            lockedText = firstText;
            return true;
        }

        private static bool ScalesEqual(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }

            for (int i = 0; i < a.Length; i++)
            {
                if (Mathf.Abs(a[i] - b[i]) > 0.00001f)
                {
                    return false;
                }
            }

            return true;
        }

        private static string FormatScales(IEnumerable<float> values)
        {
            List<string> parts = new List<string>();

            foreach (float value in values)
            {
                parts.Add(value.ToString(
                    "0.######",
                    CultureInfo.InvariantCulture));
            }

            return string.Join(",", parts);
        }

        private string EffectiveScaleText()
        {
            return TryGetLockedScales(out string locked, out _)
                ? locked
                : scales;
        }

        private List<string> SelectedScales()
        {
            List<float> parsed = new List<float>();
            string[] parts = (EffectiveScaleText() ?? string.Empty).Split(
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
                    parsed.Add(value);
                }
            }

            if (parsed.Count > 0 &&
                !parsed.Exists(value => Mathf.Abs(value - 1.0f) <= 0.000001f))
            {
                parsed.Add(1.0f);
            }

            parsed.Sort();
            List<float> unique = new List<float>();

            for (int i = 0; i < parsed.Count; i++)
            {
                float rounded = Mathf.Round(parsed[i] * 1000000.0f) /
                    1000000.0f;

                if (!unique.Exists(
                        existing => Mathf.Abs(existing - rounded) <=
                            0.000001f))
                {
                    unique.Add(rounded);
                }
            }

            List<string> result = new List<string>();

            for (int i = 0; i < unique.Count; i++)
            {
                result.Add(unique[i].ToString(
                    "0.######",
                    CultureInfo.InvariantCulture));
            }

            return result;
        }

        private List<float> EffectiveScalesForPrinter(
            PrinterEntry printer,
            out string error)
        {
            error = null;

            if (printer?.Profile != null &&
                printer.Profile.Exists &&
                printer.Profile.ScalePoints != null &&
                printer.Profile.ScalePoints.Length >= 2)
            {
                return new List<float>(printer.Profile.ScalePoints);
            }

            List<float> parsed = new List<float>();

            foreach (string part in SelectedScales())
            {
                if (float.TryParse(
                        part,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out float value) &&
                    value > 0.0f)
                {
                    parsed.Add(value);
                }
            }

            if (parsed.Count > 0 &&
                !parsed.Exists(value => Mathf.Abs(value - 1.0f) <= 0.000001f))
            {
                parsed.Add(1.0f);
            }

            List<float> unique = new List<float>();

            foreach (float value in parsed)
            {
                float rounded = Mathf.Round(value * 1000000.0f) /
                    1000000.0f;

                if (!unique.Exists(
                        existing => Mathf.Abs(existing - rounded) <=
                            0.000001f))
                {
                    unique.Add(rounded);
                }
            }

            unique.Sort();

            if (unique.Count < 2)
            {
                error = "At least two distinct positive scale points " +
                    "including 1.0 are required.";
            }

            return unique;
        }

        private List<string> ConfigMaterials(PrinterEntry printer)
        {
            HashSet<string> result = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            if (printer?.Config?.profiles == null)
            {
                return new List<string>();
            }

            for (int i = 0; i < printer.Config.profiles.Length; i++)
            {
                string material = printer.Config.profiles[i]?.material;

                if (!string.IsNullOrWhiteSpace(material))
                {
                    result.Add(material.Trim().ToUpperInvariant());
                }
            }

            return new List<string>(result);
        }

        private HashSet<string> SelectedMaterialNames(PrinterEntry printer)
        {
            HashSet<string> result = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            if (printer?.Materials == null)
            {
                return result;
            }

            for (int i = 0; i < printer.Materials.Count; i++)
            {
                if (printer.Materials[i].Selected &&
                    !string.IsNullOrWhiteSpace(printer.Materials[i].Name))
                {
                    result.Add(
                        printer.Materials[i].Name.Trim().ToUpperInvariant());
                }
            }

            return result;
        }

        private List<string> HeaderMaterials(PrinterEntry printer)
        {
            HashSet<string> result = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            if (printer?.Profile != null &&
                printer.Profile.Exists &&
                printer.Profile.Materials != null)
            {
                for (int i = 0; i < printer.Profile.Materials.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(
                            printer.Profile.Materials[i]))
                    {
                        result.Add(
                            printer.Profile.Materials[i]
                                .Trim()
                                .ToUpperInvariant());
                    }
                }
            }

            if (result.Count == 0)
            {
                return ConfigMaterials(printer);
            }

            return new List<string>(result);
        }

        private int EstimateJobCount()
        {
            List<ObjectToPrintMetaSO> selectedObjects = SelectedObjects();

            if (selectedObjects.Count == 0)
            {
                return 0;
            }

            int jobCount = 0;

            for (int i = 0; i < printers.Count; i++)
            {
                PrinterEntry printer = printers[i];

                if (!printer.Selected || printer.Config == null)
                {
                    continue;
                }

                List<float> scales =
                    EffectiveScalesForPrinter(printer, out _);

                if (scales.Count < 2)
                {
                    continue;
                }

                HashSet<string> selectedMaterials =
                    SelectedMaterialNames(printer);
                List<string> configMaterials = ConfigMaterials(printer);
                HashSet<string> configSet = new HashSet<string>(
                    configMaterials,
                    StringComparer.OrdinalIgnoreCase);

                if (bakeMode == "full")
                {
                    int materialCount;

                    if (printer.Profile != null && printer.Profile.Exists)
                    {
                        List<string> header = HeaderMaterials(printer);

                        if (!header.TrueForAll(
                                material => configSet.Contains(material) &&
                                    selectedMaterials.Contains(material)))
                        {
                            continue;
                        }

                        materialCount = 0;

                        foreach (string material in selectedMaterials)
                        {
                            if (configSet.Contains(material))
                            {
                                materialCount++;
                            }
                        }
                    }
                    else
                    {
                        materialCount = 0;

                        foreach (string material in selectedMaterials)
                        {
                            if (configSet.Contains(material))
                            {
                                materialCount++;
                            }
                        }
                    }

                    jobCount += selectedObjects.Count * materialCount *
                        54 * scales.Count;
                    continue;
                }

                if (printer.Profile == null || !printer.Profile.Exists)
                {
                    continue;
                }

                string referenceId = string.IsNullOrWhiteSpace(
                    calibrationBaseId)
                    ? printer.Config.referenceObjectId
                    : calibrationBaseId;

                if (string.IsNullOrWhiteSpace(referenceId) ||
                    !string.Equals(
                        printer.Profile.SourceOf(referenceId),
                        "full",
                        StringComparison.Ordinal))
                {
                    continue;
                }

                int targetCount = 0;

                for (int o = 0; o < selectedObjects.Count; o++)
                {
                    string objectId = selectedObjects[o].Id;

                    if (string.Equals(
                            objectId,
                            referenceId,
                            StringComparison.Ordinal) ||
                        string.Equals(
                            printer.Profile.SourceOf(objectId),
                            "full",
                            StringComparison.Ordinal))
                    {
                        continue;
                    }

                    targetCount++;
                }

                List<string> headerMaterials = HeaderMaterials(printer);
                int anchorMaterialCount = 0;

                for (int m = 0; m < headerMaterials.Count; m++)
                {
                    if (selectedMaterials.Contains(headerMaterials[m]))
                    {
                        anchorMaterialCount++;
                    }
                }

                if (anchorMaterialCount == 0)
                {
                    anchorMaterialCount = headerMaterials.Count;
                }

                int anchorCount = printer.Config.calibrationAnchors != null &&
                    printer.Config.calibrationAnchors.Length > 0
                    ? printer.Config.calibrationAnchors.Length
                    : 8 + Math.Max(0, scales.Count - 1);

                jobCount += targetCount * anchorMaterialCount * anchorCount;
            }

            return jobCount;
        }

        private void Prepare()
        {
            if (running || validationRunning)
            {
                return;
            }

            ClearPreparedState();
            RefreshProfileSummaries();

            List<ObjectToPrintMetaSO> selectedObjects = SelectedObjects();
            List<string> printerIds = SelectedPrinterIds();

            if (selectedObjects.Count == 0)
            {
                statusText = "Select at least one object.";
                Repaint();
                return;
            }

            if (printerIds.Count == 0)
            {
                statusText = "Select at least one printer.";
                Repaint();
                return;
            }

            if (!TryGetPrinterMaterialSelections(
                    out Dictionary<string, IReadOnlyList<string>>
                        printerMaterials,
                    out string materialError))
            {
                statusText = materialError;
                AppendLog("[Prepare] " + materialError);
                Repaint();
                return;
            }

            if (!TryGetPrinterScaleSelections(
                    out Dictionary<string, IReadOnlyList<string>>
                        printerScales,
                    out string scaleError))
            {
                statusText = scaleError;
                AppendLog("[Prepare] " + scaleError);
                Repaint();
                return;
            }

            List<string> materials = SelectedMaterials();
            List<string> scaleList = SelectedScales();

            if (materials.Count == 0)
            {
                statusText = "Select at least one material.";
                Repaint();
                return;
            }

            if (scaleList.Count < 2)
            {
                statusText = "Enter at least two positive scale points.";
                Repaint();
                return;
            }

            string referenceObjectId = string.Empty;

            if (bakeMode == "calibrated")
            {
                referenceObjectId = calibrationBaseId ?? string.Empty;

                if (!ValidateCalibrationBase(
                        referenceObjectId,
                        out string baseError))
                {
                    statusText = baseError;
                    AppendLog("[Prepare] " + baseError);
                    Repaint();
                    return;
                }
            }

            string runId = DateTime.Now.ToString(
                    "yyyyMMdd_HHmmss_fff",
                    CultureInfo.InvariantCulture) +
                "_" +
                Guid.NewGuid().ToString("N").Substring(0, 6);
            workDirectory = Path.Combine(
                Path.GetTempPath(),
                "DiplomaPrintBake",
                runId);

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
                    referenceObjectId,
                    pythonPath,
                    prusaSlicerPath,
                    printerMaterials: printerMaterials,
                    printerScales: printerScales);

                command = PrintBakeCli.BuildCommand(runScriptPath);
                statusText =
                    $"Prepared {selectedObjects.Count} object(s), " +
                    $"{printerIds.Count} printer(s), {materials.Count} " +
                    $"material(s), {bakeMode} mode.";
                AppendLog($"[Prepare] {statusText}");

                for (int i = 0; i < printerIds.Count; i++)
                {
                    string printerId = printerIds[i];
                    printerMaterials.TryGetValue(
                        printerId,
                        out IReadOnlyList<string> selectedForPrinter);
                    printerScales.TryGetValue(
                        printerId,
                        out IReadOnlyList<string> scalesForPrinter);
                    AppendLog(
                        $"[Prepare] {printerId}: materials " +
                        $"{string.Join(",", selectedForPrinter ?? Array.Empty<string>())}; " +
                        $"scales " +
                        $"{string.Join(",", scalesForPrinter ?? Array.Empty<string>())}");
                }

                if (!string.IsNullOrEmpty(referenceObjectId))
                {
                    AppendLog(
                        "[Prepare] Calibration base override: " +
                        referenceObjectId);
                }

                AppendLog(command);
            }
            catch (Exception exception)
            {
                ClearPreparedState();
                statusText = "Prepare failed: " + exception.Message;
                AppendLog("[Prepare] " + exception);
            }

            Repaint();
        }

        private void RunInEditor()
        {
            if (running || validationRunning)
            {
                return;
            }

            if (!HasPreparedState())
            {
                Prepare();
            }

            if (!HasPreparedState())
            {
                return;
            }

            bool started = false;

            try
            {
                // A previous cancel leaves a marker in the work directory; do
                // not let it immediately cancel a fresh run of the same plan.
                string cancelMarker = Path.Combine(
                    workDirectory,
                    "cancel");

                if (File.Exists(cancelMarker))
                {
                    File.Delete(cancelMarker);
                }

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

                lock (processExitLock)
                {
                    exitSeen = false;
                    exitCode = -1;
                }

                cancelRequested = false;
                cancelForceKillTime = 0.0;
                activeRunWorkDirectory = workDirectory;
                running = true;
                statusText = "Baking...";
                AppendLog("[Run] " + command);
                process.Start();
                started = true;
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                EditorApplication.update -= UpdateProcess;
                EditorApplication.update += UpdateProcess;
            }
            catch (Exception exception)
            {
                EditorApplication.update -= UpdateProcess;

                if (process != null)
                {
                    process.OutputDataReceived -= OnProcessOutput;
                    process.ErrorDataReceived -= OnProcessOutput;
                    process.Exited -= OnProcessExited;

                    if (started)
                    {
                        try
                        {
                            if (!process.HasExited)
                            {
                                KillProcessTree(process);
                            }
                        }
                        catch (Exception killException)
                        {
                            AppendLog("[Run] " + killException.Message);
                        }
                    }

                    process.Dispose();
                    process = null;
                }

                lock (processExitLock)
                {
                    exitSeen = false;
                    exitCode = -1;
                }

                running = false;
                cancelRequested = false;
                cancelForceKillTime = 0.0;
                activeRunWorkDirectory = string.Empty;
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
            Process exited = sender as Process;

            lock (processExitLock)
            {
                if (exited == null || !ReferenceEquals(exited, process))
                {
                    return;
                }

                try
                {
                    exitCode = exited.ExitCode;
                }
                catch (Exception)
                {
                    exitCode = -1;
                }

                exitSeen = true;
            }
        }

        private int ConsumeProcessExit(out Process finishedProcess)
        {
            lock (processExitLock)
            {
                finishedProcess = null;

                if (!exitSeen)
                {
                    return -1;
                }

                exitSeen = false;
                finishedProcess = process;
                process = null;
                return exitCode;
            }
        }

        private bool IsProcessActive()
        {
            lock (processExitLock)
            {
                if (exitSeen || process == null)
                {
                    return false;
                }

                try
                {
                    return !process.HasExited;
                }
                catch (Exception)
                {
                    return false;
                }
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

            if (running &&
                cancelRequested &&
                cancelForceKillTime > 0.0 &&
                EditorApplication.timeSinceStartup >= cancelForceKillTime)
            {
                cancelForceKillTime = 0.0;

                try
                {
                    if (IsProcessActive())
                    {
                        KillProcessTree(process);
                    }
                }
                catch (Exception exception)
                {
                    AppendLog("[Cancel] " + exception.Message);
                }
            }

            bool exitObserved;
            lock (processExitLock)
            {
                exitObserved = exitSeen;
            }

            if (!exitObserved)
            {
                if (running)
                {
                    Repaint();
                }

                return;
            }

            int finishedExitCode =
                ConsumeProcessExit(out Process finishedProcess);
            running = false;
            bool wasCancelled = cancelRequested;
            cancelRequested = false;
            cancelForceKillTime = 0.0;
            activeRunWorkDirectory = string.Empty;

            if (finishedProcess != null)
            {
                finishedProcess.OutputDataReceived -= OnProcessOutput;
                finishedProcess.ErrorDataReceived -= OnProcessOutput;
                finishedProcess.Exited -= OnProcessExited;
                finishedProcess.Dispose();
            }

            while (processOutput.TryDequeue(out string trailingLine))
            {
                AppendLog(trailingLine);
            }

            EditorApplication.update -= UpdateProcess;
            AssetDatabase.Refresh();
            RefreshProfileSummaries();

            if (wasCancelled)
            {
                statusText = "Bake cancelled.";
            }
            else
            {
                statusText = finishedExitCode == 0
                    ? "Bake complete. Profiles refreshed."
                    : $"Bake failed (exit {finishedExitCode}). Check the log.";
            }

            AppendLog("[Run] " + statusText);
            Repaint();
        }

        private void OpenTerminal()
        {
            if (!HasPreparedState())
            {
                Prepare();
            }

            if (!HasPreparedState())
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
            if (!running || cancelRequested || !IsProcessActive())
            {
                return;
            }

            cancelRequested = true;
            cancelForceKillTime =
                EditorApplication.timeSinceStartup + CancelGraceSeconds;

            // Write the marker into the directory of the active run, not the
            // current preparation: selection edits during the run clear the
            // prepared work directory.
            if (!string.IsNullOrWhiteSpace(activeRunWorkDirectory))
            {
                try
                {
                    File.WriteAllText(
                        Path.Combine(activeRunWorkDirectory, "cancel"),
                        "cancel");
                }
                catch (Exception exception)
                {
                    AppendLog(
                        "[Cancel] Could not write cancel marker: " +
                        exception.Message);
                }
            }

            // Give bake.py a moment to stop active slicers and update
            // status.json; UpdateProcess kills the process tree if it hangs.
            statusText = "Cancel requested. Stopping active jobs...";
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

        private void ClearPreparedState()
        {
            command = string.Empty;
            manifestPath = string.Empty;
            runScriptPath = string.Empty;
            workDirectory = string.Empty;
        }

        private void MarkDirty(
            string message = "Selection changed. Press Prepare.")
        {
            ClearPreparedState();
            statusText = message;
        }
    }
}
