using System.Collections.Generic;
using System.Text;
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
    /// Headless/manual validation for the wear model. It prints the actual
    /// reference-print lifetime of every part so a playtest can compare the
    /// authored targets with what the runtime will apply.
    /// </summary>
    public static class WearCalibrationValidation
    {
        [MenuItem("Tools/Manufacturing/Validate Wear Setup")]
        public static void Validate()
        {
            WearTuningSO tuning = FindTuning();

            if (tuning == null)
            {
                Debug.LogError(
                    "[WearValidation] No WearTuningSO asset found.");
                return;
            }

            List<WearSetupEntry> entries = WearSetupScanner.Scan();
            tuning.Reference ??= new WearReference();
            StringBuilder log = new StringBuilder();
            log.AppendLine("[WearValidation] Reference prints:");
            log.AppendLine(
                $"  {tuning.Reference.PrintSeconds / 3600.0f:0.00} h, " +
                $"{tuning.Reference.FilamentMeters:0.00} m, " +
                $"influence {tuning.WearWorkInfluence:0.00}");

            int missing = 0;
            int orphans = 0;
            int index = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                WearSetupEntry entry = entries[i];

                if (entry.Logic == null)
                {
                    missing++;
                    continue;
                }

                if (entry.PrefabReferenceCount == 0)
                {
                    orphans++;
                }

                if (!entry.Logic.UsesLifetime)
                {
                    continue;
                }

                if (entry.Logic.ExpectedLifetime <= 0.0f)
                {
                    missing++;
                }

                index++;
                log.AppendLine(
                    $"  {entry.PartName}: {entry.Logic.ExpectedLifetime:0.##} " +
                    $"reference unit(s)");
            }

            log.AppendLine(
                $"[WearValidation] {index} lifetime-based parts, {orphans} " +
                $"orphan wear assets, {missing} missing/invalid.");

            LogPreview(
                tuning,
                entries,
                log,
                "Normal/scale 2",
                PrintSettings.Default,
                2.0f);

            PrintSettings fine = PrintSettings.Default;
            fine.Layer = LayerHeightPreset.Fine;
            fine.Speed = PrintSpeedPreset.Slow;
            fine.Infill = InfillPattern.Gyroid;
            fine.Supports = SupportsMode.Auto;
            LogPreview(
                tuning,
                entries,
                log,
                "Fine/Slow/Gyroid/Auto scale 2",
                fine,
                2.0f);

            LogPrinterTuning(log);

            Debug.Log(log.ToString());
        }

        private static void LogPrinterTuning(StringBuilder log)
        {
            string[] guids = AssetDatabase.FindAssets(
                "t:Prefab",
                new[] { "Assets/Art/3D/Prefabs/Items/FFF/Printer_model" });

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                GameObject prefab =
                    AssetDatabase.LoadAssetAtPath<GameObject>(path);

                if (prefab == null)
                {
                    continue;
                }

                Printer printer = prefab.GetComponentInChildren<Printer>(true);

                if (printer == null)
                {
                    continue;
                }

                log.AppendLine(
                    $"[WearValidation] {prefab.name} WearTuning: " +
                    (printer.WearTuning != null
                        ? printer.WearTuning.name
                        : "MISSING"));
                return;
            }
        }

        private static void LogPreview(
            WearTuningSO tuning,
            List<WearSetupEntry> entries,
            StringBuilder log,
            string label,
            in PrintSettings settings,
            float scale)
        {
            PrinterPrintProfileSO profile = FindProfile();
            ObjectToPrintMetaSO bunny = FindBunny();

            if (profile == null || bunny == null)
            {
                return;
            }

            if (!profile.TryEvaluate(
                    bunny,
                    ItemType.PLA,
                    settings,
                    scale,
                    out PrintEstimate estimate))
            {
                return;
            }

            WearSample sample = WearPreviewCalculator.CreateSample(
                tuning.Reference,
                estimate,
                ItemType.PLA,
                tuning.Reference.FanRPM,
                tuning.Reference.FumesDensity,
                false);

            WearContext context = tuning.CreateContext(
                estimate.Seconds,
                estimate.FilamentMeters,
                tuning.Reference.AxisTravelMetersPerSecond);

            log.AppendLine($"[WearValidation] {label} preview:");

            for (int i = 0; i < entries.Count; i++)
            {
                WearSetupEntry entry = entries[i];

                if (entry.Logic == null || !entry.Logic.UsesLifetime)
                {
                    continue;
                }

                WearSample partSample = sample;
                partSample.IsEnclosurePart = entry.IsEnclosurePart;
                float prints = WearPreviewCalculator.PrintsUntilWorn(
                    entry.Logic,
                    partSample,
                    context);

                log.AppendLine(
                    $"  {entry.PartName}: " +
                    $"{WearPreviewCalculator.FormatPrints(prints)} prints");
            }
        }

        private static WearTuningSO FindTuning()
        {
            string[] guids = AssetDatabase.FindAssets("t:WearTuningSO");

            for (int i = 0; i < guids.Length; i++)
            {
                WearTuningSO tuning =
                    AssetDatabase.LoadAssetAtPath<WearTuningSO>(
                        AssetDatabase.GUIDToAssetPath(guids[i]));

                if (tuning != null)
                {
                    return tuning;
                }
            }

            return null;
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
                        System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return meta;
                }
            }

            return null;
        }
    }
}
