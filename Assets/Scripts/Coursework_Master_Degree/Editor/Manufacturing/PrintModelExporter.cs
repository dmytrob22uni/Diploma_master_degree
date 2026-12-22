using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint;

namespace Coursework_Master_Degree.Editor.Manufacturing
{
    [Serializable]
    public sealed class PrintBakeManifest
    {
        public string generatedAtUtc;
        public string unityVersion;
        public PrintBakeObject[] objects = Array.Empty<PrintBakeObject>();
    }

    [Serializable]
    public sealed class PrintBakeObject
    {
        public string objectId;
        public string name;
        public string stlPath;
        public string hash;
        public float[] sizeMeters = Array.Empty<float>();
        public float volumeCubicMeters;
        public float surfaceAreaSquareMeters;
        public float overhangPercent;
    }

    /// <summary>
    /// Exports printable prefabs to binary STL for the external PrusaSlicer
    /// bake. Unity is the authoritative FBX importer, so this avoids a second
    /// mesh pipeline in Python. The work directory is disposable.
    /// </summary>
    public static class PrintModelExporter
    {
        private const float OverhangAngleDegrees = 45.0f;

        public static PrintBakeManifest Export(
            IReadOnlyList<ObjectToPrintMetaSO> metas,
            string workDirectory,
            Action<float, string> progress = null)
        {
            if (metas == null || metas.Count == 0)
            {
                throw new InvalidOperationException(
                    "No printable objects were selected.");
            }

            string modelsDirectory = Path.Combine(workDirectory, "models");
            Directory.CreateDirectory(modelsDirectory);

            List<PrintBakeObject> results = new List<PrintBakeObject>();

            for (int i = 0; i < metas.Count; i++)
            {
                ObjectToPrintMetaSO meta = metas[i];
                string label = meta != null && !string.IsNullOrEmpty(meta.Name)
                    ? meta.Name
                    : "(missing object)";

                progress?.Invoke(
                    i / (float)metas.Count,
                    $"Exporting {label}...");

                if (meta == null)
                {
                    throw new InvalidOperationException(
                        "The object selection contains a null meta.");
                }

                if (string.IsNullOrWhiteSpace(meta.Id))
                {
                    throw new InvalidOperationException(
                        $"{label} has no stable ObjectToPrintMetaSO.Id.");
                }

                PrintBakeObject export = ExportObject(
                    meta,
                    modelsDirectory);

                results.Add(export);
            }

            progress?.Invoke(1.0f, "Export complete.");

            return new PrintBakeManifest
            {
                generatedAtUtc = DateTime.UtcNow.ToString("o"),
                unityVersion = Application.unityVersion,
                objects = results.ToArray()
            };
        }

        public static void WriteManifest(
            PrintBakeManifest manifest,
            string path)
        {
            string directory = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(
                path,
                JsonUtility.ToJson(manifest, true),
                new UTF8Encoding(false));
        }

        private static PrintBakeObject ExportObject(
            ObjectToPrintMetaSO meta,
            string modelsDirectory)
        {
            if (meta.Prefab == null)
            {
                throw new InvalidOperationException(
                    $"{meta.Name} has no prefab.");
            }

            string prefabPath = AssetDatabase.GetAssetPath(meta.Prefab);

            if (string.IsNullOrEmpty(prefabPath))
            {
                throw new InvalidOperationException(
                    $"{meta.Name} prefab is not a project asset.");
            }

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);

