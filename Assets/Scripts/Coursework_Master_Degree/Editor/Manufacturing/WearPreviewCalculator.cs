using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.Items.FFF.Jobs;
using Coursework_Master_Degree.Items.FFF.Spool;
using Coursework_Master_Degree.Items.Wear;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;
using Coursework_Master_Degree.ScriptableObjects.Items.Wear;

namespace Coursework_Master_Degree.Editor.Manufacturing
{
    /// <summary>
    /// Pure preview math used by the calibration window. It builds the same
    /// sample/context pair the printer builds at runtime, so the preview and
    /// play mode cannot drift apart.
    /// </summary>
    internal static class WearPreviewCalculator
    {
        private static readonly Dictionary<ItemType, MaterialValues> cache =
            new Dictionary<ItemType, MaterialValues>();

        private struct MaterialValues
        {
            public float Hardness;
            public float Abrasiveness;
        }

        public static WearSample CreateSample(
            WearReference reference,
            in PrintEstimate estimate,
            ItemType material,
            float fanRpm,
            float fumesDensity,
            bool isEnclosurePart)
        {
            FilamentMaterialDefaults.Targets(
                material,
                null,
                out float nozzle,
                out float bed,
                out float chamber);

            if (!TryGetMaterialValues(
                    material,
                    out float hardness,
                    out float abrasiveness))
            {
                hardness = reference.MaterialHardness;
                abrasiveness = reference.MaterialAbrasiveness;
            }

            float printSeconds = Mathf.Max(0.0f, estimate.Seconds);

            return new WearSample
            {
                DeltaTime = printSeconds +
                    Mathf.Max(0.0f, reference.HeatCoolSeconds),
                PrintingSeconds = printSeconds,
                FilamentMeters = Mathf.Max(0.0f, estimate.FilamentMeters),
                AxisKilometers = printSeconds *
                    Mathf.Max(0.0f, reference.AxisTravelMetersPerSecond) /
                    1000.0f,
                NozzleTemperature = nozzle,
                BedTemperature = bed,
                ChamberTemperature = chamber,
                MaterialHardness = hardness,
                MaterialAbrasiveness = abrasiveness,
                FanRPM = Mathf.Max(0.0f, fanRpm),
                FumesDensity = Mathf.Max(0.0f, fumesDensity),
                CompletedUses = 1.0f,
                IsEnclosurePart = isEnclosurePart,
            };
        }

        public static float PrintsUntilWorn(
            ItemWearLogicSO logic,
            in WearSample sample,
            WearContext context)
        {
            if (logic == null || !logic.UsesLifetime)
            {
                return float.PositiveInfinity;
            }

            float loss = logic.CalculateWear(sample, context);

            return loss > 0.0001f
                ? 100.0f / loss
                : float.PositiveInfinity;
        }

        public static string FormatPrints(float prints)
        {
            if (float.IsInfinity(prints) || float.IsNaN(prints))
            {
                return "—";
            }

            return prints.ToString("0.0");
        }

        public static bool TryGetMaterialValues(
            ItemType material,
            out float hardness,
            out float abrasiveness)
        {
            if (cache.TryGetValue(material, out MaterialValues values))
            {
                hardness = values.Hardness;
                abrasiveness = values.Abrasiveness;
                return true;
            }

            string[] guids = AssetDatabase.FindAssets(
                "t:Prefab",
                new[] { "Assets/Art/3D/Prefabs/Items" });

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                GameObject prefab =
                    AssetDatabase.LoadAssetAtPath<GameObject>(path);

                if (prefab == null)
                {
                    continue;
                }

                ItemFFFSpoolDataHolder spool =
                    prefab.GetComponentInChildren<ItemFFFSpoolDataHolder>(
                        true);

                if (spool == null || spool.MaterialType != material)
                {
                    continue;
                }

                values = new MaterialValues
                {
                    Hardness = spool.MaterialHardness,
                    Abrasiveness = spool.MaterialAbrasiveness,
                };
                cache[material] = values;
                hardness = values.Hardness;
                abrasiveness = values.Abrasiveness;
                return true;
            }

            hardness = 0.0f;
            abrasiveness = 0.0f;
            return false;
        }

        public static void ClearCache()
        {
            cache.Clear();
        }
    }
}
