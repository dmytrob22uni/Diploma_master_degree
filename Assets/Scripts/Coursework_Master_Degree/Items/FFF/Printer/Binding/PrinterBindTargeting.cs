using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items.Binding;
using Coursework_Master_Degree.Items.Computing;
using Coursework_Master_Degree.Items.Part;

namespace Coursework_Master_Degree.Items.FFF
{
    /// <summary>
    /// Center-screen targeting used while the player binds or unbinds printers.
    /// Hover is resolved against the highlight volumes, so the player only
    /// needs to aim at the visible bubble around a printer. A short
    /// line-of-sight check keeps walls and other printers blocking the ray,
    /// while the target printer's own colliders and its installed enclosure
    /// are ignored. Input and state transitions live in DeviceController and
    /// GameStateDeviceBind.
    /// </summary>
    public class PrinterBindTargeting : MonoBehaviour
    {
        [Header("Targeting")]
        public Camera PlayerCamera;

        [Tooltip("Maximum distance from the eye to a printer")]
        [Min(0.1f)]
        public float MaxDistance = 3.0f;

        [Tooltip("Everything that can block the bind ray")]
        public LayerMask RaycastMask = ~0;

        [Header("Read only")]
        [SerializeField]
        private Printer hoveredPrinter;

        private Device device;
        private DeviceBindMode mode;
        private Printer[] printers = System.Array.Empty<Printer>();
        private readonly RaycastHit[] occlusionHits = new RaycastHit[32];
        private bool isActive;

        public Printer HoveredPrinter => hoveredPrinter;

        public void Begin(Device targetDevice, DeviceBindMode bindMode)
        {
            device = targetDevice;
            mode = bindMode;
            isActive = true;
            hoveredPrinter = null;

            CachePrinters();
            RefreshHighlights();

            if (PlayerCamera == null)
            {
                PlayerCamera = Camera.main;
            }

            if (PlayerCamera == null)
            {
                Debug.LogError(
                    "[PrinterBindTargeting] No player camera assigned.",
                    this);
            }
        }

        public void End()
        {
            isActive = false;

            if (hoveredPrinter != null && hoveredPrinter.BindHighlight != null)
            {
                hoveredPrinter.BindHighlight.SetHovered(false);
            }

            hoveredPrinter = null;

            for (int i = 0; i < printers.Length; i++)
            {
                Printer printer = printers[i];
                if (printer != null && printer.BindHighlight != null)
                {
                    printer.BindHighlight.Hide();
                }
            }

            printers = System.Array.Empty<Printer>();
            device = null;
        }

        private void Update()
        {
            if (!isActive || PlayerCamera == null)
            {
                return;
            }

            Printer target = FindPrinterUnderCrosshair();

            if (target == hoveredPrinter)
            {
                return;
            }

            if (hoveredPrinter != null && hoveredPrinter.BindHighlight != null)
            {
                hoveredPrinter.BindHighlight.SetHovered(false);
            }

            hoveredPrinter = target;

            if (hoveredPrinter != null && hoveredPrinter.BindHighlight != null)
            {
                hoveredPrinter.BindHighlight.SetHovered(true);
            }
        }

        private Printer FindPrinterUnderCrosshair()
        {
            Ray ray = BindTargetingUtility.GetCenterScreenRay(PlayerCamera);
            Printer best = null;
            float bestDistance = MaxDistance;

            for (int i = 0; i < printers.Length; i++)
            {
                Printer printer = printers[i];

                if (printer == null ||
                    printer.BindHighlight == null ||
                    !IsHighlighted(printer))
                {
                    continue;
                }

                if (!printer.BindHighlight.TryGetTargetEntry(
                        ray,
                        out float entry) ||
                    entry > bestDistance)
                {
                    continue;
                }

                if (IsOccluded(ray, entry, printer))
                {
                    continue;
                }

                best = printer;
                bestDistance = entry;
            }

            return best;
        }

        private bool IsOccluded(Ray ray, float distance, Printer target)
        {
            if (distance <= 0.001f)
            {
                return false;
            }

            PartsAssembly targetEnclosure =
                PartsAssembly.FindEnclosingPrinterEnclosure(target);

            return BindTargetingUtility.IsOccluded(
                ray,
                distance,
                RaycastMask,
                occlusionHits,
                collider => IsTargetOwnedCollider(
                    collider,
                    target,
                    targetEnclosure));
        }

        private static bool IsTargetOwnedCollider(
            Collider collider,
            Printer target,
            PartsAssembly targetEnclosure)
        {
            // Ignore the target printer's own colliders.
            if (collider.GetComponentInParent<Printer>() == target)
            {
                return true;
            }

            // Ignore the enclosure assembly that holds the installed printer.
            // Its colliders still block other printers normally.
            return targetEnclosure != null &&
                collider.transform.IsChildOf(targetEnclosure.transform);
        }

        private bool IsHighlighted(Printer printer)
        {
            if (printer == null || printer.BindHighlight == null)
            {
                return false;
            }

            return printer.BindHighlight.State !=
                BindHighlightState.Hidden;
        }

        private void CachePrinters()
        {
            printers = Object.FindObjectsByType<Printer>(
                FindObjectsInactive.Exclude);
        }

        private void RefreshHighlights()
        {
            for (int i = 0; i < printers.Length; i++)
            {
                Printer printer = printers[i];

                if (printer == null || printer.BindHighlight == null)
                {
                    continue;
                }

                if (mode == DeviceBindMode.Unbind)
                {
                    if (printer.BoundDevice == device)
                    {
                        printer.BindHighlight.Show(
                            BindHighlightState.SelectedForUnbind);
                    }
                    else
                    {
                        printer.BindHighlight.Hide();
                    }

                    continue;
                }

                if (printer.BoundDevice == null)
                {
                    printer.BindHighlight.Show(
                        BindHighlightState.Bindable);
                }
                else if (printer.BoundDevice == device)
                {
                    printer.BindHighlight.Show(
                        BindHighlightState.BoundToThisSource);
                }
                else
                {
                    printer.BindHighlight.Show(
                        BindHighlightState.BoundToOtherSource);
                }
            }
        }
    }
}
