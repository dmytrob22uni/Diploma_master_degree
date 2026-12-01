using System;
using System.Collections.Generic;
using UnityEngine;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;

namespace Coursework_Master_Degree.Items.FFF.Jobs
{
    /// <summary>
    /// Generated, read-only print data for one printer model. The asset is
    /// produced by the Print Estimate Baker pipeline and must not be edited by
    /// hand. Runtime only performs categorical lookup plus scale interpolation.
    /// </summary>
    public sealed class PrinterPrintProfileSO : ScriptableObject
    {
        public const int CurrentSchemaVersion = 2;

        [SerializeField] private int schemaVersion;
        [SerializeField] private string profileId;
        [SerializeField] private string generatedAtUtc;
        [SerializeField] private string prusaSlicerVersion;
        [SerializeField] private float[] layerHeightsMm = Array.Empty<float>();
        [SerializeField] private float[] scalePoints = Array.Empty<float>();
        [SerializeField] private ObjectPrintEstimate[] objects =
            Array.Empty<ObjectPrintEstimate>();
        [SerializeField] private bool valid;
        [SerializeField] private string validationError;

        private Dictionary<ObjectToPrintMetaSO, ObjectPrintEstimate> lookup;

        public int SchemaVersion => schemaVersion;

        public string ProfileId => profileId;

        public string GeneratedAtUtc => generatedAtUtc;

        public string PrusaSlicerVersion => prusaSlicerVersion;

        public bool IsValid => valid;

        public string ValidationError => validationError;

        public int ScaleCount => scalePoints != null ? scalePoints.Length : 0;

        public IReadOnlyList<float> ScalePoints =>
            scalePoints ?? Array.Empty<float>();

        public int ObjectCount => objects != null ? objects.Length : 0;

        public IReadOnlyList<ObjectPrintEstimate> Objects =>
            objects ?? Array.Empty<ObjectPrintEstimate>();

        public float LayerHeightMillimeters(LayerHeightPreset preset)
        {
            int index = (int)preset;

            if (layerHeightsMm != null &&
                index >= 0 &&
                index < layerHeightsMm.Length &&
                layerHeightsMm[index] > 0.0001f)
            {
                return layerHeightsMm[index];
            }

            switch (preset)
            {
                case LayerHeightPreset.Draft:
                    return 0.28f;
                case LayerHeightPreset.Fine:
                    return 0.12f;
                default:
                    return 0.20f;
            }
        }

        public bool TryGetSupportsRequired(
            ObjectToPrintMetaSO meta,
            out bool supportsRequired)
        {
            supportsRequired = false;

            if (!valid || meta == null)
            {
                return false;
            }

            EnsureLookup();

            if (!lookup.TryGetValue(meta, out ObjectPrintEstimate estimate))
            {
                return false;
            }

            supportsRequired = estimate.SupportsRequired;
            return true;
        }

        public bool TryEvaluate(
            ObjectToPrintMetaSO meta,
            ItemType material,
            in PrintSettings settings,
            float uniformScale,
            out PrintEstimate estimate)
        {
            estimate = default;

            if (!valid ||
                meta == null ||
                scalePoints == null ||
                scalePoints.Length < 2)
            {
                return false;
            }

            EnsureLookup();

            if (!lookup.TryGetValue(meta, out ObjectPrintEstimate objectEstimate) ||
                !objectEstimate.TryGetMaterial(material, out MaterialPrintEstimate materialEstimate))
            {
                return false;
            }

            int scaleCount = scalePoints.Length;
            int baseIndex = settings.Index * scaleCount;

            if (!HasRange(materialEstimate.Seconds, baseIndex, scaleCount) ||
                !HasRange(materialEstimate.FilamentMeters, baseIndex, scaleCount) ||
                !HasRange(materialEstimate.ToolpathMeters, baseIndex, scaleCount))
            {
                return false;
            }

            if (!PrintEstimateScale.TrySample(
                    scalePoints,
                    materialEstimate.Seconds,
                    baseIndex,
                    scaleCount,
                    uniformScale,
                    out float seconds) ||
                !PrintEstimateScale.TrySample(
                    scalePoints,
                    materialEstimate.FilamentMeters,
                    baseIndex,
                    scaleCount,
                    uniformScale,
                    out float filamentMeters) ||
                !PrintEstimateScale.TrySample(
                    scalePoints,
                    materialEstimate.ToolpathMeters,
                    baseIndex,
                    scaleCount,
                    uniformScale,
                    out float toolpathMeters))
            {
                return false;
            }

            estimate = new PrintEstimate(
                seconds,
                filamentMeters,
                toolpathMeters,
                objectEstimate.SupportsRequired);

            return true;
        }

