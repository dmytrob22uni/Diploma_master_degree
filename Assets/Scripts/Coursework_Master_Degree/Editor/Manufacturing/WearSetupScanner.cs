using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Coursework_Master_Degree.Items;
using Coursework_Master_Degree.Items.Wear;
using Coursework_Master_Degree.ScriptableObjects.Items.Wear;

namespace Coursework_Master_Degree.Editor.Manufacturing
{
    internal sealed class WearSetupEntry
    {
        public ItemWearLogicSO Logic;
        public string AssetPath;
        public string PartName;
        public string PrefabPath;
        public int PrefabReferenceCount;
        public bool IsEnclosurePart;
        public float TargetLifetime;
        public bool Apply;
        public string Note;

        public bool IsPrinterPart
        {
            get
            {
                if (string.IsNullOrEmpty(PrefabPath))
                {
                    return true;
                }

                return PrefabPath.IndexOf(
                           "/Printer_model/",
                           StringComparison.OrdinalIgnoreCase) >= 0 ||
                       PrefabPath.IndexOf(
                           "/Printer/",
                           StringComparison.OrdinalIgnoreCase) >= 0 ||
                       PrefabPath.IndexOf(
                           "/Enclosure/",
                           StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }
    }

    /// <summary>
    /// Editor-only scan that maps wear logic assets to the prefabs that
    /// actually use them. Logic assets with zero references are the orphans
    /// the calibration window reports.
    /// </summary>
    internal static class WearSetupScanner
    {
        private const string PrefabSearchRoot = "Assets/Art/3D/Prefabs/Items";

        public static List<WearSetupEntry> Scan()
        {
            Dictionary<ItemWearLogicSO, WearSetupEntry> byLogic =
                new Dictionary<ItemWearLogicSO, WearSetupEntry>();
            List<WearSetupEntry> results = new List<WearSetupEntry>();

            string[] logicGuids = AssetDatabase.FindAssets(
                "t:ItemWearLogicSO");

            if (logicGuids.Length == 0)
            {
                logicGuids = AssetDatabase.FindAssets("t:ScriptableObject");
            }

            for (int i = 0; i < logicGuids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(logicGuids[i]);
                ItemWearLogicSO logic =
                    AssetDatabase.LoadAssetAtPath<ItemWearLogicSO>(path);

                if (logic == null)
                {
                    continue;
                }

                byLogic[logic] = new WearSetupEntry
                {
                    Logic = logic,
                    AssetPath = path,
                    PartName = null,
                    TargetLifetime = logic.ExpectedLifetime,
                };
            }

            string[] prefabGuids = AssetDatabase.FindAssets(
                "t:Prefab",
                new[] { PrefabSearchRoot });

            for (int i = 0; i < prefabGuids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(prefabGuids[i]);
                GameObject prefab =
                    AssetDatabase.LoadAssetAtPath<GameObject>(path);

                if (prefab == null)
                {
                    continue;
                }

                ItemWearState[] states =
                    prefab.GetComponentsInChildren<ItemWearState>(true);

                if (states.Length == 0)
                {
                    continue;
                }

                bool isEnclosurePart = path.IndexOf(
                    "/Enclosure/",
                    StringComparison.OrdinalIgnoreCase) >= 0;

                if (states.Length > 1)
                {
                    Debug.LogWarning(
                        $"[WearSetupScanner] {path} has {states.Length} " +
                        "ItemWearState components. One logic per part is the " +
                        "supported setup; add a composite logic if these " +
                        "must combine.",
                        prefab);
                }

                for (int s = 0; s < states.Length; s++)
                {
                    ItemWearState state = states[s];

                    if (state == null)
                    {
                        continue;
                    }

                    ItemWearLogicSO logic = state.ItemWearLogicSO;

                    if (logic == null)
                    {
                        results.Add(new WearSetupEntry
                        {
                            PartName = prefab.name,
                            PrefabPath = path,
                            PrefabReferenceCount = 1,
                            Note = "ItemWearState has no wear logic assigned.",
                        });
                        continue;
                    }

                    if (!byLogic.TryGetValue(logic, out WearSetupEntry entry))
                    {
                        entry = new WearSetupEntry
                        {
                            Logic = logic,
                            AssetPath = AssetDatabase.GetAssetPath(logic),
                            TargetLifetime = logic.ExpectedLifetime,
                        };
                        byLogic[logic] = entry;
                    }

                    entry.PrefabReferenceCount++;
                    entry.PrefabPath = path;
                    entry.IsEnclosurePart |= isEnclosurePart;

                    ItemDataHolder item =
                        state.GetComponentInParent<ItemDataHolder>();

                    if (item != null &&
                        item.ItemMetaData != null &&
                        !string.IsNullOrWhiteSpace(item.ItemMetaData.Name))
                    {
                        entry.PartName = item.ItemMetaData.Name;
                    }
                }
            }

            foreach (WearSetupEntry entry in byLogic.Values)
            {
                if (string.IsNullOrEmpty(entry.PartName))
                {
                    entry.PartName = FriendlyLogicName(
                        entry.Logic != null
                            ? entry.Logic.name
                            : entry.AssetPath);
                }

                if (entry.PrefabReferenceCount == 0 &&
                    entry.Logic != null &&
                    !(entry.Logic is ItemWearLogicFilamentSO))
                {
                    entry.Note =
                        "Not referenced by any prefab in the scanned item " +
                        "folders (orphan asset).";
                }

                results.Add(entry);
            }

            results.Sort((a, b) =>
            {
                int name = string.Compare(
                    a.PartName,
                    b.PartName,
                    StringComparison.OrdinalIgnoreCase);

                if (name != 0)
                {
                    return name;
                }

                return string.Compare(
                    a.AssetPath,
                    b.AssetPath,
                    StringComparison.OrdinalIgnoreCase);
            });

            return results;
        }

        private static string FriendlyLogicName(string assetName)
        {
            if (string.IsNullOrEmpty(assetName))
            {
                return "Wear logic";
            }

            int suffix = assetName.IndexOf(
                "_wear_logic",
                StringComparison.OrdinalIgnoreCase);

            if (suffix > 0)
            {
                assetName = assetName.Substring(0, suffix);
            }

            string[] prefixes =
            {
                "Prusa_MK4S_",
                "PrusaMK4S_",
                "printer_",
                "enclosure_",
            };

            for (int i = 0; i < prefixes.Length; i++)
            {
                if (assetName.StartsWith(
                        prefixes[i],
                        StringComparison.OrdinalIgnoreCase))
                {
                    assetName = assetName.Substring(prefixes[i].Length);
                }
            }

            return assetName.Replace('_', ' ');
        }
    }
}
