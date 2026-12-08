using UnityEngine;
using Coursework_Master_Degree.Game.StateMachine.State;
using Coursework_Master_Degree.Items.Binding;

namespace Coursework_Master_Degree.Items.Power
{
    /// <summary>
    /// Center-screen targeting used while the player connects or disconnects
    /// lamps on a wall switch. Hover is resolved against cubical highlight
    /// volumes, and a short line-of-sight check keeps walls and other objects
    /// from blocking the selection.
    /// </summary>
    public class SwitchBindTargeting : MonoBehaviour
    {
        private const float LampVolumePadding = 0.08f;

        [Header("Targeting")]
        public Camera PlayerCamera;

        [Tooltip("Maximum distance from the eye to a lamp")]
        [Min(0.1f)]
        public float MaxDistance = 4.0f;

        [Tooltip("Everything that can block the connection ray")]
        public LayerMask RaycastMask = ~0;

        [Header("Read only")]
        [SerializeField]
        private LightFixture hoveredLamp;

        private WallSwitch sourceSwitch;
        private SwitchConnectMode mode;
        private LightFixture[] lamps = System.Array.Empty<LightFixture>();
        private readonly RaycastHit[] occlusionHits = new RaycastHit[32];
        private bool isActive;

        public LightFixture HoveredLamp => hoveredLamp;

        public void Begin(WallSwitch wallSwitch, SwitchConnectMode connectMode)
        {
            sourceSwitch = wallSwitch;
            mode = connectMode;
            isActive = true;
            hoveredLamp = null;

            CacheLamps();
            RefreshHighlights();

            if (PlayerCamera == null)
            {
                PlayerCamera = Camera.main;
            }

            if (PlayerCamera == null)
            {
                Debug.LogError(
                    "[SwitchBindTargeting] No player camera assigned.",
                    this);
            }
        }

        public void End()
        {
            isActive = false;

            if (hoveredLamp != null)
            {
                BindHighlight highlight = GetHighlight(hoveredLamp, false);

                if (highlight != null)
                {
                    highlight.SetHovered(false);
                }
            }

            hoveredLamp = null;

            for (int index = 0; index < lamps.Length; index++)
            {
                LightFixture lamp = lamps[index];

                if (lamp == null)
                {
                    continue;
                }

                BindHighlight highlight = GetHighlight(lamp, false);

                if (highlight != null)
                {
                    highlight.Hide();
                }
            }

            lamps = System.Array.Empty<LightFixture>();
            sourceSwitch = null;
        }

        private void Update()
        {
            if (!isActive || PlayerCamera == null)
            {
                return;
            }

            LightFixture target = FindLampUnderCrosshair();

            if (target == hoveredLamp)
            {
                return;
            }

            if (hoveredLamp != null)
            {
                BindHighlight previous = GetHighlight(hoveredLamp, false);

                if (previous != null)
                {
                    previous.SetHovered(false);
                }
            }

            hoveredLamp = target;

            if (hoveredLamp != null)
            {
                BindHighlight current = GetHighlight(hoveredLamp, false);

                if (current != null)
                {
                    current.SetHovered(true);
                }
            }
        }

        private LightFixture FindLampUnderCrosshair()
        {
            Ray ray = BindTargetingUtility.GetCenterScreenRay(PlayerCamera);
            LightFixture best = null;
            float bestDistance = MaxDistance;

            for (int index = 0; index < lamps.Length; index++)
            {
                LightFixture lamp = lamps[index];

                if (lamp == null ||
                    !IsHighlighted(lamp))
                {
                    continue;
                }

                BindHighlight highlight = GetHighlight(lamp, false);

                if (highlight == null ||
                    !highlight.TryGetTargetEntry(ray, out float entry) ||
                    entry > bestDistance)
                {
                    continue;
                }

                if (IsOccluded(ray, entry, lamp))
                {
                    continue;
                }

                best = lamp;
                bestDistance = entry;
            }

            return best;
        }

        private bool IsOccluded(Ray ray, float distance, LightFixture target)
        {
            return BindTargetingUtility.IsOccluded(
                ray,
                distance,
                RaycastMask,
                occlusionHits,
                collider => IsOwnedCollider(collider, target));
        }

        private bool IsOwnedCollider(Collider collider, LightFixture target)
        {
            if (target != null &&
                collider.transform.IsChildOf(target.transform))
            {
                return true;
            }

            return sourceSwitch != null &&
                collider.transform.IsChildOf(sourceSwitch.transform);
        }

        private bool IsHighlighted(LightFixture lamp)
        {
            BindHighlight highlight = GetHighlight(lamp, false);

            return highlight != null &&
                highlight.State != BindHighlightState.Hidden;
        }

        private static BindHighlight GetHighlight(
            LightFixture lamp,
            bool create)
        {
            if (lamp == null)
            {
                return null;
            }

            if (lamp.TryGetComponent(out BindHighlight highlight))
            {
                if (create)
                {
                    if (highlight.Shape != BindHighlightShape.Cube)
                    {
                        highlight.SetShape(BindHighlightShape.Cube);
                    }

                    ConfigureLampHighlight(highlight);
                }

                return highlight;
            }

            if (!create)
            {
                return null;
            }

            highlight = lamp.gameObject.AddComponent<BindHighlight>();
            highlight.SetShape(BindHighlightShape.Cube);
            ConfigureLampHighlight(highlight);

            return highlight;
        }

        private static void ConfigureLampHighlight(BindHighlight highlight)
        {
            highlight.Padding = 0.0f;
            highlight.MinimumSize = 0.0f;
            highlight.SizeMultiplier = 1.0f;
            highlight.PaddingDistance = LampVolumePadding;
            highlight.HoverOpacity = 0.22f;
        }

        private void CacheLamps()
        {
            lamps = Object.FindObjectsByType<LightFixture>(
                FindObjectsInactive.Exclude);
        }

        private void RefreshHighlights()
        {
            for (int index = 0; index < lamps.Length; index++)
            {
                LightFixture lamp = lamps[index];

                if (lamp == null)
                {
                    continue;
                }

                BindHighlight highlight = GetHighlight(lamp, true);

                if (highlight == null)
                {
                    continue;
                }

                if (mode == SwitchConnectMode.Disconnect)
                {
                    if (lamp.BoundSwitch == sourceSwitch)
                    {
                        highlight.Show(
                            BindHighlightState.SelectedForUnbind);
                    }
                    else
                    {
                        highlight.Hide();
                    }

                    continue;
                }

                if (lamp.BoundSwitch == null)
                {
                    highlight.Show(BindHighlightState.Bindable);
                }
                else if (lamp.BoundSwitch == sourceSwitch)
                {
                    highlight.Show(BindHighlightState.BoundToThisSource);
                }
                else
                {
                    highlight.Show(BindHighlightState.BoundToOtherSource);
                }
            }
        }
    }
}
