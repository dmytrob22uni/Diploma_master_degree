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

        /// <summary>
        /// Exports one reference object. PRINT_BAKE_OBJECT_ID selects it
        /// explicitly; otherwise the selected printer config's
        /// referenceObjectId is used (PRINT_BAKE_PRINTER picks the printer).
        /// PRINT_BAKE_WORK_DIR chooses the output directory.
        /// </summary>
        public static void ExportReferenceObject()
        {
            string objectId = Environment.GetEnvironmentVariable(
                "PRINT_BAKE_OBJECT_ID");

            if (string.IsNullOrWhiteSpace(objectId))
            {
                string printerId = Environment.GetEnvironmentVariable(
                    "PRINT_BAKE_PRINTER");
                List<PrintBakePrinterDto> printers =
                    PrintBakeCli.LoadPrinters(out List<string> errors);

                for (int i = 0; i < printers.Count; i++)
                {
                    PrintBakePrinterDto printer = printers[i];

                    if (!string.IsNullOrWhiteSpace(printerId) &&
                        !string.Equals(
                            printer.id,
                            printerId,
                            StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(
                            printer.referenceObjectId))
                    {
                        objectId = printer.referenceObjectId;
                        break;
                    }
                }

                if (string.IsNullOrWhiteSpace(objectId))
                {
                    throw new InvalidOperationException(
                        "No referenceObjectId is configured for the " +
                        "selected printer; set PRINT_BAKE_OBJECT_ID.");
                }
            }

            List<ObjectToPrintMetaSO> metas = FindMetas();
            metas.RemoveAll(meta => meta.Id != objectId);

            if (metas.Count == 0)
            {
                throw new InvalidOperationException(
                    $"Reference object '{objectId}' has no printable meta.");
            }

            string workDirectory = Environment.GetEnvironmentVariable(
                "PRINT_BAKE_WORK_DIR");

            if (string.IsNullOrWhiteSpace(workDirectory))
            {
                workDirectory = Path.Combine(
                    Path.GetTempPath(),
                    "DiplomaPrintBake",
                    "reference");
            }

            PrintBakeManifest manifest = PrintModelExporter.Export(
                metas,
                workDirectory);

            string manifestPath = Path.Combine(
                workDirectory,
                "manifest.json");
            PrintModelExporter.WriteManifest(manifest, manifestPath);

            Debug.Log(
                $"[PrintBakeBatch] Exported reference {objectId} to " +
                $"{workDirectory}. Manifest: {manifestPath}");
        }

        public static void ValidateProfiles()
        {
            string[] guids = AssetDatabase.FindAssets(
                "t:PrinterPrintProfileSO");

            if (guids.Length == 0)
            {
                string missing =
                    "[PrintBakeBatch] No PrinterPrintProfileSO assets found.";
                Debug.LogError(missing);
                throw new InvalidOperationException(missing);
            }

            int invalid = 0;

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                PrinterPrintProfileSO profile =
                    AssetDatabase.LoadAssetAtPath<PrinterPrintProfileSO>(path);

                if (profile == null)
                {
                    invalid++;
                    Debug.LogError(
                        $"[PrintBakeBatch] {path}: could not load profile.");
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
                    invalid++;
                    Debug.LogError(
                        $"[PrintBakeBatch] {path}: invalid\n" +
                        profile.ValidationError);
                }
            }

            if (invalid > 0)
            {
                string message =
                    $"[PrintBakeBatch] {invalid} of {guids.Length} profile " +
                    "asset(s) are invalid.";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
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
                string message =
                    "[PrintBakeBatch] No print profiles found.";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }

            string[] metaGuids = AssetDatabase.FindAssets(
                "t:ObjectToPrintMetaSO");

            if (metaGuids.Length == 0)
            {
                string message =
                    "[PrintBakeBatch] No object metas found.";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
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
                                                estimate.FilamentMeters <= 0.0f ||
                                                estimate.ToolpathMeters <= 0.0f)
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

            string summary =
                $"[PrintBakeBatch] Smoke test summary: " +
                $"{totalTested - totalFailed}/{totalTested} cells OK, " +
                $"{totalFailed} failure(s).";
            Debug.Log(summary);

            if (totalFailed > 0 || totalTested == 0)
            {
                Debug.LogError(summary);
                throw new InvalidOperationException(summary);
            }
        }

        public static void SmokeTestAll()
        {
            SmokeTestConfig();
            SmokeTest();
            SmokeTestPrinter();
            ValidateSpeedOrdering();
        }

        /// <summary>
        /// Flags baked cells where the SPEED presets do not produce the
        /// expected ordering: Slow should be slower than Normal, and Fast
        /// should be meaningfully faster than Normal. This is an authoring
        /// check, not a runtime rule.
        /// </summary>
        public static void ValidateSpeedOrdering()
        {
            string[] profileGuids = AssetDatabase.FindAssets(
                "t:PrinterPrintProfileSO");

            if (profileGuids.Length == 0)
            {
                string message =
                    "[PrintBakeBatch] No print profiles found for speed " +
                    "ordering validation.";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }

            int slowAnomalies = 0;
            int fastAnomalies = 0;
            int checkedCells = 0;

            for (int p = 0; p < profileGuids.Length; p++)
            {
                string profilePath =
                    AssetDatabase.GUIDToAssetPath(profileGuids[p]);
                PrinterPrintProfileSO profile =
                    AssetDatabase.LoadAssetAtPath<PrinterPrintProfileSO>(
                        profilePath);

                if (profile == null || !profile.IsValid)
                {
                    continue;
                }

                for (int o = 0; o < profile.Objects.Count; o++)
                {
                    ObjectPrintEstimate obj = profile.Objects[o];

                    if (obj?.Meta == null || obj.Materials == null)
                    {
                        continue;
                    }

                    for (int m = 0; m < obj.Materials.Length; m++)
                    {
                        MaterialPrintEstimate material = obj.Materials[m];

                        if (material == null)
                        {
                            continue;
                        }

                        for (int layer = 0; layer < 3; layer++)
                        {
                            for (int infill = 0; infill < 3; infill++)
                            {
                                for (int supports = 0; supports < 2; supports++)
                                {
                                    for (int s = 0;
                                        s < profile.ScalePoints.Count;
                                        s++)
                                    {
                                        float scale = profile.ScalePoints[s];

                                        if (!TrySpeedEstimate(
                                                profile,
                                                obj,
                                                material,
                                                (LayerHeightPreset)layer,
                                                PrintSpeedPreset.Slow,
                                                (InfillPattern)infill,
                                                (SupportsMode)supports,
                                                scale,
                                                out PrintEstimate slow) ||
                                            !TrySpeedEstimate(
                                                profile,
                                                obj,
                                                material,
                                                (LayerHeightPreset)layer,
                                                PrintSpeedPreset.Normal,
                                                (InfillPattern)infill,
                                                (SupportsMode)supports,
                                                scale,
                                                out PrintEstimate normal) ||
                                            !TrySpeedEstimate(
                                                profile,
                                                obj,
                                                material,
                                                (LayerHeightPreset)layer,
                                                PrintSpeedPreset.Fast,
                                                (InfillPattern)infill,
                                                (SupportsMode)supports,
                                                scale,
                                                out PrintEstimate fast))
                                        {
                                            continue;
                                        }

                                        checkedCells++;

                                        // Small objects are dominated by
                                        // fixed travel/overhead, so require a
                                        // meaningful inversion rather than a
                                        // few percent of slicer noise at
                                        // scale 0.25.
                                        if (slow.Seconds <
                                            normal.Seconds * 0.98f)
                                        {
                                            slowAnomalies++;
                                            Debug.LogWarning(
                                                $"[PrintBakeBatch] Slow is " +
                                                $"not slower: {profile.ProfileId}/" +
                                                $"{obj.ObjectId}/" +
                                                $"{material.Material}/" +
                                                $"{(LayerHeightPreset)layer}/" +
                                                $"{(InfillPattern)infill}/" +
                                                $"{(SupportsMode)supports}/" +
                                                $"scale {scale:0.###} " +
                                                $"(slow {slow.Seconds:0}s, " +
                                                $"normal {normal.Seconds:0}s).",
                                                profile);
                                        }

                                        if (fast.Seconds >=
                                            normal.Seconds * 0.995f)
                                        {
                                            fastAnomalies++;
                                            Debug.LogWarning(
                                                $"[PrintBakeBatch] Fast is " +
                                                $"not faster: " +
                                                $"{profile.ProfileId}/" +
                                                $"{obj.ObjectId}/" +
                                                $"{material.Material}/" +
                                                $"{(LayerHeightPreset)layer}/" +
                                                $"{(InfillPattern)infill}/" +
                                                $"{(SupportsMode)supports}/" +
                                                $"scale {scale:0.###} " +
                                                $"(normal {normal.Seconds:0}s, " +
                                                $"fast {fast.Seconds:0}s).",
                                                profile);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            string summary =
                $"[PrintBakeBatch] Speed ordering check: {checkedCells} " +
                $"cells, {slowAnomalies} Slow anomaly(s), " +
                $"{fastAnomalies} Fast anomaly(s).";
            Debug.Log(summary);

            // Ordering anomalies are warnings: tiny objects are dominated by
            // fixed travel overhead and can legitimately invert a few percent.
            // Zero checked cells means the profile data itself is unusable.
            if (checkedCells == 0)
            {
                Debug.LogError(summary);
                throw new InvalidOperationException(
                    "[PrintBakeBatch] Speed ordering check found no valid " +
                    "profile cells to test.");
            }
        }

        private static bool TrySpeedEstimate(
            PrinterPrintProfileSO profile,
            ObjectPrintEstimate obj,
            MaterialPrintEstimate material,
            LayerHeightPreset layer,
            PrintSpeedPreset speed,
            InfillPattern infill,
            SupportsMode supports,
            float scale,
            out PrintEstimate estimate)
        {
            PrintSettings settings = new PrintSettings
            {
                Layer = layer,
                Speed = speed,
                Infill = infill,
                Supports = supports
            };

            return profile.TryEvaluate(
                obj.Meta,
                material.Material,
                settings,
                scale,
                out estimate);
        }

        public static void SmokeTestConfig()
        {
            List<PrintBakePrinterDto> printers =
                PrintBakeCli.LoadPrinters(out List<string> errors);

            if (errors.Count > 0)
            {
                string message =
                    "[PrintBakeBatch] Config errors:\n" +
                    string.Join("\n", errors);
                Debug.LogError(message);
                throw new InvalidOperationException(message);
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
            string[] prefabGuids = AssetDatabase.FindAssets("t:Prefab");
            int tested = 0;
            int failed = 0;

            for (int i = 0; i < prefabGuids.Length; i++)
            {
                string prefabPath =
                    AssetDatabase.GUIDToAssetPath(prefabGuids[i]);
                GameObject prefab =
                    AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Printer printer = prefab != null
                    ? prefab.GetComponentInChildren<Printer>(true)
                    : null;

                if (printer == null)
                {
                    continue;
                }

                tested++;

                if (printer.PrintProfile == null)
                {
                    failed++;
                    Debug.LogError(
                        $"[PrintBakeBatch] {prefabPath}: " +
                        "Printer.PrintProfile is not assigned.");
                    continue;
                }

                if (!printer.PrintProfile.IsValid)
                {
                    failed++;
                    Debug.LogError(
                        $"[PrintBakeBatch] {prefabPath}: printer print " +
                        "profile is invalid: " +
                        printer.PrintProfile.ValidationError);
                    continue;
                }

                Debug.Log(
                    $"[PrintBakeBatch] {prefabPath}: printer profile OK, " +
                    $"{printer.PrintProfile.ProfileId}, " +
                    $"{printer.PrintProfile.ObjectCount} object(s), " +
                    $"{printer.PrintProfile.ScaleCount} scale(s).");
            }

            if (tested == 0)
            {
                string message =
                    "[PrintBakeBatch] No prefab with a Printer component " +
                    "was found.";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }

            if (failed > 0)
            {
                string message =
                    $"[PrintBakeBatch] Printer prefab smoke test failed " +
                    $"for {failed} of {tested} prefab(s).";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }

            Debug.Log(
                $"[PrintBakeBatch] Printer prefab smoke test passed " +
                $"for {tested} prefab(s).");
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
