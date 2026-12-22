using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using Coursework_Master_Degree.Items.FFF.Jobs;
using Coursework_Master_Degree.ScriptableObjects.Items.Types;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;

#pragma warning disable 0649

namespace Coursework_Master_Degree.Editor.Manufacturing
{
    /// <summary>
    /// Imports the JSON written by Tools/Manufacturing/print-bake/bake.py into
    /// the runtime PrinterPrintProfileSO. The JSON is the reviewable source;
    /// the imported profile is generated data and must not be hand-edited.
    /// </summary>
    [ScriptedImporter(3, "printprofile")]
    public sealed class PrintProfileImporter : ScriptedImporter
    {
        private const int PermutationCount = 54;

        [Serializable]
        private sealed class ProfileDto
        {
            public int schemaVersion;
            public string printerId;
            public string generatedAtUtc;
            public string prusaSlicerVersion;
            public float[] layerHeightsMm;
            public float[] scalePoints;
            public string[] materials;
            public ObjectDto[] objects;
        }

        [Serializable]
        private sealed class ObjectDto
        {
            public string objectId;
            public string modelHash;
            public bool supportsRequired;
            public string source;
            public string referenceObjectId;
            public MaterialDto[] materials;
        }

        [Serializable]
        private sealed class MaterialDto
        {
            public string material;
            public EntryDto[] entries;
        }

        [Serializable]
        private sealed class EntryDto
        {
            public string layer;
            public string speed;
            public string infill;
            public string supports;
            public float[] seconds;
            public float[] filamentMeters;
            public float[] toolpathMeters;
        }

        public override void OnImportAsset(AssetImportContext ctx)
        {
            string text;

            try
            {
                text = File.ReadAllText(ctx.assetPath);
            }
            catch (Exception exception)
            {
                CreateInvalidProfile(
                    ctx,
                    $"Could not read print profile: {exception.Message}");
                return;
            }

            ProfileDto dto;

            try
            {
                dto = JsonUtility.FromJson<ProfileDto>(text);
            }
            catch (Exception exception)
            {
                CreateInvalidProfile(
                    ctx,
                    $"Could not parse print profile JSON: {exception.Message}");
                return;
            }

            if (dto == null)
            {
                CreateInvalidProfile(ctx, "Print profile JSON is empty.");
                return;
            }

            List<string> errors = new List<string>();
            ValidateHeader(dto, errors);
            ValidateObjectIdentityAndProvenance(dto, errors);

            int scaleCount = dto.scalePoints != null
                ? dto.scalePoints.Length
                : 0;

            Dictionary<string, ObjectToPrintMetaSO> metasById =
                BuildObjectMap(errors);
            List<ObjectPrintEstimate> objectEstimates =
                new List<ObjectPrintEstimate>();

            if (dto.objects == null || dto.objects.Length == 0)
            {
                errors.Add("Profile contains no objects.");
            }
            else
            {
                for (int i = 0; i < dto.objects.Length; i++)
                {
                    ObjectPrintEstimate estimate = BuildObject(
                        dto,
                        dto.objects[i],
                        metasById,
                        scaleCount,
                        errors);

                    if (estimate != null)
                    {
                        objectEstimates.Add(estimate);
                    }
                }
            }

            bool valid = errors.Count == 0;
            string validationError = valid
                ? string.Empty
                : string.Join("\n", errors);

            PrinterPrintProfileSO profile =
                ScriptableObject.CreateInstance<PrinterPrintProfileSO>();
            profile.name = Path.GetFileNameWithoutExtension(ctx.assetPath);
            profile.Configure(
                dto.schemaVersion,
                dto.printerId,
                dto.generatedAtUtc,
                dto.prusaSlicerVersion,
                dto.layerHeightsMm,
                dto.scalePoints,
                objectEstimates.ToArray(),
                valid,
                validationError);

            ctx.AddObjectToAsset("profile", profile);
            ctx.SetMainObject(profile);

            if (valid)
            {
                Debug.Log(
                    $"[PrintProfileImporter] Imported {profile.ObjectCount} " +
                    $"object(s) for {profile.ProfileId}, " +
                    $"{profile.ScaleCount} scale point(s).",
                    profile);
            }
            else
            {
                Debug.LogError(
                    $"[PrintProfileImporter] Invalid print profile " +
                    $"'{ctx.assetPath}':\n{validationError}",
                    profile);
            }
        }

