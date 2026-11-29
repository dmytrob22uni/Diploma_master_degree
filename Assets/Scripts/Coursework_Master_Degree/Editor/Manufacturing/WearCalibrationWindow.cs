using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.FFF.Jobs;
using Coursework_Master_Degree.Items.Wear;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;
using Coursework_Master_Degree.ScriptableObjects.Items.Wear;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;

namespace Coursework_Master_Degree.Editor.Manufacturing
{
    /// <summary>
    /// One-page authoring tool for the wear model. It shows every wear logic
    /// referenced by a prefab, computes what one reference print consumes,
    /// lets the designer set the target lifetime, and writes the value back
    /// with Undo support.
    ///
    /// The reference job is captured from the baked print profile rather than
    /// typed by hand, so the preview and runtime always share the same data.
    /// </summary>
    public sealed class WearCalibrationWindow : EditorWindow
    {
        private const string TuningFolder = "Assets/SOs/Items/Wear";
        private const string TuningPath =
            TuningFolder + "/wear_tuning_SO.asset";

        private static readonly float[] PreviewScales =
            { 0.5f, 1.0f, 1.5f, 2.0f };

        private WearTuningSO tuning;
        private PrinterPrintProfileSO previewProfile;
        private ObjectToPrintMetaSO previewObject;
        private ItemType previewMaterial = ItemType.PLA;
        private PrintSettings previewSettings;
        private float previewScale = 2.0f;
        private float heatCoolSeconds = 470.0f;
        private float axisSpeed = 0.15f;
        private float fanRpm = 3000.0f;
        private float fumesDensity = 1.0f;
        private bool useEnclosure = true;
        private bool printerPartsOnly = true;
        private bool showReference = true;
        private bool showAdvanced;
        private bool showPreview;
        private Vector2 pageScroll;
        private List<WearSetupEntry> entries = new List<WearSetupEntry>();
        private string status;

        [MenuItem("Tools/Manufacturing/Wear Calibration")]
        public static void Open()
        {
            GetWindow<WearCalibrationWindow>("Wear Calibration");
        }

        private void OnEnable()
        {
            minSize = new Vector2(820.0f, 700.0f);

            previewSettings = PrintSettings.Default;
            previewSettings.Layer = LayerHeightPreset.Fine;
            previewSettings.Speed = PrintSpeedPreset.Slow;
            previewSettings.Infill = InfillPattern.Gyroid;
            previewSettings.Supports = SupportsMode.Auto;

            tuning = FindTuning();
            previewProfile = FindProfile();
            previewObject = FindBunny();

            if (tuning != null)
            {
                heatCoolSeconds = tuning.Reference.HeatCoolSeconds;
                axisSpeed = tuning.Reference.AxisTravelMetersPerSecond;
                fanRpm = tuning.Reference.FanRPM;
                fumesDensity = tuning.Reference.FumesDensity;
                useEnclosure = tuning.Reference.UseEnclosure;
            }

            Scan();
        }

