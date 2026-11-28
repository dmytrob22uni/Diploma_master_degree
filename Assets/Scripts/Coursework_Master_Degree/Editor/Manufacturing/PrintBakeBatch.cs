using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.FFF.Jobs;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;

namespace Coursework_Master_Degree.Editor.Manufacturing
{
    /// <summary>
    /// Headless entry points for CI or scripted bakes. No menu window.
    /// </summary>
    public static class PrintBakeBatch
    {
        public static void Export()
        {
            string workDirectory = Environment.GetEnvironmentVariable(
                "PRINT_BAKE_WORK_DIR");

            if (string.IsNullOrWhiteSpace(workDirectory))
            {
                workDirectory = Path.Combine(
                    Path.GetTempPath(),
                    "DiplomaPrintBake",
                    "batch");
            }

            List<ObjectToPrintMetaSO> metas = FindMetas();

            if (metas.Count == 0)
            {
                throw new InvalidOperationException(
                    "No ObjectToPrintMetaSO assets were found.");
            }

            PrintBakeManifest manifest = PrintModelExporter.Export(
                metas,
                workDirectory);

            string manifestPath = Path.Combine(
                workDirectory,
                "manifest.json");
            PrintModelExporter.WriteManifest(manifest, manifestPath);

            Debug.Log(
                $"[PrintBakeBatch] Exported {metas.Count} object(s) to " +
                $"{workDirectory}.\nManifest: {manifestPath}");
        }

        public static void ValidateProfiles()
        {
            string[] guids = AssetDatabase.FindAssets(
                "t:PrinterPrintProfileSO");

            if (guids.Length == 0)
            {
                Debug.LogWarning(
                    "[PrintBakeBatch] No PrinterPrintProfileSO assets found.");
                return;
            }

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                PrinterPrintProfileSO profile =
                    AssetDatabase.LoadAssetAtPath<PrinterPrintProfileSO>(path);

                if (profile == null)
                {
                    continue;
                }

                if (profile.IsValid)
                {
                    Debug.Log(
                        $"[PrintBakeBatch] {path}: valid, " +
                        $"{profile.ObjectCount} object(s), " +
                        $"{profile.ScaleCount} scale(s).");
                }
                else
                {
                    Debug.LogError(
                        $"[PrintBakeBatch] {path}: invalid\n" +
                        profile.ValidationError);
                }
            }
        }

