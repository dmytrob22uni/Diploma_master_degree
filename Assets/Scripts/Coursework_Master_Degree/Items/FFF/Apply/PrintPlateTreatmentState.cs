using UnityEngine;
using UnityEngine.Rendering;

namespace Coursework_Master_Degree.Items.FFF.Apply
{
    /// <summary>
    /// Persistent treatment state of one physical print plate: fresh adhesive,
    /// spent adhesive residue, cleaning spray foam and the rag wipe. The state
    /// lives on the plate item, so swapping plates moves the treatment with the
    /// plate instead of leaking onto the printer.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PrintPlateTreatmentState : MonoBehaviour
    {
        private const string CoatingShaderName = "Coursework/PlateCoating";

        private static readonly Color AdhesiveColor =
            new Color(0.92f, 0.96f, 1.0f, 0.07f);
        private static readonly Color AdhesiveSheenColor =
            new Color(0.94f, 0.97f, 1.0f, 0.24f);
        private static readonly Color ResidueColor =
            new Color(0.44f, 0.42f, 0.39f, 0.26f);
        private static readonly Color ResidueSheenColor =
            new Color(0.58f, 0.55f, 0.50f, 0.24f);
        private static readonly Color CleaningColor =
            new Color(0.42f, 0.76f, 0.84f, 0.12f);
        private static readonly Color CleaningSheenColor =
            new Color(0.72f, 0.93f, 0.98f, 0.18f);

        private PlateCoatingMask adhesiveMask;
        private PlateCoatingMask cleaningMask;
        private PlateCoatingMask ragMask;

        private Printer printer;
        private PrintBedAnchor anchor;
        private PrintBedAnchor localSurfaceAnchor;
        private Vector2 plateSize = new Vector2(0.256f, 0.223f);
        private Vector3 surfaceLocalPosition;
        private Quaternion surfaceLocalRotation = Quaternion.identity;
        private bool hasCachedSurface;
        private GameObject visualRoot;
        private MeshRenderer adhesiveRenderer;
        private MeshRenderer cleaningRenderer;
        private Material adhesiveMaterial;
        private Material cleaningMaterial;
        private Mesh visualMesh;

        public bool AdhesiveUsedForPrint { get; private set; }

        public bool HasAdhesive =>
            adhesiveMask != null && adhesiveMask.HasPaint;

        public bool HasCleaning =>
            cleaningMask != null && cleaningMask.HasPaint;

        public bool IsRagInProgress =>
            ragMask != null && ragMask.HasPaint && !ragMask.IsComplete;

        public float AdhesiveProgress01 =>
            adhesiveMask != null ? adhesiveMask.Progress01 : 0.0f;

        public float CleaningProgress01 =>
            cleaningMask != null ? cleaningMask.Progress01 : 0.0f;

        public float RagProgress01 =>
            ragMask != null ? ragMask.Progress01 : 0.0f;

        public bool IsAdhesiveComplete =>
            adhesiveMask != null && adhesiveMask.IsComplete;

        public bool IsCleaningComplete =>
            cleaningMask != null && cleaningMask.IsComplete;

        public bool IsRagComplete =>
            ragMask != null && ragMask.IsComplete;

        public bool IsClean =>
            !AdhesiveUsedForPrint &&
            !HasAdhesive &&
            !HasCleaning &&
            !IsRagInProgress;

        public bool IsReadyForPrint(out string reason)
        {
            reason = null;

            if (IsClean)
            {
                return true;
            }

            if (IsAdhesiveComplete &&
                !AdhesiveUsedForPrint &&
                !HasCleaning &&
                !IsRagInProgress)
            {
                return true;
            }

            if (AdhesiveUsedForPrint)
            {
                reason = IsCleaningComplete
                    ? "Rag the cleaning spray off the print plate first."
                    : HasCleaning
                        ? "Finish cleaning and rag the print plate first."
                        : "Clean the used adhesive off the print plate first.";
            }
            else if (HasCleaning || IsRagInProgress)
            {
                reason = "Finish cleaning the print plate first.";
            }
            else
            {
                reason = "Finish applying adhesive spray or clean the print plate.";
            }

            return false;
        }

        public void Bind(Printer owner)
        {
            if (printer == owner)
            {
                return;
            }

            printer = owner;

            if (printer != null)
            {
                CacheSurface(printer.ResolvedBedAnchor);
            }

            anchor = GetSurfaceAnchor();
            DestroyVisual();

            if (adhesiveMask != null)
            {
                EnsureVisual();
            }
        }

        /// <summary>
        /// Returns the plate's working surface. Installed plates use the
        /// printer's bed anchor; removed plates use a local anchor that follows
        /// the plate item wherever it is placed.
        /// </summary>
        public PrintBedAnchor GetSurfaceAnchor()
        {
            if (IsInstalledOnPrinter())
            {
                PrintBedAnchor bedAnchor = printer.ResolvedBedAnchor;

                if (bedAnchor != null)
                {
                    CacheSurface(bedAnchor);
                    return bedAnchor;
                }
            }

            if (localSurfaceAnchor == null)
            {
                GameObject anchorObject = new GameObject(
                    "plate_treatment_surface_anchor");
                anchorObject.transform.SetParent(transform, false);
                anchorObject.transform.localPosition = hasCachedSurface
                    ? surfaceLocalPosition
                    : Vector3.zero;
                anchorObject.transform.localRotation = hasCachedSurface
                    ? surfaceLocalRotation
                    : Quaternion.identity;

                localSurfaceAnchor =
                    anchorObject.AddComponent<PrintBedAnchor>();
                localSurfaceAnchor.PlateSize = plateSize;
                localSurfaceAnchor.SurfaceOffset = 0.0f;
            }

            return localSurfaceAnchor;
        }

        private void CacheSurface(PrintBedAnchor surface)
        {
            if (surface == null)
            {
                return;
            }

            plateSize = surface.PlateSize;
            surfaceLocalPosition = transform.InverseTransformPoint(
                surface.SurfacePosition);
            surfaceLocalRotation =
                Quaternion.Inverse(transform.rotation) *
                surface.transform.rotation;
            hasCachedSurface = true;

            if (localSurfaceAnchor != null)
            {
                localSurfaceAnchor.transform.localPosition =
                    surfaceLocalPosition;
                localSurfaceAnchor.transform.localRotation =
                    surfaceLocalRotation;
                localSurfaceAnchor.PlateSize = plateSize;
            }
        }

        public float ApplyAdhesive(
            Vector3 worldPoint,
            float worldRadius)
        {
            anchor = GetSurfaceAnchor();

            if (!CanApplyAdhesive ||
                anchor == null ||
                !TryGetPlateUv(
                    anchor,
                    worldPoint,
                    out Vector2 uv,
                    out Vector2 radius))
            {
                return 0.0f;
            }

            EnsureMasks();
            float before = adhesiveMask.Progress01;
            adhesiveMask.Apply(
                uv.x,
                uv.y,
                radius.x * worldRadius,
                radius.y * worldRadius);
            RefreshMaskVisual();
            return adhesiveMask.Progress01 - before;
        }

        public float ApplyAdhesiveStroke(
            Vector3 fromWorld,
            Vector3 toWorld,
            float worldRadius)
        {
            anchor = GetSurfaceAnchor();

            if (!CanApplyAdhesive ||
                anchor == null ||
                !TryGetPlateUv(
                    anchor,
                    fromWorld,
                    out Vector2 from,
                    out Vector2 radius) ||
                !TryGetPlateUv(
                    anchor,
                    toWorld,
                    out Vector2 to,
                    out _))
            {
                return 0.0f;
            }

            EnsureMasks();
            float before = adhesiveMask.Progress01;
            adhesiveMask.ApplyLine(
                from,
                to,
                radius.x * worldRadius,
                radius.y * worldRadius);
            RefreshMaskVisual();
            return adhesiveMask.Progress01 - before;
        }

        public float ApplyCleaning(
            Vector3 worldPoint,
            float worldRadius)
        {
            anchor = GetSurfaceAnchor();

            if (!CanApplyCleaning ||
                anchor == null ||
                !TryGetPlateUv(
                    anchor,
                    worldPoint,
                    out Vector2 uv,
                    out Vector2 radius))
            {
                return 0.0f;
            }

            EnsureMasks();
            float before = cleaningMask.Progress01;
            cleaningMask.Apply(
                uv.x,
                uv.y,
                radius.x * worldRadius,
                radius.y * worldRadius);
            RefreshMaskVisual();
            return cleaningMask.Progress01 - before;
        }

        public float ApplyCleaningStroke(
            Vector3 fromWorld,
            Vector3 toWorld,
            float worldRadius)
        {
            anchor = GetSurfaceAnchor();

            if (!CanApplyCleaning ||
                anchor == null ||
                !TryGetPlateUv(
                    anchor,
                    fromWorld,
                    out Vector2 from,
                    out Vector2 radius) ||
                !TryGetPlateUv(
                    anchor,
                    toWorld,
                    out Vector2 to,
                    out _))
            {
                return 0.0f;
            }

            EnsureMasks();
            float before = cleaningMask.Progress01;
            cleaningMask.ApplyLine(
                from,
                to,
                radius.x * worldRadius,
                radius.y * worldRadius);
            RefreshMaskVisual();
            return cleaningMask.Progress01 - before;
        }

        public float ApplyRag(
            Vector3 worldPoint,
            float worldRadius)
        {
            anchor = GetSurfaceAnchor();

            if (!CanApplyRag ||
                anchor == null ||
                !TryGetPlateUv(
                    anchor,
                    worldPoint,
                    out Vector2 uv,
                    out Vector2 radius))
            {
                return 0.0f;
            }

            EnsureMasks();
            float before = ragMask.Progress01;
            float radiusU = radius.x * worldRadius;
            float radiusV = radius.y * worldRadius;
            ragMask.Apply(uv.x, uv.y, radiusU, radiusV);
            adhesiveMask.Apply(uv.x, uv.y, radiusU, radiusV, true);
            cleaningMask.Apply(uv.x, uv.y, radiusU, radiusV, true);
            float delta = ragMask.Progress01 - before;
            CompleteRagIfReady();
            RefreshMaskVisual();
            return delta;
        }

        public float ApplyRagStroke(
            Vector3 fromWorld,
            Vector3 toWorld,
            float worldRadius)
        {
            anchor = GetSurfaceAnchor();

            if (!CanApplyRag ||
                anchor == null ||
                !TryGetPlateUv(
                    anchor,
                    fromWorld,
                    out Vector2 from,
                    out Vector2 radius) ||
                !TryGetPlateUv(
                    anchor,
                    toWorld,
                    out Vector2 to,
                    out _))
            {
                return 0.0f;
            }

            EnsureMasks();
            float before = ragMask.Progress01;
            float radiusU = radius.x * worldRadius;
            float radiusV = radius.y * worldRadius;
            ragMask.ApplyLine(from, to, radiusU, radiusV);
            adhesiveMask.ApplyLine(from, to, radiusU, radiusV, true);
            cleaningMask.ApplyLine(from, to, radiusU, radiusV, true);
            float delta = ragMask.Progress01 - before;
            CompleteRagIfReady();
            RefreshMaskVisual();
            return delta;
        }

        /// <summary>
        /// Captures a completed fresh adhesive coat for the starting job and
        /// turns the plate into the post-print residue phase.
        /// </summary>
        public bool TryConsumeAdhesiveForPrint()
        {
            if (!IsAdhesiveComplete ||
                AdhesiveUsedForPrint ||
                HasCleaning ||
                IsRagInProgress)
            {
                return false;
            }

            AdhesiveUsedForPrint = true;
            RefreshVisualColor();
            return true;
        }

        public void FlushVisuals()
        {
            adhesiveMask?.Flush();
            cleaningMask?.Flush();
            ragMask?.Flush();
        }

        private bool CanApplyAdhesive =>
            !HasCleaning &&
            !IsRagInProgress &&
            !AdhesiveUsedForPrint &&
            !IsAdhesiveComplete;

        private bool CanApplyCleaning =>
            (HasAdhesive || HasCleaning) &&
            !IsCleaningComplete &&
            !IsRagInProgress;

        private bool CanApplyRag =>
            (IsCleaningComplete || IsRagInProgress) &&
            !IsRagComplete;

        private void EnsureMasks()
        {
            adhesiveMask ??= new PlateCoatingMask("plate_adhesive_mask");
            cleaningMask ??= new PlateCoatingMask("plate_cleaning_mask");
            ragMask ??= new PlateCoatingMask("plate_rag_mask");
            EnsureVisual();
        }

        private void CompleteRagIfReady()
        {
            if (!IsRagComplete)
            {
                return;
            }

            adhesiveMask.Clear();
            cleaningMask.Clear();
            ragMask.Clear();
            AdhesiveUsedForPrint = false;
            RefreshVisualColor();
        }

        private void EnsureVisual()
        {
            anchor = GetSurfaceAnchor();

            if (visualRoot != null ||
                anchor == null ||
                adhesiveMask == null ||
                cleaningMask == null)
            {
                return;
            }

            visualRoot = new GameObject("plate_treatment_visual");
            visualRoot.transform.SetParent(anchor.transform, false);
            visualRoot.transform.localPosition = new Vector3(
                0.0f,
                anchor.SurfaceOffset + 0.0006f,
                0.0f);
            visualRoot.transform.localRotation = Quaternion.identity;
            visualRoot.transform.localScale = new Vector3(
                Mathf.Max(0.001f, anchor.PlateSize.x),
                1.0f,
                Mathf.Max(0.001f, anchor.PlateSize.y));

            visualMesh = CreateQuadMesh();
            adhesiveRenderer = CreateLayer(
                "plate_adhesive_layer",
                visualMesh,
                adhesiveMask.Texture,
                AdhesiveColor,
                AdhesiveSheenColor,
                0.0f,
                0.95f,
                out adhesiveMaterial);
            cleaningRenderer = CreateLayer(
                "plate_cleaning_layer",
                visualMesh,
                cleaningMask.Texture,
                CleaningColor,
                CleaningSheenColor,
                0.00003f,
                0.55f,
                out cleaningMaterial);
            RefreshVisualColor();
            RefreshMaskVisual();
        }

        private MeshRenderer CreateLayer(
            string name,
            Mesh mesh,
            Texture texture,
            Color color,
            Color sheenColor,
            float localY,
            float smoothness,
            out Material material)
        {
            GameObject layer = new GameObject(name);
            layer.transform.SetParent(visualRoot.transform, false);
            layer.transform.localPosition = new Vector3(0.0f, localY, 0.0f);

            MeshFilter filter = layer.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            MeshRenderer renderer = layer.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            Shader shader = Shader.Find(CoatingShaderName);
            shader ??= Shader.Find("Sprites/Default");

            material = shader != null ? new Material(shader) : null;

            if (material != null)
            {
                material.name = name + "_material";
                material.SetOverrideTag("RenderType", "Transparent");
                material.renderQueue = (int)RenderQueue.Transparent;

                if (material.HasProperty("_MainTex"))
                {
                    material.SetTexture("_MainTex", texture);
                }

                if (material.HasProperty("_Color"))
                {
                    material.SetColor("_Color", color);
                }

                if (material.HasProperty("_SheenColor"))
                {
                    material.SetColor("_SheenColor", sheenColor);
                }

                if (material.HasProperty("_Smoothness"))
                {
                    material.SetFloat("_Smoothness", smoothness);
                }

                renderer.sharedMaterial = material;
            }

            renderer.enabled = false;
            return renderer;
        }

        private void RefreshMaskVisual()
        {
            if (visualRoot == null)
            {
                return;
            }

            bool showAdhesive = HasAdhesive || AdhesiveUsedForPrint;
            bool showCleaning = HasCleaning;

            if (adhesiveRenderer != null)
            {
                adhesiveRenderer.enabled = showAdhesive;
            }

            if (cleaningRenderer != null)
            {
                cleaningRenderer.enabled = showCleaning;
            }

            visualRoot.SetActive(showAdhesive || showCleaning);
        }

        private void RefreshVisualColor()
        {
            if (adhesiveMaterial == null)
            {
                return;
            }

            if (adhesiveMaterial.HasProperty("_Color"))
            {
                adhesiveMaterial.SetColor(
                    "_Color",
                    AdhesiveUsedForPrint ? ResidueColor : AdhesiveColor);
            }

            if (adhesiveMaterial.HasProperty("_SheenColor"))
            {
                adhesiveMaterial.SetColor(
                    "_SheenColor",
                    AdhesiveUsedForPrint
                        ? ResidueSheenColor
                        : AdhesiveSheenColor);
            }
        }

        private bool IsInstalledOnPrinter()
        {
            return printer != null &&
                printer.PrintPlateLocation != null &&
                printer.PrintPlateLocation.InstalledPart == gameObject;
        }

        private static bool TryGetPlateUv(
            PrintBedAnchor plateAnchor,
            Vector3 worldPoint,
            out Vector2 uv,
            out Vector2 radius)
        {
            uv = default;
            radius = default;

            if (plateAnchor == null)
            {
                return false;
            }

            Vector3 local = plateAnchor.transform.InverseTransformPoint(
                worldPoint);
            Vector2 size = new Vector2(
                Mathf.Max(0.001f, plateAnchor.PlateSize.x),
                Mathf.Max(0.001f, plateAnchor.PlateSize.y));

            uv = new Vector2(
                local.x / size.x + 0.5f,
                local.z / size.y + 0.5f);
            radius = new Vector2(1.0f / size.x, 1.0f / size.y);
            return true;
        }

        private static Mesh CreateQuadMesh()
        {
            Mesh mesh = new Mesh
            {
                name = "plate_treatment_quad",
                hideFlags = HideFlags.DontSave,
            };

            mesh.SetVertices(new System.Collections.Generic.List<Vector3>
            {
                new Vector3(-0.5f, 0.0f, -0.5f),
                new Vector3(0.5f, 0.0f, -0.5f),
                new Vector3(0.5f, 0.0f, 0.5f),
                new Vector3(-0.5f, 0.0f, 0.5f),
            });
            mesh.SetUVs(0, new System.Collections.Generic.List<Vector2>
            {
                new Vector2(0.0f, 0.0f),
                new Vector2(1.0f, 0.0f),
                new Vector2(1.0f, 1.0f),
                new Vector2(0.0f, 1.0f),
            });
            mesh.SetTriangles(new[]
            {
                0, 2, 1,
                0, 3, 2,
            }, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void LateUpdate()
        {
            if (adhesiveMask == null && visualRoot == null)
            {
                return;
            }

            PrintBedAnchor currentAnchor = GetSurfaceAnchor();

            if (currentAnchor != anchor)
            {
                anchor = currentAnchor;
                DestroyVisual();
                EnsureVisual();
            }

            EnsureVisual();
            FlushVisuals();
            RefreshMaskVisual();
        }

        private void OnDisable()
        {
            if (visualRoot != null)
            {
                visualRoot.SetActive(false);
            }
        }

        private void OnEnable()
        {
            if (adhesiveMask != null)
            {
                PrintBedAnchor currentAnchor = GetSurfaceAnchor();

                if (currentAnchor != null &&
                    (visualRoot == null ||
                     visualRoot.transform.parent != currentAnchor.transform))
                {
                    anchor = currentAnchor;
                    DestroyVisual();
                    EnsureVisual();
                }
            }

            RefreshMaskVisual();
        }

        private void OnDestroy()
        {
            DestroyVisual();
            adhesiveMask?.Dispose();
            cleaningMask?.Dispose();
            ragMask?.Dispose();
            adhesiveMask = null;
            cleaningMask = null;
            ragMask = null;
        }

        private void DestroyVisual()
        {
            if (visualRoot != null)
            {
                Destroy(visualRoot);
                visualRoot = null;
            }

            if (visualMesh != null)
            {
                Destroy(visualMesh);
                visualMesh = null;
            }

            if (adhesiveMaterial != null)
            {
                Destroy(adhesiveMaterial);
                adhesiveMaterial = null;
            }

            if (cleaningMaterial != null)
            {
                Destroy(cleaningMaterial);
                cleaningMaterial = null;
            }

            adhesiveRenderer = null;
            cleaningRenderer = null;
        }
    }
}
