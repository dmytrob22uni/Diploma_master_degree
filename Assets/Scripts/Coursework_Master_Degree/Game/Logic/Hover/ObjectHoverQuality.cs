using TMPro;
using UnityEngine;
using System.Collections.Generic;
using Coursework_Master_Degree.Game.StateMachine;
using Coursework_Master_Degree.Items.FFF;
using Coursework_Master_Degree.ObjectsToPrint;
using Coursework_Master_Degree.ObjectsToPrint.Ghost;
using Coursework_Master_Degree.ScriptableObjects.ObjectsToPrint.Ghost.Types;

namespace Coursework_Master_Degree.Game.Logic.Hover
{
    public class ObjectHoverQuality : MonoBehaviour
    {
        [Header("Hover Settings")]
        [Tooltip(
            "Use player eyes instead of camera, because current setup " +
            "uses Cinemachine, which catch up the player camera in LateUpdate, " +
            "(not in Update, which is default / expectable place to raycast)")]
        public Transform Eyes;
        public float HoverDistance;
        [Tooltip(
            "Layer against which to check for objects to print only. " +
            "Printer, item, surface, etc. are intentionally ignored, because " +
            "this state inspects printed objects quality.")]
        public LayerMask ObjectToPrintLayer;

        [Header("Interface Units")]
        public TextMeshProUGUI ItemHoverQualityNameText;
        public TextMeshProUGUI ItemHoverQualityDescriptionText;

        private static readonly int QualityPercentPropertyID =
            Shader.PropertyToID("_quality_percent");

        private MaterialPropertyBlock qualityPropertyBlock;

        private bool isHoverClear;
        private ObjectToPrintDataHolder cachedObjectToPrint;

        private ObjectToPrintGhostDataHolder shownObjectToPrintGhost;

        private readonly List<MeshRenderer> originalMeshRenderers = new();
        private readonly List<bool> originalMeshRenderersStates = new();

        private void Awake()
        {
            // Fallback for prefabs set up before the dedicated layer mask was
            // introduced on the component.
            if (ObjectToPrintLayer.value == 0)
            {
                int objectToPrintLayer = LayerMask.NameToLayer("object_to_print");

                if (objectToPrintLayer >= 0)
                {
                    ObjectToPrintLayer = 1 << objectToPrintLayer;
                }
            }

            qualityPropertyBlock = new MaterialPropertyBlock();

            ClearAll();
        }

        private void Update()
        {
            PerformHoverCheck();
        }

        private bool IsCameraRaycastHit(out RaycastHit hit)
        {
            Ray ray = new(
                Eyes.position,
                Eyes.forward);

            return Physics.Raycast(
                ray,
                out hit,
                HoverDistance,
                ObjectToPrintLayer,
                QueryTriggerInteraction.Ignore);
        }

        private void PerformHoverCheck()
        {
            if (Eyes == null || !IsCameraRaycastHit(out RaycastHit hit))
            {
                if (!isHoverClear)
                {
                    ClearAll();
                }

                return;
            }

            ObjectToPrintDataHolder objectToPrint = ResolveObjectToPrint(hit.collider);

            if (objectToPrint == null)
            {
                if (!isHoverClear)
                {
                    ClearAll();
                }

                return;
            }

            PrintedObjectDataHolder printedObject =
                objectToPrint.GetComponent<PrintedObjectDataHolder>();

            float qualityPercent = ResolveQualityPercent(
                objectToPrint,
                printedObject);

            if (cachedObjectToPrint == objectToPrint &&
                shownObjectToPrintGhost != null)
            {
                // Quality may be finalized while the same print is hovered.
                ApplyQuality(shownObjectToPrintGhost.MeshRenderersList, qualityPercent);
                SetupInfo(objectToPrint, qualityPercent);

                return;
            }

            ClearShownGhost();

            cachedObjectToPrint = objectToPrint;

            ShowGhost(objectToPrint, qualityPercent);
            SetupInfo(objectToPrint, qualityPercent);
        }

        private static ObjectToPrintDataHolder ResolveObjectToPrint(Collider collider)
        {
            // A ghost can share the inspected layer in custom setups. Resolve
            // it back to the source object through the mutual reference.
            ObjectToPrintGhostDataHolder objectToPrintGhost =
                collider.GetComponentInParent<ObjectToPrintGhostDataHolder>();

            if (objectToPrintGhost != null &&
                objectToPrintGhost.ObjectToPrintInstance != null)
            {
                ObjectToPrintDataHolder ghostedObjectToPrint =
                    objectToPrintGhost.ObjectToPrintInstance
                        .GetComponent<ObjectToPrintDataHolder>();

                if (ghostedObjectToPrint != null)
                {
                    return ghostedObjectToPrint;
                }
            }

            return collider.GetComponentInParent<ObjectToPrintDataHolder>();
        }

