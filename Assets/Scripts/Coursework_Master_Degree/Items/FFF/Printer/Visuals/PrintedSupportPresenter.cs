using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Coursework_Master_Degree.Items.FFF.Jobs;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Owns the generated support objects for one printed object. A support is
    /// a separate rectangular column, grows with the printed height, uses the
    /// spool's printing material while live and the finished material after
    /// the print settles. The column collider is enabled only while the column
    /// itself has been printed.
    /// </summary>
    internal sealed class PrintedSupportPresenter
    {
        private sealed class SupportView
        {
            public Transform Transform;
            public MeshRenderer Renderer;
            public BoxCollider Collider;
            public PrintedSupportDataHolder Data;
        }

        private static Mesh columnMesh;
        private static readonly int RevealHeightId =
            Shader.PropertyToID("_reveal_height");

        private readonly List<SupportView> supports =
            new List<SupportView>();
        private readonly List<PrintedSupportSpan> spans =
            new List<PrintedSupportSpan>();

        private Material printingMaterial;
        private Material finalMaterial;
        private float columnWidthLocal;
        private MaterialPropertyBlock revealBlock;

        /// <summary>
        /// Support columns generated for the current object, in object-root
        /// local space. Motion uses these spans so the head traverses the same
        /// support footprint that is visible on the bed.
        /// </summary>
        public IReadOnlyList<PrintedSupportSpan> Spans => spans;

        /// <summary>Square column width in object-root local units.</summary>
        public float ColumnWidthLocal => columnWidthLocal;

        public void Begin(
            GameObject objectRoot,
            PrintedMeshData mesh,
            PrintedObjectDataHolder printedObject,
            Material liveMaterial,
            Material finishedMaterial,
            SupportsMode mode,
            int gridResolution,
            float columnWidthMeters,
            float contactGapMeters,
            float minimumHeightMeters,
            float uniformScale,
            Bounds localBounds)
        {
            Clear();

            printingMaterial = liveMaterial != null
                ? liveMaterial
                : finishedMaterial;
            finalMaterial = finishedMaterial != null
                ? finishedMaterial
                : printingMaterial;

            if (objectRoot == null ||
                mesh == null ||
                !mesh.IsValid ||
                mode != SupportsMode.Auto)
            {
                return;
            }

            float scale = Mathf.Max(0.0001f, uniformScale);
            columnWidthLocal = Mathf.Max(
                0.00001f,
                columnWidthMeters / scale);

            PrintedSupportGenerator.Build(
                mesh,
                localBounds,
                gridResolution,
                Mathf.Max(0.0f, contactGapMeters) / scale,
                Mathf.Max(0.0f, minimumHeightMeters) / scale,
                spans);

            if (spans.Count == 0)
            {
                if (Debug.isDebugBuild)
                {
                    Debug.Log(
                        "[Supports] Auto found no air gaps under overhangs; " +
                        "no support columns were generated.",
                        objectRoot);
                }

                return;
            }

            int supportLayer = LayerMask.NameToLayer("support");

            if (supportLayer < 0)
            {
                supportLayer = objectRoot.layer;
            }

            Mesh sharedMesh = GetColumnMesh();

            for (int index = 0; index < spans.Count; index++)
            {
                PrintedSupportSpan span = spans[index];
                GameObject supportObject = new GameObject("printed_support");
                supportObject.layer = supportLayer;
                supportObject.transform.SetParent(objectRoot.transform, false);
                supportObject.transform.localPosition = new Vector3(
                    span.X,
                    span.Bottom,
                    span.Z);
                supportObject.transform.localRotation = Quaternion.identity;
                supportObject.transform.localScale = new Vector3(
                    columnWidthLocal,
                    0.0f,
                    columnWidthLocal);

                MeshFilter filter = supportObject.AddComponent<MeshFilter>();
                filter.sharedMesh = sharedMesh;

                MeshRenderer renderer =
                    supportObject.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                BoxCollider collider =
                    supportObject.AddComponent<BoxCollider>();
                collider.center = new Vector3(0.0f, 0.5f, 0.0f);
                collider.size = Vector3.one;
                collider.enabled = false;

                PrintedSupportDataHolder data =
                    supportObject.AddComponent<PrintedSupportDataHolder>();
                data.Bind(printedObject, span.Bottom, span.Top);

                if (printedObject != null)
                {
                    printedObject.RegisterSupport(data);
                }

                ApplyMaterial(renderer, printingMaterial);
                supportObject.SetActive(false);

                supports.Add(new SupportView
                {
                    Transform = supportObject.transform,
                    Renderer = renderer,
                    Collider = collider,
                    Data = data,
                });
            }

            if (Debug.isDebugBuild)
            {
                Debug.Log(
                    $"[Supports] Auto: {supports.Count} columns from a " +
                    $"{Mathf.Clamp(gridResolution, 2, 64)} x " +
                    $"{Mathf.Clamp(gridResolution, 2, 64)} grid.",
                    objectRoot);
            }
        }

        public void Tick(float printedLocalHeight)
        {
            float height = Mathf.Max(0.0f, printedLocalHeight);

            for (int index = 0; index < supports.Count; index++)
            {
                SupportView support = supports[index];

                if (support.Transform == null || support.Data == null)
                {
                    continue;
                }

                float visibleTop = Mathf.Min(height, support.Data.LocalTop);
                bool visible = visibleTop > support.Data.LocalBottom;

                support.Transform.gameObject.SetActive(visible);

                if (visible)
                {
                    support.Transform.localScale = new Vector3(
                        columnWidthLocal,
                        visibleTop - support.Data.LocalBottom,
                        columnWidthLocal);
                }

                if (support.Collider != null)
                {
                    support.Collider.enabled = visible;
                }
            }
        }

        /// <summary>
        /// Drops supports that were never reached by a finalized partial
        /// print. A column which was partially printed stays at its truncated
        /// visible height.
        /// </summary>
        public void DiscardUnprinted(float printedLocalHeight)
        {
            float height = Mathf.Max(0.0f, printedLocalHeight);

            for (int index = supports.Count - 1; index >= 0; index--)
            {
                SupportView support = supports[index];

                if (support.Data == null ||
                    support.Data.LocalBottom < height)
                {
                    continue;
                }

                support.Data.TryRemove();
                supports.RemoveAt(index);
            }
        }

        public void SetPrintingMaterial()
        {
            ApplyMaterialToSupports(printingMaterial);
        }

        public void SetFinalMaterial()
        {
            ApplyMaterialToSupports(finalMaterial);
        }

        /// <summary>
        /// Drops presenter references. Support objects intentionally survive
        /// when the printed object is released from the printer.
        /// </summary>
        public void Clear()
        {
            supports.Clear();
            spans.Clear();
            printingMaterial = null;
            finalMaterial = null;
            columnWidthLocal = 0.0f;
        }

        private void ApplyMaterialToSupports(Material material)
        {
            for (int index = 0; index < supports.Count; index++)
            {
                SupportView support = supports[index];

                if (support.Renderer == null)
                {
                    continue;
                }

                ApplyMaterial(support.Renderer, material);
            }
        }

        private void ApplyMaterial(MeshRenderer renderer, Material material)
        {
            if (renderer == null)
            {
                return;
            }

            renderer.sharedMaterial = material;

            if (material != null && material.HasProperty(RevealHeightId))
            {
                if (revealBlock == null)
                {
                    revealBlock = new MaterialPropertyBlock();
                }

                // Supports reveal by growing their transform, so the shader
                // clip stays fully open for their shared printing material.
                revealBlock.SetFloat(RevealHeightId, 1000.0f);
                renderer.SetPropertyBlock(revealBlock);
            }
            else
            {
                renderer.SetPropertyBlock(null);
            }
        }

        private static Mesh GetColumnMesh()
        {
            if (columnMesh != null)
            {
                return columnMesh;
            }

            Mesh mesh = new Mesh
            {
                name = "printed_support_column",
            };

            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0.0f, -0.5f),
                new Vector3( 0.5f, 0.0f, -0.5f),
                new Vector3( 0.5f, 0.0f,  0.5f),
                new Vector3(-0.5f, 0.0f,  0.5f),
                new Vector3(-0.5f, 1.0f, -0.5f),
                new Vector3( 0.5f, 1.0f, -0.5f),
                new Vector3( 0.5f, 1.0f,  0.5f),
                new Vector3(-0.5f, 1.0f,  0.5f),
            };

            mesh.triangles = new[]
            {
                0, 1, 2, 0, 2, 3,
                4, 7, 6, 4, 6, 5,
                0, 5, 1, 0, 4, 5,
                1, 6, 2, 1, 5, 6,
                2, 7, 3, 2, 6, 7,
                3, 4, 0, 3, 7, 4,
            };

            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            columnMesh = mesh;
            return mesh;
        }
    }
}