        public static void ShowProfileSources()
        {
            string[] guids = AssetDatabase.FindAssets(
                "t:PrinterPrintProfileSO");

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                PrinterPrintProfileSO profile =
                    AssetDatabase.LoadAssetAtPath<PrinterPrintProfileSO>(path);

                if (profile == null)
                {
                    continue;
                }

                Debug.Log(
                    $"[PrintBakeBatch] {path}: valid={profile.IsValid}");

                for (int o = 0; o < profile.Objects.Count; o++)
                {
                    ObjectPrintEstimate estimate = profile.Objects[o];
                    Debug.Log(
                        $"[PrintBakeBatch]   {estimate.ObjectId} " +
                        $"source={estimate.Source} " +
                        $"derived={estimate.IsDerived} " +
                        $"reference={estimate.ReferenceObjectId}");
                }
            }
        }

        public static void SmokeTest()
        {
            string[] profileGuids = AssetDatabase.FindAssets(
                "t:PrinterPrintProfileSO");

            if (profileGuids.Length == 0)
            {
                Debug.LogError("[PrintBakeBatch] No print profiles found.");
                return;
            }

            string[] metaGuids = AssetDatabase.FindAssets(
                "t:ObjectToPrintMetaSO");

            if (metaGuids.Length == 0)
            {
                Debug.LogError("[PrintBakeBatch] No object metas found.");
                return;
            }

            ItemType[] materials =
            {
                ItemType.PLA,
                ItemType.PETG,
                ItemType.ABS,
                ItemType.TPU
            };

            int totalTested = 0;
            int totalFailed = 0;

            for (int p = 0; p < profileGuids.Length; p++)
            {
                string profilePath =
                    AssetDatabase.GUIDToAssetPath(profileGuids[p]);
                PrinterPrintProfileSO profile =
                    AssetDatabase.LoadAssetAtPath<PrinterPrintProfileSO>(
                        profilePath);

                if (profile == null || !profile.IsValid)
                {
                    totalTested++;
                    totalFailed++;
                    Debug.LogError(
                        $"[PrintBakeBatch] Invalid profile {profilePath}: " +
                        (profile != null
                            ? profile.ValidationError
                            : "missing"));
                    continue;
                }

                int tested = 0;
                int failed = 0;

                for (int m = 0; m < metaGuids.Length; m++)
                {
                    ObjectToPrintMetaSO meta =
                        AssetDatabase.LoadAssetAtPath<ObjectToPrintMetaSO>(
                            AssetDatabase.GUIDToAssetPath(metaGuids[m]));

                    if (meta == null)
                    {
                        continue;
                    }

                    for (int materialIndex = 0;
                        materialIndex < materials.Length;
                        materialIndex++)
                    {
                        for (int layer = 0; layer < 3; layer++)
                        {
                            for (int speed = 0; speed < 3; speed++)
                            {
                                for (int infill = 0; infill < 3; infill++)
                                {
                                    for (int supports = 0;
                                        supports < 2;
                                        supports++)
                                    {
                                        PrintSettings settings =
                                            new PrintSettings
                                            {
                                                Layer =
                                                    (LayerHeightPreset)layer,
                                                Speed =
                                                    (PrintSpeedPreset)speed,
                                                Infill =
                                                    (InfillPattern)infill,
                                                Supports =
                                                    (SupportsMode)supports
                                            };

                                        for (int s = 0;
                                            s < profile.ScalePoints.Count;
                                            s++)
                                        {
                                            tested++;

                                            if (!profile.TryEvaluate(
                                                    meta,
                                                    materials[materialIndex],
                                                    settings,
                                                    profile.ScalePoints[s],
                                                    out PrintEstimate estimate) ||
                                                estimate.Seconds <= 0.0f ||
                                                estimate.FilamentMeters <= 0.0f)
                                            {
                                                failed++;
                                                Debug.LogError(
                                                    $"[PrintBakeBatch] Missing " +
                                                    $"{profile.ProfileId}/" +
                                                    $"{meta.Id}/" +
                                                    $"{materials[materialIndex]}/" +
                                                    $"{settings.Layer}/" +
                                                    $"{settings.Speed}/" +
                                                    $"{settings.Infill}/" +
                                                    $"{settings.Supports}/" +
                                                    $"scale " +
                                                    $"{profile.ScalePoints[s]}.");
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                totalTested += tested;
                totalFailed += failed;

                if (failed == 0)
                {
                    Debug.Log(
                        $"[PrintBakeBatch] {profile.ProfileId}: smoke test " +
                        $"passed for {tested} cells.");
                }
                else
                {
                    Debug.LogError(
                        $"[PrintBakeBatch] {profile.ProfileId}: " +
                        $"{failed} of {tested} cells are missing.");
                }
            }

            Debug.Log(
                $"[PrintBakeBatch] Smoke test summary: " +
                $"{totalTested - totalFailed}/{totalTested} cells OK, " +
                $"{totalFailed} failure(s).");
        }

        public static void SmokeTestAll()
        {
            SmokeTestConfig();
            SmokeTest();
            SmokeTestPrinter();
        }

        public static void SmokeTestConfig()
        {
            List<PrintBakePrinterDto> printers =
                PrintBakeCli.LoadPrinters(out List<string> errors);

            if (errors.Count > 0)
            {
                Debug.LogError(
                    "[PrintBakeBatch] Config errors:\n" +
                    string.Join("\n", errors));
            }

            for (int i = 0; i < printers.Count; i++)
            {
                PrintBakePrinterDto printer = printers[i];
                int materials = printer.profiles != null
                    ? printer.profiles.Length
                    : 0;
                Debug.Log(
                    $"[PrintBakeBatch] Config {printer.id}: " +
                    $"{materials} profile(s), " +
                    $"{printer.scalePoints?.Length ?? 0} scale(s).");
            }
        }

        public static void SmokeTestPrinter()
        {
            const string prefabPath =
                "Assets/Art/3D/Prefabs/Items/FFF/Printer_model/" +
                "Prusa_MK4S/Printer/Prusa_MK4S_printer_root.prefab";

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                prefabPath);
            Printer printer = prefab != null
                ? prefab.GetComponent<Printer>()
                : null;

            if (printer == null)
            {
                Debug.LogError(
                    "[PrintBakeBatch] Could not load the printer prefab.");
                return;
            }

            if (printer.PrintProfile == null)
            {
                Debug.LogError(
                    "[PrintBakeBatch] Printer.PrintProfile is not assigned.");
                return;
            }

            if (!printer.PrintProfile.IsValid)
            {
                Debug.LogError(
                    "[PrintBakeBatch] Printer print profile is invalid: " +
                    printer.PrintProfile.ValidationError);
                return;
            }

            Debug.Log(
                $"[PrintBakeBatch] Printer profile OK: " +
                $"{printer.PrintProfile.ProfileId}, " +
                $"{printer.PrintProfile.ObjectCount} object(s), " +
                $"{printer.PrintProfile.ScaleCount} scale(s).");
        }

        private static List<ObjectToPrintMetaSO> FindMetas()
        {
            List<ObjectToPrintMetaSO> result =
                new List<ObjectToPrintMetaSO>();
            HashSet<string> seen = new HashSet<string>();

            string[] guids = AssetDatabase.FindAssets(
                "t:ObjectToPrintMetaSO");

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                ObjectToPrintMetaSO meta =
                    AssetDatabase.LoadAssetAtPath<ObjectToPrintMetaSO>(path);

                if (meta != null &&
                    meta.Prefab != null &&
                    !string.IsNullOrWhiteSpace(meta.Id) &&
                    seen.Add(meta.Id))
                {
                    result.Add(meta);
                }
            }

            return result;
        }
    }
}