        private static float ResolveQualityPercent(
            ObjectToPrintDataHolder objectToPrint,
            PrintedObjectDataHolder printedObject)
        {
            if (printedObject != null)
            {
                // A print which is still running or was stopped part-way has
                // no final quality value yet.
                return printedObject.IsFinalized && printedObject.Quality >= 0.0f
                    ? Mathf.Clamp(printedObject.Quality, 0.0f, 100.0f)
                    : 0.0f;
            }

            // Authored objects to print have no print job. Their quality flag
            // still describes whether the object is acceptable.
            return objectToPrint.IsHaveQuality ? 100.0f : 0.0f;
        }

        private void ShowGhost(
            ObjectToPrintDataHolder objectToPrint,
            float qualityPercent)
        {
            ObjectToPrintGhostDataHolder objectToPrintGhost =
                GetObjectToPrintQualityGhost(objectToPrint);

            if (objectToPrintGhost == null)
            {
                return;
            }

            objectToPrintGhost.ObjectToPrintInstance = objectToPrint.gameObject;

            objectToPrintGhost.transform.SetParent(
                objectToPrint.transform.parent,
                true);

            GameStateManager.Instance.ItemInstancer.SyncGhostToSource(
                objectToPrintGhost.transform,
                objectToPrint.transform);

            objectToPrintGhost.gameObject.SetActive(true);

            ApplyQuality(objectToPrintGhost.MeshRenderersList, qualityPercent);

            HideOriginalMeshRenderers(objectToPrint.gameObject);

            shownObjectToPrintGhost = objectToPrintGhost;
        }

        private ObjectToPrintGhostDataHolder GetObjectToPrintQualityGhost(
            ObjectToPrintDataHolder objectToPrint)
        {
            return GameStateManager.Instance.ItemInstancer
                .EnsureObjectToPrintGhost(
                    objectToPrint,
                    ObjectToPrintGhostType.Quality,
                    objectToPrint.transform.parent);
        }

        private void ApplyQuality(
            List<MeshRenderer> meshRenderers,
            float qualityPercent)
        {
            if (meshRenderers == null)
            {
                return;
            }

            qualityPropertyBlock.Clear();
            qualityPropertyBlock.SetFloat(
                QualityPercentPropertyID,
                qualityPercent);

            foreach (MeshRenderer meshRenderer in meshRenderers)
            {
                if (meshRenderer == null)
                {
                    continue;
                }

                meshRenderer.SetPropertyBlock(qualityPropertyBlock);
            }
        }

        private void SetupInfo(
            ObjectToPrintDataHolder objectToPrint,
            float qualityPercent)
        {
            string objectName = objectToPrint.ObjectToPrintMetaData != null
                ? objectToPrint.ObjectToPrintMetaData.Name
                : objectToPrint.name;

            int quality = Mathf.RoundToInt(qualityPercent);

            SetText(ItemHoverQualityNameText, objectName);
            SetText(ItemHoverQualityDescriptionText, $"{quality} %");

            isHoverClear = false;
        }

        private static void SetText(TextMeshProUGUI text, string value)
        {
            if (text == null)
            {
                return;
            }

            text.text = value;
            text.gameObject.SetActive(true);
        }

        private void HideOriginalMeshRenderers(GameObject original)
        {
            originalMeshRenderers.Clear();
            originalMeshRenderersStates.Clear();

            foreach (MeshRenderer meshRenderer in
                original.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (meshRenderer == null)
                {
                    continue;
                }

                originalMeshRenderers.Add(meshRenderer);
                originalMeshRenderersStates.Add(meshRenderer.enabled);

                meshRenderer.enabled = false;
            }
        }

        private void RestoreOriginalMeshRenderers()
        {
            for (int index = 0; index < originalMeshRenderers.Count; index++)
            {
                MeshRenderer meshRenderer = originalMeshRenderers[index];

                if (meshRenderer == null)
                {
                    continue;
                }

                meshRenderer.enabled = originalMeshRenderersStates[index];
            }

            originalMeshRenderers.Clear();
            originalMeshRenderersStates.Clear();
        }

        private void ClearShownGhost()
        {
            if (shownObjectToPrintGhost != null)
            {
                shownObjectToPrintGhost.gameObject.SetActive(false);
            }

            RestoreOriginalMeshRenderers();

            shownObjectToPrintGhost = default;
        }

        private void ClearHover()
        {
            ClearText(ItemHoverQualityNameText);
            ClearText(ItemHoverQualityDescriptionText);

            isHoverClear = true;
        }

        private static void ClearText(TextMeshProUGUI text)
        {
            if (text == null)
            {
                return;
            }

            text.text = default;
            text.gameObject.SetActive(false);
        }

        private void ClearCached()
        {
            cachedObjectToPrint = default;
        }

        private void ClearAll()
        {
            ClearCached();
            ClearShownGhost();
            ClearHover();
        }

        private void OnDisable()
        {
            ClearAll();
        }
    }
}
