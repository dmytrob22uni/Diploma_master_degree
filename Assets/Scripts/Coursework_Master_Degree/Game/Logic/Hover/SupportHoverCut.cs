using TMPro;
using UnityEngine;
using Coursework_Master_Degree.Items.FFF;

namespace Coursework_Master_Degree.Game.Logic.Hover
{
    /// <summary>
    /// Post-process hover for generated support columns. It only accepts
    /// supports that belong to the print currently opened for support removal,
    /// and exposes the hovered column to the removal controller.
    /// </summary>
    public class SupportHoverCut : MonoBehaviour
    {
        [Header("Hover Settings")]
        [Tooltip(
            "Use player eyes instead of camera, because current setup " +
            "uses Cinemachine, which catch up the player camera in LateUpdate, " +
            "(not in Update, which is default / expectable place to raycast)")]
        public Transform Eyes;
        public float HoverDistance;
        [Tooltip(
            "Layer used only by generated support columns. Printers, printed " +
            "objects and other items are intentionally ignored.")]
        public LayerMask SupportLayer;

        [Header("Interface Units")]
        public TextMeshProUGUI SupportHoverNameText;
        public TextMeshProUGUI SupportHoverActionText;

        private const string IdleName = "Supports";
        private const string IdleAction = "Aim · LMB remove";
        private const string HoverName = "Support";
        private const string HoverAction = "LMB remove";

        private PrintedObjectDataHolder target;
        private PrintedSupportDataHolder hoveredSupport;
        private bool isHoverClear;

        private void Awake()
        {
            if (SupportLayer.value == 0)
            {
                int supportLayer = LayerMask.NameToLayer("support");

                if (supportLayer >= 0)
                {
                    SupportLayer = 1 << supportLayer;
                }
            }

            ClearHover();
        }

        private void Update()
        {
            PerformHoverCheck();
        }

        public void SetTarget(PrintedObjectDataHolder printedObject)
        {
            target = printedObject;
            ClearHover();

            if (target != null)
            {
                ShowIdle();
            }
        }

        public bool TryRemoveHoveredSupport()
        {
            if (hoveredSupport == null || hoveredSupport.IsRemoved)
            {
                hoveredSupport = null;
                ShowIdle();
                return false;
            }

            PrintedSupportDataHolder support = hoveredSupport;
            hoveredSupport = null;

            bool removed = support.TryRemove();
            ShowIdle();

            return removed;
        }

        private void PerformHoverCheck()
        {
            if (target == null || Eyes == null)
            {
                if (!isHoverClear)
                {
                    ClearHover();
                }

                return;
            }

            Ray ray = new Ray(Eyes.position, Eyes.forward);

            if (!Physics.Raycast(
                    ray,
                    out RaycastHit hit,
                    HoverDistance,
                    SupportLayer,
                    QueryTriggerInteraction.Ignore))
            {
                ResetToIdle();
                return;
            }

            PrintedSupportDataHolder support =
                hit.collider.GetComponentInParent<PrintedSupportDataHolder>();

            if (support == null ||
                support.IsRemoved ||
                support.Owner != target)
            {
                ResetToIdle();
                return;
            }

            if (hoveredSupport == support)
            {
                return;
            }

            hoveredSupport = support;
            SetText(SupportHoverNameText, HoverName, true);
            SetText(SupportHoverActionText, HoverAction, true);
            isHoverClear = false;
        }

        private void ResetToIdle()
        {
            if (hoveredSupport == null && !isHoverClear)
            {
                return;
            }

            hoveredSupport = null;
            ShowIdle();
        }

        private void ShowIdle()
        {
            string action = target != null
                ? target.RemainingSupportCount > 0
                    ? $"{target.RemainingSupportCount} left · {IdleAction}"
                    : "No supports left"
                : IdleAction;

            SetText(SupportHoverNameText, IdleName, target != null);
            SetText(SupportHoverActionText, action, target != null);
            isHoverClear = target == null;
        }

        private void ClearHover()
        {
            hoveredSupport = null;
            SetText(SupportHoverNameText, string.Empty, false);
            SetText(SupportHoverActionText, string.Empty, false);
            isHoverClear = true;
        }

        private static void SetText(
            TextMeshProUGUI text,
            string value,
            bool visible)
        {
            if (text == null)
            {
                return;
            }

            text.text = value;
            text.gameObject.SetActive(visible);
        }

        private void OnDisable()
        {
            target = null;
            ClearHover();
        }
    }
}