        private static void ValidateHeader(
            ProfileDto dto,
            List<string> errors)
        {
            if (dto.schemaVersion != PrinterPrintProfileSO.CurrentSchemaVersion)
            {
                errors.Add(
                    $"Unsupported schema version {dto.schemaVersion}; " +
                    $"expected {PrinterPrintProfileSO.CurrentSchemaVersion}.");
            }

            if (string.IsNullOrWhiteSpace(dto.printerId))
            {
                errors.Add("Missing printerId.");
            }

            if (dto.layerHeightsMm == null ||
                dto.layerHeightsMm.Length != 3)
            {
                errors.Add("layerHeightsMm must contain Draft, Normal, Fine.");
            }
            else
            {
                for (int i = 0; i < dto.layerHeightsMm.Length; i++)
                {
                    if (dto.layerHeightsMm[i] <= 0.0001f)
                    {
                        errors.Add($"layerHeightsMm[{i}] must be positive.");
                    }
                }
            }

            if (dto.scalePoints == null || dto.scalePoints.Length < 2)
            {
                errors.Add("At least two scale points are required.");
                return;
            }

            bool hasReference = false;

            for (int i = 0; i < dto.scalePoints.Length; i++)
            {
                float scale = dto.scalePoints[i];

                if (scale <= 0.0f)
                {
                    errors.Add($"scalePoints[{i}] must be positive.");
                }

                if (i > 0 && scale <= dto.scalePoints[i - 1])
                {
                    errors.Add("scalePoints must be strictly increasing.");
                }

                if (Mathf.Abs(scale - 1.0f) <= 0.0001f)
                {
                    hasReference = true;
                }
            }

            if (!hasReference)
            {
                errors.Add("scalePoints must contain 1.0.");
            }

            if (dto.materials == null || dto.materials.Length == 0)
            {
                errors.Add("No materials are declared.");
            }
            else
            {
                HashSet<string> seenMaterials = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < dto.materials.Length; i++)
                {
                    string material = dto.materials[i];

                    if (string.IsNullOrWhiteSpace(material))
                    {
                        errors.Add($"materials[{i}] is empty.");
                    }
                    else if (!seenMaterials.Add(material))
                    {
                        errors.Add(
                            $"Material '{material}' is declared more than once.");
                    }
                }
            }
        }

        private static string NormalizeSource(string source)
        {
            return string.IsNullOrWhiteSpace(source)
                ? "full"
                : source.Trim().ToLowerInvariant();
        }