        private void OnGUI()
        {
            pageScroll = EditorGUILayout.BeginScrollView(pageScroll);

            EditorGUILayout.LabelField(
                "Wear Calibration",
                EditorStyles.boldLabel);

            EditorGUILayout.HelpBox(
                "Each part authors Expected Lifetime in reference prints. " +
                "The reference print is captured from the baked print " +
                "profile. WearWorkInfluence compresses larger/longer jobs: " +
                "0 = every print consumes the same lifetime, 1 = physical " +
                "proportionality.",
                MessageType.None);

            tuning = (WearTuningSO)EditorGUILayout.ObjectField(
                "Wear tuning asset",
                tuning,
                typeof(WearTuningSO),
                false);

            if (tuning == null)
            {
                EditorGUILayout.HelpBox(
                    "No WearTuningSO assigned. Create the tuning asset to " +
                    "start calibrating.",
                    MessageType.Warning);

                if (GUILayout.Button("Create wear tuning asset"))
                {
                    CreateTuningAsset();
                }

                EditorGUILayout.EndScrollView();
                return;
            }

            tuning.Reference ??= new WearReference();

            DrawReferenceSection();
            DrawTuningFields();
            DrawScanSection();
            DrawRows();
            DrawPreviewSection();
            DrawDiagnostics();

            if (!string.IsNullOrEmpty(status))
            {
                EditorGUILayout.HelpBox(status, MessageType.Info);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawReferenceSection()
        {
            showReference = EditorGUILayout.Foldout(
                showReference,
                "Reference print",
                true);

            if (!showReference)
            {
                return;
            }

            EditorGUILayout.BeginVertical("box");

            tuning.Reference ??= new WearReference();

            EditorGUILayout.LabelField(
                "Current reference",
                EditorStyles.boldLabel);

            WearReference reference = tuning.Reference;
            EditorGUILayout.LabelField(
                "Job",
                $"{reference.PrintSeconds / 3600.0f:0.00} h print, " +
                $"{reference.FilamentMeters:0.00} m, " +
                $"{reference.AxisKilometers:0.00} km, " +
                $"{reference.HotSeconds / 3600.0f:0.00} h hot");

            EditorGUILayout.LabelField(
                "Material",
                $"hardness {reference.MaterialHardness:0.00}, " +
                $"abrasiveness {reference.MaterialAbrasiveness:0.00}");

            EditorGUILayout.LabelField(
                "Machine",
                $"{reference.NozzleTemperature:0} / " +
                $"{reference.BedTemperature:0} / " +
                $"{reference.ChamberTemperature:0} °C, " +
                $"{reference.FanRPM:0} RPM, fumes {reference.FumesDensity:0.0}");

            EditorGUILayout.Space();

            previewProfile = (PrinterPrintProfileSO)EditorGUILayout.ObjectField(
                "Print profile",
                previewProfile,
                typeof(PrinterPrintProfileSO),
                false);

            previewObject = (ObjectToPrintMetaSO)EditorGUILayout.ObjectField(
                "Reference object",
                previewObject,
                typeof(ObjectToPrintMetaSO),
                false);

            previewMaterial = (ItemType)EditorGUILayout.EnumPopup(
                "Material",
                previewMaterial);

            previewSettings.Layer =
                (LayerHeightPreset)EditorGUILayout.EnumPopup(
                    "Layer",
                    previewSettings.Layer);

            previewSettings.Speed =
                (PrintSpeedPreset)EditorGUILayout.EnumPopup(
                    "Speed",
                    previewSettings.Speed);

            previewSettings.Infill =
                (InfillPattern)EditorGUILayout.EnumPopup(
                    "Infill",
                    previewSettings.Infill);

            previewSettings.Supports =
                (SupportsMode)EditorGUILayout.EnumPopup(
                    "Supports",
                    previewSettings.Supports);

            previewScale = Mathf.Max(
                0.01f,
                EditorGUILayout.FloatField("Scale", previewScale));

            heatCoolSeconds = Mathf.Max(
                0.0f,
                EditorGUILayout.FloatField(
                    "Heat/cool seconds",
                    heatCoolSeconds));

            axisSpeed = Mathf.Max(
                0.0f,
                EditorGUILayout.FloatField(
                    "Axis travel m/s",
                    axisSpeed));

            fanRpm = Mathf.Max(
                0.0f,
                EditorGUILayout.FloatField("Fan RPM", fanRpm));

            fumesDensity = Mathf.Max(
                0.0f,
                EditorGUILayout.FloatField("Fumes density", fumesDensity));

            useEnclosure = EditorGUILayout.Toggle(
                "Use enclosure",
                useEnclosure);

            if (GUILayout.Button("Capture reference from print profile"))
            {
                CaptureReference();
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawTuningFields()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(
                "Global multipliers",
                EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();

            tuning.MasterMultiplier = Mathf.Max(
                0.0f,
                EditorGUILayout.FloatField(
                    "Master multiplier",
                    tuning.MasterMultiplier));

            tuning.WearWorkInfluence = EditorGUILayout.Slider(
                "Wear work influence",
                tuning.WearWorkInfluence,
                0.0f,
                1.0f);

            showAdvanced = EditorGUILayout.Foldout(
                showAdvanced,
                "Advanced category multipliers",
                true);

            if (showAdvanced)
            {
                tuning.ThermalMultiplier = Mathf.Max(
                    0.0f,
                    EditorGUILayout.FloatField(
                        "Thermal",
                        tuning.ThermalMultiplier));
                tuning.AbrasionMultiplier = Mathf.Max(
                    0.0f,
                    EditorGUILayout.FloatField(
                        "Abrasion",
                        tuning.AbrasionMultiplier));
                tuning.MotionMultiplier = Mathf.Max(
                    0.0f,
                    EditorGUILayout.FloatField(
                        "Motion",
                        tuning.MotionMultiplier));
                tuning.AirflowMultiplier = Mathf.Max(
                    0.0f,
                    EditorGUILayout.FloatField(
                        "Airflow",
                        tuning.AirflowMultiplier));
                tuning.UseMultiplier = Mathf.Max(
                    0.0f,
                    EditorGUILayout.FloatField(
                        "Use",
                        tuning.UseMultiplier));
            }

            if (EditorGUI.EndChangeCheck())
            {
                EditorUtility.SetDirty(tuning);
            }

            EditorGUILayout.HelpBox(
                "Master scales every printer/enclosure part. Category " +
                "multipliers are advanced balance knobs; keep them at 1 " +
                "unless a whole family is consistently off. Spool filament " +
                "consumption is physical and is never scaled.",
                MessageType.None);
        }

        private void DrawScanSection()
        {
            EditorGUILayout.Space();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Scan prefabs and wear assets"))
                {
                    Scan();
                }

                GUI.enabled = HasCheckedRows();

                if (GUILayout.Button("Apply checked lifetimes"))
                {
                    ApplyChecked();
                }

                GUI.enabled = true;
            }

            printerPartsOnly = EditorGUILayout.Toggle(
                "Printer/enclosure parts only",
                printerPartsOnly);

            if (entries.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    "Nothing scanned yet. Press Scan.",
                    MessageType.Info);
            }
        }

        private void DrawRows()
        {
            for (int i = 0; i < entries.Count; i++)
            {
                WearSetupEntry entry = entries[i];

                if (printerPartsOnly && !entry.IsPrinterPart)
                {
                    continue;
                }

                DrawEntry(entry);
            }
        }

        private void DrawEntry(WearSetupEntry entry)
        {
            EditorGUILayout.BeginVertical("box");

            string typeName = entry.Logic != null
                ? entry.Logic.GetType().Name
                : "No logic";

            EditorGUILayout.LabelField(
                $"{entry.PartName}  [{typeName}]",
                EditorStyles.boldLabel);

            if (!string.IsNullOrEmpty(entry.PrefabPath))
            {
                EditorGUILayout.LabelField(
                    entry.PrefabPath,
                    EditorStyles.miniLabel);
            }
            else if (!string.IsNullOrEmpty(entry.AssetPath))
            {
                EditorGUILayout.LabelField(
                    entry.AssetPath,
                    EditorStyles.miniLabel);
            }

            if (!string.IsNullOrEmpty(entry.Note))
            {
                EditorGUILayout.HelpBox(entry.Note, MessageType.Warning);
            }

            if (entry.Logic == null)
            {
                EditorGUILayout.EndVertical();
                return;
            }

            if (!entry.Logic.UsesLifetime)
            {
                EditorGUILayout.LabelField(
                    "Consumable",
                    "Condition is remaining spool filament; no lifetime " +
                    "target is authored here.");
                EditorGUILayout.EndVertical();
                return;
            }

            string lifetimeLabel = entry.Logic.Group == WearGroup.Use
                ? "Expected lifetime (uses)"
                : "Expected lifetime (reference prints)";

            EditorGUI.BeginChangeCheck();

            float lifetime = EditorGUILayout.FloatField(
                lifetimeLabel,
                entry.TargetLifetime);

            if (EditorGUI.EndChangeCheck())
            {
                entry.TargetLifetime = Mathf.Max(0.1f, lifetime);
                entry.Apply = true;
            }

            entry.Apply = EditorGUILayout.ToggleLeft(
                "Apply this lifetime",
                entry.Apply);

            float conditionLoss = 100.0f /
                Mathf.Max(0.1f, entry.Logic.ExpectedLifetime);

            EditorGUILayout.LabelField(
                "Current",
                $"lifetime {entry.Logic.ExpectedLifetime:0.##}, " +
                $"condition loss per reference unit {conditionLoss:0.##}");

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Ping asset"))
                {
                    EditorGUIUtility.PingObject(entry.Logic);
                }

                if (GUILayout.Button("Select asset"))
                {
                    Selection.activeObject = entry.Logic;
                }
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawPreviewSection()
        {
            EditorGUILayout.Space();
            showPreview = EditorGUILayout.Foldout(
                showPreview,
                "Preview lifetime matrix",
                true);

            if (!showPreview)
            {
                return;
            }

            if (previewProfile == null || previewObject == null)
            {
                EditorGUILayout.HelpBox(
                    "Assign a print profile and a reference object to " +
                    "preview lifetimes at different scales.",
                    MessageType.Info);
                return;
            }

            WearSample[] samples = new WearSample[PreviewScales.Length];
            WearContext[] contexts = new WearContext[PreviewScales.Length];
            bool[] valid = new bool[PreviewScales.Length];

            for (int i = 0; i < PreviewScales.Length; i++)
            {
                valid[i] = previewProfile.TryEvaluate(
                    previewObject,
                    previewMaterial,
                    previewSettings,
                    PreviewScales[i],
                    out PrintEstimate estimate);

                if (!valid[i])
                {
                    continue;
                }

                samples[i] = WearPreviewCalculator.CreateSample(
                    tuning.Reference,
                    estimate,
                    previewMaterial,
                    tuning.Reference.FanRPM,
                    tuning.Reference.FumesDensity,
                    true);

                contexts[i] = tuning.CreateContext(
                    estimate.Seconds,
                    estimate.FilamentMeters,
                    tuning.Reference.AxisTravelMetersPerSecond);
            }

            EditorGUILayout.HelpBox(
                "Prints until worn out at x0.5 / x1 / x1.5 / x2 for the " +
                "selected material/settings. Scale 2 is the reference.",
                MessageType.None);

            for (int entryIndex = 0;
                 entryIndex < entries.Count;
                 entryIndex++)
            {
                WearSetupEntry entry = entries[entryIndex];

                if (printerPartsOnly && !entry.IsPrinterPart)
                {
                    continue;
                }

                if (entry.Logic == null || !entry.Logic.UsesLifetime)
                {
                    continue;
                }

                string line = string.Empty;

                for (int i = 0; i < PreviewScales.Length; i++)
                {
                    if (!valid[i])
                    {
                        line += "—   ";
                        continue;
                    }

                    WearSample sample = samples[i];
                    sample.IsEnclosurePart = entry.IsEnclosurePart;
                    float prints = WearPreviewCalculator.PrintsUntilWorn(
                        entry.Logic,
                        sample,
                        contexts[i]);
                    line += WearPreviewCalculator.FormatPrints(prints) +
                        "   ";
                }

                EditorGUILayout.LabelField(
                    $"{entry.PartName}",
                    line + "  (x0.5 / x1 / x1.5 / x2)");
            }
        }

        private void DrawDiagnostics()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(
                "Diagnostics",
                EditorStyles.boldLabel);

            List<string> warnings = new List<string>();

            if (tuning.Reference.PrintSeconds <= 0.001f ||
                tuning.Reference.FilamentMeters <= 0.001f)
            {
                warnings.Add(
                    "Reference print has zero time or filament. Capture it " +
                    "again from the print profile.");
            }

            for (int i = 0; i < entries.Count; i++)
            {
                WearSetupEntry entry = entries[i];

                if (entry.Logic == null)
                {
                    warnings.Add($"{entry.PartName}: no wear logic.");
                    continue;
                }

                if (entry.PrefabReferenceCount == 0)
                {
                    warnings.Add(
                        $"{entry.Logic.name}: orphan wear asset (not used " +
                        "by any scanned prefab).");
                }

                if (entry.Logic.ExpectedLifetime <= 0.0f)
                {
                    warnings.Add(
                        $"{entry.Logic.name}: lifetime must be positive.");
                }
            }

            if (warnings.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    "No wear setup warnings.",
                    MessageType.Info);
                return;
            }

            for (int i = 0; i < warnings.Count; i++)
            {
                EditorGUILayout.HelpBox(warnings[i], MessageType.Warning);
            }
        }

        private void Scan()
        {
            entries = WearSetupScanner.Scan();
            WearPreviewCalculator.ClearCache();
            Repaint();
        }

        private void ApplyChecked()
        {
            int applied = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                WearSetupEntry entry = entries[i];

                if (!entry.Apply ||
                    entry.Logic == null ||
                    !entry.Logic.UsesLifetime)
                {
                    continue;
                }

                Undo.RecordObject(entry.Logic, "Calibrate wear lifetime");
                entry.Logic.ExpectedLifetime = Mathf.Max(
                    0.1f,
                    entry.TargetLifetime);
                EditorUtility.SetDirty(entry.Logic);
                applied++;
            }

            if (applied == 0)
            {
                status = "No checked wear lifetimes to apply.";
                return;
            }

            AssetDatabase.SaveAssets();
            status = $"Applied {applied} wear lifetime(s).";
            Scan();
            status = $"Applied {applied} wear lifetime(s).";
        }