            try
            {
                List<Vector3> triangles = new List<Vector3>();
                Matrix4x4 worldToRoot = root.transform.worldToLocalMatrix;
                MeshFilter[] filters =
                    root.GetComponentsInChildren<MeshFilter>(true);

                for (int i = 0; i < filters.Length; i++)
                {
                    MeshFilter filter = filters[i];

                    if (filter == null ||
                        filter.sharedMesh == null ||
                        !filter.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    MeshRenderer renderer =
                        filter.GetComponent<MeshRenderer>();

                    if (renderer == null || !renderer.enabled)
                    {
                        continue;
                    }

                    AppendMesh(
                        filter.sharedMesh,
                        worldToRoot * filter.transform.localToWorldMatrix,
                        triangles);
                }

                if (triangles.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"{meta.Name} has no enabled renderable meshes.");
                }

                string stlPath = Path.Combine(
                    modelsDirectory,
                    $"{Sanitize(meta.Id)}.stl");

                WriteBinaryStl(triangles, stlPath);

                ComputeGeometry(
                    triangles,
                    out Vector3 sizeMeters,
                    out float volumeCubicMeters,
                    out float surfaceAreaSquareMeters,
                    out float overhangPercent);

                return new PrintBakeObject
                {
                    objectId = meta.Id,
                    name = meta.Name,
                    stlPath = stlPath,
                    hash = ComputeHash(stlPath),
                    sizeMeters = new[]
                    {
                        sizeMeters.x,
                        sizeMeters.y,
                        sizeMeters.z
                    },
                    volumeCubicMeters = volumeCubicMeters,
                    surfaceAreaSquareMeters = surfaceAreaSquareMeters,
                    overhangPercent = overhangPercent
                };
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void AppendMesh(
            Mesh mesh,
            Matrix4x4 toRoot,
            List<Vector3> triangles)
        {
            using (Mesh.MeshDataArray dataArray =
                MeshUtility.AcquireReadOnlyMeshData(mesh))
            {
                Mesh.MeshData data = dataArray[0];

                int vertexCount = data.vertexCount;

                if (vertexCount == 0)
                {
                    return;
                }

                NativeArray<Vector3> vertices =
                    new NativeArray<Vector3>(
                        vertexCount,
                        Allocator.Temp,
                        NativeArrayOptions.UninitializedMemory);

                data.GetVertices(vertices);

                bool flipWinding = toRoot.determinant < 0.0f;

                for (int subMesh = 0;
                    subMesh < data.subMeshCount;
                    subMesh++)
                {
                    int indexCount = data.GetSubMesh(subMesh).indexCount;

                    if (indexCount <= 0)
                    {
                        continue;
                    }

                    NativeArray<int> indices = new NativeArray<int>(
                        indexCount,
                        Allocator.Temp,
                        NativeArrayOptions.UninitializedMemory);

                    data.GetIndices(indices, subMesh);

                    for (int i = 0; i + 2 < indexCount; i += 3)
                    {
                        Vector3 a = ToSlicer(
                            toRoot.MultiplyPoint3x4(vertices[indices[i]]));
                        Vector3 b = ToSlicer(
                            toRoot.MultiplyPoint3x4(vertices[indices[i + 1]]));
                        Vector3 c = ToSlicer(
                            toRoot.MultiplyPoint3x4(vertices[indices[i + 2]]));

                        triangles.Add(a);

                        if (flipWinding)
                        {
                            triangles.Add(c);
                            triangles.Add(b);
                        }
                        else
                        {
                            triangles.Add(b);
                            triangles.Add(c);
                        }
                    }

                    indices.Dispose();
                }

                vertices.Dispose();
            }
        }

        private static Vector3 ToSlicer(Vector3 rootPosition)
        {
            // Unity: Y up, metres. PrusaSlicer: Z up, millimetres.
            return new Vector3(
                rootPosition.x,
                -rootPosition.z,
                rootPosition.y) * 1000.0f;
        }

        private static void WriteBinaryStl(
            List<Vector3> triangles,
            string path)
        {
            using (FileStream stream = new FileStream(
                path,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                byte[] header = new byte[80];
                byte[] title = Encoding.ASCII.GetBytes(
                    "Diploma print bake");
                Array.Copy(title, header, Math.Min(title.Length, header.Length));
                writer.Write(header);
                writer.Write((uint)(triangles.Count / 3));

                for (int i = 0; i < triangles.Count; i += 3)
                {
                    Vector3 a = triangles[i];
                    Vector3 b = triangles[i + 1];
                    Vector3 c = triangles[i + 2];
                    Vector3 normal = Vector3.Cross(b - a, c - a);

                    if (normal.sqrMagnitude > 1e-12f)
                    {
                        normal.Normalize();
                    }
                    else
                    {
                        normal = Vector3.zero;
                    }

                    WriteVector(writer, normal);
                    WriteVector(writer, a);
                    WriteVector(writer, b);
                    WriteVector(writer, c);
                    writer.Write((ushort)0);
                }
            }
        }

        private static void WriteVector(
            BinaryWriter writer,
            Vector3 value)
        {
            writer.Write(value.x);
            writer.Write(value.y);
            writer.Write(value.z);
        }

        private static void ComputeGeometry(
            List<Vector3> triangles,
            out Vector3 sizeMeters,
            out float volumeCubicMeters,
            out float surfaceAreaSquareMeters,
            out float overhangPercent)
        {
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (int i = 0; i < triangles.Count; i += 3)
            {
                Vector3 a = triangles[i];
                Vector3 b = triangles[i + 1];
                Vector3 c = triangles[i + 2];
                min = Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c)));
                max = Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c)));
            }

            double signedVolume = 0.0;
            double surfaceArea = 0.0;
            double overhangArea = 0.0;
            float cosThreshold = Mathf.Cos(
                OverhangAngleDegrees * Mathf.Deg2Rad);
            float bedEpsilon = Mathf.Max(
                0.05f,
                (max.z - min.z) * 0.0001f);

            for (int i = 0; i < triangles.Count; i += 3)
            {
                Vector3 a = triangles[i];
                Vector3 b = triangles[i + 1];
                Vector3 c = triangles[i + 2];

                signedVolume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6.0;

                Vector3 cross = Vector3.Cross(b - a, c - a);
                double area = cross.magnitude * 0.5;
                surfaceArea += area;

                if (area > 0.0)
                {
                    Vector3 normal = cross.normalized;

                    // Slicer Z is up. A downward-facing surface has a
                    // negative Z normal. Exclude the bed-contact face(s):
                    // they are supported by the build plate, not an overhang.
                    bool onBed = a.z <= min.z + bedEpsilon &&
                        b.z <= min.z + bedEpsilon &&
                        c.z <= min.z + bedEpsilon;

                    if (!onBed && normal.z < -cosThreshold)
                    {
                        overhangArea += area;
                    }
                }
            }

            sizeMeters = new Vector3(
                Mathf.Max(0.0f, max.x - min.x) / 1000.0f,
                Mathf.Max(0.0f, max.z - min.z) / 1000.0f,
                Mathf.Max(0.0f, max.y - min.y) / 1000.0f);

            volumeCubicMeters = (float)(
                Math.Abs(signedVolume) / 1_000_000_000.0);

            surfaceAreaSquareMeters = (float)(
                surfaceArea / 1_000_000.0);

            overhangPercent = surfaceArea > 0.0
                ? (float)(overhangArea / surfaceArea * 100.0)
                : 0.0f;
        }

        private static string ComputeHash(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                StringBuilder builder = new StringBuilder(hash.Length * 2);

                for (int i = 0; i < hash.Length; i++)
                {
                    builder.Append(hash[i].ToString("x2"));
                }

                return builder.ToString();
            }
        }

        private static string Sanitize(string value)
        {
            char[] invalid = Path.GetInvalidFileNameChars();

            for (int i = 0; i < invalid.Length; i++)
            {
                value = value.Replace(invalid[i], '_');
            }

            return value;
        }
    }
}