        private static void ValidateObjectIdentityAndProvenance(
            ProfileDto profile,
            List<string> errors)
        {
            if (profile.objects == null)
            {
                return;
            }

            Dictionary<string, ObjectDto> byId =
                new Dictionary<string, ObjectDto>(StringComparer.Ordinal);

            for (int i = 0; i < profile.objects.Length; i++)
            {
                ObjectDto dto = profile.objects[i];

                if (dto == null || string.IsNullOrWhiteSpace(dto.objectId))
                {
                    continue;
                }

                if (byId.ContainsKey(dto.objectId))
                {
                    errors.Add(
                        $"Object id '{dto.objectId}' is declared more than once.");
                    continue;
                }

                byId.Add(dto.objectId, dto);
            }

            for (int i = 0; i < profile.objects.Length; i++)
            {
                ObjectDto dto = profile.objects[i];

                if (dto == null || string.IsNullOrWhiteSpace(dto.objectId))
                {
                    continue;
                }

                string source = NormalizeSource(dto.source);

                if (source != "full" && source != "calibrated")
                {
                    errors.Add(
                        $"Object '{dto.objectId}' has unknown source " +
                        $"'{dto.source}'.");
                    continue;
                }

                if (source != "calibrated")
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(dto.referenceObjectId))
                {
                    errors.Add(
                        $"Calibrated object '{dto.objectId}' has no " +
                        "referenceObjectId.");
                }
                else if (string.Equals(
                        dto.referenceObjectId,
                        dto.objectId,
                        StringComparison.Ordinal))
                {
                    errors.Add(
                        $"Calibrated object '{dto.objectId}' cannot reference " +
                        "itself.");
                }
                else if (!byId.TryGetValue(
                        dto.referenceObjectId,
                        out ObjectDto reference))
                {
                    errors.Add(
                        $"Calibrated object '{dto.objectId}' references " +
                        $"missing object '{dto.referenceObjectId}'.");
                }
                else if (NormalizeSource(reference.source) != "full")
                {
                    errors.Add(
                        $"Calibrated object '{dto.objectId}' references " +
                        $"'{dto.referenceObjectId}', which is not a full " +
                        "matrix.");
                }
            }
        }

        private static Dictionary<string, ObjectToPrintMetaSO> BuildObjectMap(
            List<string> errors)
        {
            Dictionary<string, ObjectToPrintMetaSO> result =
                new Dictionary<string, ObjectToPrintMetaSO>(
                    StringComparer.Ordinal);

            string[] guids =
                AssetDatabase.FindAssets("t:ObjectToPrintMetaSO");

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                ObjectToPrintMetaSO meta =
                    AssetDatabase.LoadAssetAtPath<ObjectToPrintMetaSO>(path);

                if (meta == null || string.IsNullOrWhiteSpace(meta.Id))
                {
                    continue;
                }

                if (result.ContainsKey(meta.Id))
                {
                    errors.Add(
                        $"Duplicate ObjectToPrintMetaSO.Id '{meta.Id}' at " +
                        $"{path}.");
                    continue;
                }

                result.Add(meta.Id, meta);
            }

            return result;
        }

        private static ObjectPrintEstimate BuildObject(
            ProfileDto profile,
            ObjectDto dto,
            Dictionary<string, ObjectToPrintMetaSO> metasById,
            int scaleCount,
            List<string> errors)
        {
            if (dto == null)
            {
                errors.Add("Object entry is null.");
                return null;
            }

            ObjectPrintEstimate result = new ObjectPrintEstimate
            {
                ObjectId = dto.objectId,
                SupportsRequired = dto.supportsRequired,
                Source = NormalizeSource(dto.source),
                ReferenceObjectId = dto.referenceObjectId,
                Materials = Array.Empty<MaterialPrintEstimate>()
            };

            if (string.IsNullOrWhiteSpace(dto.objectId) ||
                !metasById.TryGetValue(dto.objectId, out result.Meta))
            {
                errors.Add(
                    $"Object '{dto.objectId}' was not found in the project.");
            }

            List<MaterialPrintEstimate> materials =
                new List<MaterialPrintEstimate>();

            if (dto.materials == null || dto.materials.Length == 0)
            {
                errors.Add($"Object '{dto.objectId}' has no materials.");
                return result;
            }

            HashSet<string> declared = new HashSet<string>(
                profile.materials ?? Array.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenMaterials = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            for (int m = 0; m < dto.materials.Length; m++)
            {
                MaterialDto materialDto = dto.materials[m];

                if (materialDto == null)
                {
                    errors.Add(
                        $"Object '{dto.objectId}' has a null material entry.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(materialDto.material) ||
                    !seenMaterials.Add(materialDto.material))
                {
                    errors.Add(
                        $"Object '{dto.objectId}' has a duplicate or empty " +
                        $"material '{materialDto.material}'.");
                    continue;
                }

                if (!declared.Contains(materialDto.material))
                {
                    errors.Add(
                        $"Object '{dto.objectId}' material " +
                        $"'{materialDto.material}' is not declared in the " +
                        $"profile header.");
                }

                if (!Enum.TryParse(
                        materialDto.material,
                        true,
                        out ItemType material) ||
                    !Enum.IsDefined(typeof(ItemType), material))
                {
                    errors.Add(
                        $"Object '{dto.objectId}' has unknown material " +
                        $"'{materialDto.material}'.");
                    continue;
                }

                MaterialPrintEstimate materialEstimate =
                    new MaterialPrintEstimate
                    {
                        Material = material,
                        Seconds = new float[PermutationCount * scaleCount],
                        FilamentMeters =
                            new float[PermutationCount * scaleCount],
                        ToolpathMeters =
                            new float[PermutationCount * scaleCount]
                    };

                bool entryCountValid = materialDto.entries != null &&
                    materialDto.entries.Length == PermutationCount;

                if (!entryCountValid)
                {
                    errors.Add(
                        $"Object '{dto.objectId}' material " +
                        $"'{materialDto.material}' must contain exactly " +
                        $"{PermutationCount} entries, found " +
                        $"{materialDto.entries?.Length ?? 0}.");
                }

                bool[] seenPermutations = new bool[PermutationCount];

                if (materialDto.entries != null)
                {
                    for (int e = 0; e < materialDto.entries.Length; e++)
                    {
                        ReadEntry(
                            dto.objectId,
                            materialDto.material,
                            materialDto.entries[e],
                            materialEstimate,
                            scaleCount,
                            seenPermutations,
                            errors);
                    }
                }

                if (entryCountValid)
                {
                    for (int slot = 0; slot < PermutationCount; slot++)
                    {
                        if (!seenPermutations[slot])
                        {
                            errors.Add(
                                $"Object '{dto.objectId}' material " +
                                $"'{materialDto.material}' is missing " +
                                $"permutation slot {slot}.");
                        }
                    }
                }

                materials.Add(materialEstimate);
            }

            if (profile.materials == null)
            {
                errors.Add("Profile materials are not declared.");
                result.Materials = materials.ToArray();
                return result;
            }

            for (int i = 0; i < profile.materials.Length; i++)
            {
                string materialName = profile.materials[i];

                if (!materials.Exists(
                        entry => string.Equals(
                            entry.Material.ToString(),
                            materialName,
                            StringComparison.OrdinalIgnoreCase)))
                {
                    errors.Add(
                        $"Object '{dto.objectId}' is missing baked material " +
                        $"'{materialName}'.");
                }
            }

            result.Materials = materials.ToArray();
            return result;
        }

        private static void ReadEntry(
            string objectId,
            string materialName,
            EntryDto dto,
            MaterialPrintEstimate target,
            int scaleCount,
            bool[] seenPermutations,
            List<string> errors)
        {
            if (dto == null)
            {
                errors.Add(
                    $"Object '{objectId}' material '{materialName}' has a " +
                    $"null permutation entry.");
                return;
            }

            if (!Enum.TryParse(dto.layer, true, out LayerHeightPreset layer) ||
                !Enum.IsDefined(typeof(LayerHeightPreset), layer) ||
                !Enum.TryParse(dto.speed, true, out PrintSpeedPreset speed) ||
                !Enum.IsDefined(typeof(PrintSpeedPreset), speed) ||
                !Enum.TryParse(dto.infill, true, out InfillPattern infill) ||
                !Enum.IsDefined(typeof(InfillPattern), infill) ||
                !Enum.TryParse(dto.supports, true, out SupportsMode supports) ||
                !Enum.IsDefined(typeof(SupportsMode), supports))
            {
                errors.Add(
                    $"Object '{objectId}' material '{materialName}' has an " +
                    $"invalid permutation key: {dto.layer}/{dto.speed}/" +
                    $"{dto.infill}/{dto.supports}.");
                return;
            }

            if (dto.seconds == null ||
                dto.seconds.Length != scaleCount ||
                dto.filamentMeters == null ||
                dto.filamentMeters.Length != scaleCount ||
                dto.toolpathMeters == null ||
                dto.toolpathMeters.Length != scaleCount)
            {
                errors.Add(
                    $"Object '{objectId}' material '{materialName}' entry " +
                    $"{dto.layer}/{dto.speed}/{dto.infill}/{dto.supports} " +
                    $"must have {scaleCount} scale values (seconds, " +
                    $"filamentMeters, toolpathMeters).");
                return;
            }

            PrintSettings settings = new PrintSettings
            {
                Layer = layer,
                Speed = speed,
                Infill = infill,
                Supports = supports
            };

            if (seenPermutations[settings.Index])
            {
                errors.Add(
                    $"Object '{objectId}' material '{materialName}' has " +
                    $"duplicate permutation {dto.layer}/{dto.speed}/" +
                    $"{dto.infill}/{dto.supports}.");
                return;
            }

            seenPermutations[settings.Index] = true;

            int baseIndex = settings.Index * scaleCount;

            for (int i = 0; i < scaleCount; i++)
            {
                float seconds = dto.seconds[i];
                float meters = dto.filamentMeters[i];
                float toolpathMeters = dto.toolpathMeters[i];

                if (seconds <= 0.0f ||
                    meters <= 0.0f ||
                    toolpathMeters <= 0.0f)
                {
                    errors.Add(
                        $"Object '{objectId}' material '{materialName}' " +
                        $"entry {dto.layer}/{dto.speed}/{dto.infill}/" +
                        $"{dto.supports} has non-positive values at scale " +
                        $"index {i}.");
                    continue;
                }

                target.Seconds[baseIndex + i] = seconds;
                target.FilamentMeters[baseIndex + i] = meters;
                target.ToolpathMeters[baseIndex + i] = toolpathMeters;
            }
        }

        private static void CreateInvalidProfile(
            AssetImportContext ctx,
            string error)
        {
            PrinterPrintProfileSO profile =
                ScriptableObject.CreateInstance<PrinterPrintProfileSO>();
            profile.name = Path.GetFileNameWithoutExtension(ctx.assetPath);
            profile.Configure(
                PrinterPrintProfileSO.CurrentSchemaVersion,
                string.Empty,
                string.Empty,
                string.Empty,
                Array.Empty<float>(),
                Array.Empty<float>(),
                Array.Empty<ObjectPrintEstimate>(),
                false,
                error);

            ctx.AddObjectToAsset("profile", profile);
            ctx.SetMainObject(profile);
            Debug.LogError(
                $"[PrintProfileImporter] Invalid print profile " +
                $"'{ctx.assetPath}': {error}",
                profile);
        }
    }
}