        private void CaptureReference()
        {
            if (previewProfile == null || previewObject == null)
            {
                status =
                    "Assign a print profile and reference object first.";
                return;
            }

            if (!previewProfile.TryEvaluate(
                    previewObject,
                    previewMaterial,
                    previewSettings,
                    previewScale,
                    out PrintEstimate estimate))
            {
                status =
                    "The selected print profile has no estimate for this " +
                    "object/material/settings/scale.";
                return;
            }

            WearReference reference = tuning.Reference;

            if (reference == null)
            {
                status = "The tuning asset has no reference print.";
                return;
            }

            reference.PrintSeconds = Mathf.Max(0.001f, estimate.Seconds);
            reference.FilamentMeters = Mathf.Max(
                0.001f,
                estimate.FilamentMeters);
            reference.HeatCoolSeconds = Mathf.Max(0.0f, heatCoolSeconds);
            reference.AxisTravelMetersPerSecond = Mathf.Max(0.0f, axisSpeed);
            reference.FanRPM = Mathf.Max(0.0f, fanRpm);
            reference.FumesDensity = Mathf.Max(0.0f, fumesDensity);
            reference.UseEnclosure = useEnclosure;
            reference.OnValidate();

            FilamentMaterialDefaults.Targets(
                previewMaterial,
                null,
                out float nozzle,
                out float bed,
                out float chamber);

            reference.NozzleTemperature = nozzle;
            reference.BedTemperature = bed;
            reference.ChamberTemperature = chamber;

            if (WearPreviewCalculator.TryGetMaterialValues(
                    previewMaterial,
                    out float hardness,
                    out float abrasiveness))
            {
                reference.MaterialHardness = hardness;
                reference.MaterialAbrasiveness = abrasiveness;
            }

            EditorUtility.SetDirty(tuning);
            AssetDatabase.SaveAssets();
            status =
                $"Reference captured: {reference.PrintSeconds / 3600.0f:0.00} h, " +
                $"{reference.FilamentMeters:0.00} m.";
            Repaint();
        }