        public bool TryGetMaterialData(
            ObjectToPrintMetaSO meta,
            ItemType material,
            out MaterialPrintEstimate estimate)
        {
            estimate = null;

            if (!valid || meta == null)
            {
                return false;
            }

            EnsureLookup();

            return lookup.TryGetValue(meta, out ObjectPrintEstimate objectEstimate) &&
                objectEstimate.TryGetMaterial(material, out estimate);
        }

        private void EnsureLookup()
        {
            if (lookup != null)
            {
                return;
            }

            lookup = new Dictionary<ObjectToPrintMetaSO, ObjectPrintEstimate>();

            if (objects == null)
            {
                return;
            }

            for (int i = 0; i < objects.Length; i++)
            {
                ObjectPrintEstimate entry = objects[i];

                if (entry?.Meta != null && !lookup.ContainsKey(entry.Meta))
                {
                    lookup.Add(entry.Meta, entry);
                }
            }
        }

        private static bool HasRange(float[] values, int offset, int count)
        {
            return values != null &&
                offset >= 0 &&
                count > 0 &&
                offset + count <= values.Length;
        }

        private void OnEnable()
        {
            lookup = null;

            if (objects == null)
            {
                return;
            }

            for (int i = 0; i < objects.Length; i++)
            {
                objects[i]?.ResetMaterialLookup();
            }
        }

#if UNITY_EDITOR
        /// <summary>
        /// Called by the scripted importer after validation. Generated data is
        /// intentionally not editable through the inspector.
        /// </summary>
        public void Configure(
            int schemaVersion,
            string profileId,
            string generatedAtUtc,
            string prusaSlicerVersion,
            float[] layerHeightsMm,
            float[] scalePoints,
            ObjectPrintEstimate[] objects,
            bool valid,
            string validationError)
        {
            this.schemaVersion = schemaVersion;
            this.profileId = profileId;
            this.generatedAtUtc = generatedAtUtc;
            this.prusaSlicerVersion = prusaSlicerVersion;
            this.layerHeightsMm = layerHeightsMm ?? Array.Empty<float>();
            this.scalePoints = scalePoints ?? Array.Empty<float>();
            this.objects = objects ?? Array.Empty<ObjectPrintEstimate>();
            this.valid = valid;
            this.validationError = validationError;

            lookup = null;

            for (int i = 0; i < this.objects.Length; i++)
            {
                this.objects[i]?.ResetMaterialLookup();
            }
        }
#endif
    }

    [Serializable]
    public sealed class ObjectPrintEstimate
    {
        public ObjectToPrintMetaSO Meta;
        public string ObjectId;
        public bool SupportsRequired;
        public string Source = "full";
        public string ReferenceObjectId;
        public MaterialPrintEstimate[] Materials;

        public bool IsDerived =>
            string.Equals(Source, "calibrated", StringComparison.OrdinalIgnoreCase);

        [NonSerialized]
        private Dictionary<ItemType, MaterialPrintEstimate> materialLookup;

        public bool TryGetMaterial(
            ItemType material,
            out MaterialPrintEstimate estimate)
        {
            estimate = null;

            if (Materials == null || Materials.Length == 0)
            {
                return false;
            }

            if (materialLookup == null)
            {
                materialLookup =
                    new Dictionary<ItemType, MaterialPrintEstimate>();

                for (int i = 0; i < Materials.Length; i++)
                {
                    MaterialPrintEstimate entry = Materials[i];

                    if (entry != null && !materialLookup.ContainsKey(entry.Material))
                    {
                        materialLookup.Add(entry.Material, entry);
                    }
                }
            }

            return materialLookup.TryGetValue(material, out estimate);
        }

        public void ResetMaterialLookup()
        {
            materialLookup = null;
        }
    }

    [Serializable]
    public sealed class MaterialPrintEstimate
    {
        public ItemType Material;

        /// <summary>54 permutations × scale sample count.</summary>
        public float[] Seconds = Array.Empty<float>();

        /// <summary>54 permutations × scale sample count.</summary>
        public float[] FilamentMeters = Array.Empty<float>();

        /// <summary>
        /// XYZ distance travelled by the object print moves, in metres.
        /// Runtime average head speed = ToolpathMeters / Seconds.
        /// </summary>
        public float[] ToolpathMeters = Array.Empty<float>();
    }
}