        private bool HasCheckedRows()
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Apply)
                {
                    return true;
                }
            }

            return false;
        }

        private static WearTuningSO FindTuning()
        {
            WearTuningSO direct =
                AssetDatabase.LoadAssetAtPath<WearTuningSO>(TuningPath);

            if (direct != null)
            {
                return direct;
            }

            string[] guids = AssetDatabase.FindAssets("t:WearTuningSO");

            for (int i = 0; i < guids.Length; i++)
            {
                WearTuningSO found =
                    AssetDatabase.LoadAssetAtPath<WearTuningSO>(
                        AssetDatabase.GUIDToAssetPath(guids[i]));

                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private void CreateTuningAsset()
        {
            if (!AssetDatabase.IsValidFolder(TuningFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/SOs/Items"))
                {
                    AssetDatabase.CreateFolder("Assets/SOs", "Items");
                }

                AssetDatabase.CreateFolder("Assets/SOs/Items", "Wear");
            }

            WearTuningSO created = CreateInstance<WearTuningSO>();
            AssetDatabase.CreateAsset(created, TuningPath);
            AssetDatabase.SaveAssets();
            tuning = created;
            Selection.activeObject = created;
            EditorGUIUtility.PingObject(created);
            status = "Created wear tuning asset.";
        }

        private static PrinterPrintProfileSO FindProfile()
        {
            string[] guids = AssetDatabase.FindAssets(
                "t:PrinterPrintProfileSO");

            for (int i = 0; i < guids.Length; i++)
            {
                PrinterPrintProfileSO profile =
                    AssetDatabase.LoadAssetAtPath<PrinterPrintProfileSO>(
                        AssetDatabase.GUIDToAssetPath(guids[i]));

                if (profile != null && profile.IsValid)
                {
                    return profile;
                }
            }

            return null;
        }

        private static ObjectToPrintMetaSO FindBunny()
        {
            string[] guids = AssetDatabase.FindAssets(
                "t:ObjectToPrintMetaSO");

            for (int i = 0; i < guids.Length; i++)
            {
                ObjectToPrintMetaSO meta =
                    AssetDatabase.LoadAssetAtPath<ObjectToPrintMetaSO>(
                        AssetDatabase.GUIDToAssetPath(guids[i]));

                if (meta != null &&
                    meta.name.IndexOf(
                        "bunny",
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return meta;
                }
            }

            return null;
        }
    }
}
